using System.Net.Http.Json;
using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Cauldron.Services.Interfaces;
using Cauldron.Services.Messages;
using Morgana.Contracts;

namespace Cauldron.TextToSpeechModels.Google;

/// <summary>Speaks with the Gemini voices through Google's Interactions API, which tells the language from the text by itself.</summary>
public class GoogleTextToSpeechService : ITextToSpeechService
{
    /// <summary>Opens the connections to Google, apart from the ones to Morgana, whose token must never reach a vendor.</summary>
    private readonly IHttpClientFactory httpClientFactory;

    /// <summary>The key and the address of this installation.</summary>
    private readonly GoogleConnection connection;

    /// <summary>The model and the voice that this installation chose.</summary>
    private readonly TextToSpeechOptions options;

    /// <summary>Binds the service to the connection and to the voice of the installation.</summary>
    public GoogleTextToSpeechService(IHttpClientFactory httpClientFactory, GoogleConnection connection, TextToSpeechOptions options)
    {
        this.httpClientFactory = httpClientFactory;
        this.connection = connection;
        this.options = options;
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<ReadOnlyMemory<byte>> GetStreamingAudioAsync(string text, PersonalityFingerprint? fingerprint, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // The key travels in a header: in the address it would end up in the logs of every proxy on the way.
        using HttpRequestMessage request = new(HttpMethod.Post, new Uri(new Uri(connection.Endpoint), "/v1beta/interactions"));
        request.Headers.Add("x-goog-api-key", connection.ApiKey);
        request.Content = JsonContent.Create(GetInteraction(text, fingerprint));

        // The answer is read while it is being made: waiting for it whole would add seconds of silence before the first word.
        using HttpClient httpClient = httpClientFactory.CreateClient("TextToSpeech");
        using HttpResponseMessage response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

        // Google's own words say whether the key, the quota or the voice is at fault.
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"Google refused to speak: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(cancellationToken)}", null, response.StatusCode);

        // How Google says that the interaction went, which only its closing event can tell: until then the reply is not whole.
        string? closingStatus = null;

        // One event a line, each with a piece of the reply in base64.
        await using Stream events = await response.Content.ReadAsStreamAsync(cancellationToken);
        await foreach (SseItem<string> item in SseParser.Create(events).EnumerateAsync(cancellationToken))
        {
            // The mark that closes the stream is no JSON.
            if (item.Data is "" or "[DONE]")
                continue;

            // Sound, progress and failures all travel in the same envelope and are told apart by the fields they carry.
            using JsonDocument document = JsonDocument.Parse(item.Data);
            JsonElement interactionEvent = document.RootElement;

            // A failure past the first sound arrives as an event, the status having already said that all was well.
            if (interactionEvent.TryGetProperty("error", out JsonElement error))
                throw new HttpRequestException($"Google broke off speaking: {error}");

            // The closing event tells a reply spoken to its end from one that Google cut short.
            if (interactionEvent.TryGetProperty("event_type", out JsonElement eventType) && eventType.ValueEquals("interaction.completed"))
                closingStatus = interactionEvent.GetProperty("interaction").GetProperty("status").GetString();

            // Every other event reports the progress of the interaction and carries no sound.
            if (interactionEvent.TryGetProperty("delta", out JsonElement delta)
                 && delta.TryGetProperty("type", out JsonElement deltaType) && deltaType.ValueEquals("audio")
                 && delta.TryGetProperty("data", out JsonElement data))
                yield return data.GetBytesFromBase64();
        }

        // Without this a reply cut short would pass for a whole one, which the welcome would then repeat to every visitor.
        if (closingStatus != "completed")
            throw new HttpRequestException($"Google stopped speaking before the end of the reply: {closingStatus ?? "no closing event"}");
    }

    /// <summary>Writes what Google is asked: the words, the manner, the voice and the one format that Cauldron plays.</summary>
    private object GetInteraction(string text, PersonalityFingerprint? fingerprint)
    {
        // Google reads angle brackets and pipes in the text as stage directions and offers no way to escape them.
        string transcript = text.Replace('<', ' ').Replace('>', ' ').Replace('|', ' ');

        // The speaker is told by its tags, each in plain words: DownToEarth is asked for as down-to-earth.
        // Google wants a style of a few words, so the personality written at length stays out.
        string style = string.Join(", ", fingerprint?.Tags.Select(tag => JsonNamingPolicy.KebabCaseLower.ConvertName(tag.ToString())) ?? []);

        // A reply that comes with no tags is spoken in the voice's own manner.
        object[] annotations = style.Length > 0 ? [new { type = "speech_metadata", style }] : [];

        // The field names are Google's own, so they are written as its API spells them.
        return new
        {
            model = options.ModelId,
            stream = true,
            // The words belong to the visitor's conversation: Google is asked not to keep them.
            store = false,
            input = new[] { new { type = "user_input", content = new[] { new { type = "text", text = transcript, annotations } } } },
            response_format = new { type = "audio", mime_type = "audio/l16", sample_rate = 24_000 },
            generation_config = new { speech_config = new[] { new { voice = options.VoiceId } } }
        };
    }
}