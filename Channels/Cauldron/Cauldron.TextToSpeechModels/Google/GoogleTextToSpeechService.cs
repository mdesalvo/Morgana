using System.Runtime.CompilerServices;
using System.Text.Json;
using Cauldron.Services.Interfaces;
using Cauldron.Services.Messages;
using Google.GenAI;
using Google.GenAI.Interactions.Models.Interactions;
using Google.GenAI.Interactions.Models.Requests;
using Morgana.Contracts;

namespace Cauldron.TextToSpeechModels.Google;

/// <summary>Speaks with the Gemini voices through Google's Interactions API, which tells the language from the text by itself.</summary>
public class GoogleTextToSpeechService : ITextToSpeechService
{
    /// <summary>Google's own client, bound to the key and to the address of this installation.</summary>
    private readonly Client googleClient;

    /// <summary>The model and the voice that this installation chose.</summary>
    private readonly TextToSpeechOptions options;

    /// <summary>Binds the service to the connection and to the voice of the installation.</summary>
    public GoogleTextToSpeechService(Client googleClient, TextToSpeechOptions options)
    {
        this.googleClient = googleClient;
        this.options = options;
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<ReadOnlyMemory<byte>> GetStreamingAudioAsync(string text, PersonalityFingerprint? fingerprint, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // A refusal is thrown here with Google's own words, which say whether the key, the quota or the voice is at fault.
        CreateInteractionResponse response = await googleClient.Interactions.CreateAsync(GetInteraction(text, fingerprint), cancellationToken: cancellationToken);

        // A gateway that gathers the whole answer before passing it on leaves nothing to play while it is being made.
        IAsyncEnumerable<InteractionSSEStreamEvent> interactionEvents = response.InteractionSSEStreamEvent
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
                yield return Convert.FromBase64String(audioData);
        }
    }

    /// <summary>Writes what Google is asked: the words, the manner, the voice and the one format that Cauldron plays.</summary>
    private CreateModelInteraction GetInteraction(string text, PersonalityFingerprint? fingerprint)
    {
        // Google reads angle brackets and pipes in the text as stage directions and offers no way to escape them.
        string transcript = text.Replace('<', ' ').Replace('>', ' ').Replace('|', ' ');

        // The speaker is told by its tags, each in plain words: DownToEarth is asked for as down-to-earth.
        // Google wants a style of a few words, so the personality written at length stays out.
        string style = string.Join(", ", fingerprint?.Tags.Select(tag => JsonNamingPolicy.KebabCaseLower.ConvertName(tag.ToString())) ?? []);

        // A reply that comes with no tags is spoken in the voice's own manner.
        List<Annotation> annotations = style.Length > 0 ? [new SpeechAnnotation { Style = style }] : [];

        return new CreateModelInteraction
        {
            Model = options.ModelId,
            Stream = true,
            Store = false,
            Input = new List<Step> { new UserInputStep { Content = [new TextContent { Text = transcript, Annotations = annotations }] } },
            ResponseFormat = new AudioResponseFormat { MimeType = AudioResponseFormatMimeType.AudioL16, SampleRate = 24_000 },
            GenerationConfig = new GenerationConfig { SpeechConfig = new List<SpeechConfig> { new SpeechConfig { Voice = options.VoiceId } } }
        };
    }
}