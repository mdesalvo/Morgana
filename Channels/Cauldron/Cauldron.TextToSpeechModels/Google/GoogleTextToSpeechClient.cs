using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Cauldron.Services.Abstractions;
using Google.GenAI;
using Google.GenAI.Interactions.Models.Interactions;
using Google.GenAI.Interactions.Models.Requests;
using Microsoft.Extensions.AI;
using Morgana.Contracts;
using TextContent = Google.GenAI.Interactions.Models.Interactions.TextContent;

namespace Cauldron.TextToSpeechModels.Google;

/// <summary>Speaks with the Gemini voices through Google's Interactions API, which tells the language from the text by itself.</summary>
public class GoogleTextToSpeechClient : ITextToSpeechClient
{
    /// <summary>Google's name in the OpenTelemetry conventions for generative AI, the same that its SDK reports for the language models.</summary>
    private const string TelemetryProviderName = "gcp.gen_ai";

    /// <summary>Google's own client, bound to the key and to the address of this installation.</summary>
    private readonly Client googleClient;

    /// <summary>Who speaks and with which model unless a text names another, as the traces of each reply tell it.</summary>
    private readonly TextToSpeechClientMetadata ttsClientMetadata;

    /// <summary>Binds the client to the connection of the installation and to the model that it chose.</summary>
    public GoogleTextToSpeechClient(Client googleClient, string? defaultModelId)
    {
        this.googleClient = googleClient;
        ttsClientMetadata = new TextToSpeechClientMetadata(TelemetryProviderName, defaultModelId: defaultModelId);
    }

    /// <inheritdoc />
    public Task<TextToSpeechResponse> GetAudioAsync(string text, TextToSpeechOptions? options = null, CancellationToken cancellationToken = default)
        // Google charges the same either way, so the whole reply is the streamed one gathered up.
        => GetStreamingAudioAsync(text, options, cancellationToken).ToTextToSpeechResponseAsync(cancellationToken);

    /// <inheritdoc />
    public async IAsyncEnumerable<TextToSpeechResponseUpdate> GetStreamingAudioAsync(string text, TextToSpeechOptions? ttsOptions = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        // A refusal is thrown here with Google's own words, which say whether the key, the quota or the voice is at fault.
        CreateInteractionResponse interactionResponse = await googleClient.Interactions.CreateAsync(GetInteraction(text, ttsOptions), cancellationToken: cancellationToken);

        // A gateway that gathers the whole answer before passing it on leaves nothing to play while it is being made.
        IAsyncEnumerable<InteractionSSEStreamEvent> interactionEvents = interactionResponse.InteractionSSEStreamEvent
            ?? throw new HttpRequestException("Google answered without streaming the reply.");

        // The answer is read while it is being made: waiting for it whole would add seconds of silence before the first word.
        await foreach (InteractionSSEStreamEvent interactionEvent in interactionEvents.WithCancellation(cancellationToken))
        {
            // A failure past the first sound arrives as an event, the status having already said that all was well.
            if (interactionEvent.Data.ErrorEvent is { } errorEvent)
                throw new HttpRequestException($"Google broke off speaking: {errorEvent.Error?.Code} {errorEvent.Error?.Message}");

            // Without this a reply that Google closed early would pass for a whole one, which the welcome would then repeat to every visitor.
            if (interactionEvent.Data.InteractionCompletedEvent is { } completedEvent
                 && completedEvent.Interaction.Status?.Value != InteractionSseEventInteractionStatus.Completed.Value)
                throw new HttpRequestException($"Google stopped speaking before the end of the reply: {completedEvent.Interaction.Status?.Value}");

            // Every other event reports the progress of the interaction and carries no sound.
            if (interactionEvent.Data.StepDelta?.Delta?.AudioDelta?.Data is { } audioData)
                yield return new TextToSpeechResponseUpdate([new DataContent(Convert.FromBase64String(audioData), AudioResponseFormatMimeType.AudioL16.Value)])
                {
                    Kind = TextToSpeechResponseUpdateKind.AudioUpdating
                };
        }
    }

    /// <inheritdoc />
    public object? GetService(Type serviceType, object? serviceKey = null)
        // The traces of each reply ask here whose voice it is.
        => serviceKey is null && serviceType == typeof(TextToSpeechClientMetadata) ? ttsClientMetadata : null;

    /// <inheritdoc />
    public void Dispose()
    {
        // Google's client was made for this voice alone, so its connections close with it.
        googleClient.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>Writes what Google is asked: the words, the manner, the voice and the one format that Cauldron plays.</summary>
    private CreateModelInteraction GetInteraction(string text, TextToSpeechOptions? options)
    {
        // Whoever wrote the reply decides its manner, which travels beside the voice because no vendor shares it with another.
        PersonalityFingerprint? personalityFingerprint = null;
        options?.AdditionalProperties?.TryGetValue(nameof(PersonalityFingerprint), out personalityFingerprint);

        // Google reads angle brackets and pipes in the text as stage directions and offers no way to escape them.
        string transcript = text.Replace('<', ' ').Replace('>', ' ').Replace('|', ' ');

        // Google may leave out what stands in brackets, such as the name of the agent in Morgana (Inventory): between commas it is part of the sentence.
        transcript = Regex.Replace(transcript, @"(?<=[\p{L}\p{N}]) \(([^()\n]+)\)(?= )", ", $1,");

        // The speaker is told by its tags, each in plain words: DownToEarth is asked for as down-to-earth.
        // Google wants a style of a few words, so the personality written at length stays out.
        string style = string.Join(", ", personalityFingerprint?.Tags.Select(tag => JsonNamingPolicy.KebabCaseLower.ConvertName(tag.ToString())) ?? []);

        // A reply that comes with no tags is spoken in the voice's own manner.
        List<Annotation> annotations = style.Length > 0 ? [new SpeechAnnotation { Style = style }] : [];

        // Morgana speaks with the voice chosen for this installation, in the only format that the page can play.
        return new CreateModelInteraction
        {
            Model = options?.ModelId ?? ttsClientMetadata.DefaultModelId ?? string.Empty,
            Stream = true,
            Store = false,
            Input = new List<Step> { new UserInputStep { Content = [new TextContent { Text = transcript, Annotations = annotations }] } },
            ResponseFormat = new AudioResponseFormat { MimeType = AudioResponseFormatMimeType.AudioL16, SampleRate = MorganaTextToSpeechModel.SampleRate },
            GenerationConfig = new GenerationConfig { SpeechConfig = new List<SpeechConfig> { new SpeechConfig { Voice = options?.VoiceId } } }
        };
    }
}