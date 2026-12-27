using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Xml.Linq;
using Cauldron.Services.Abstractions;
using Microsoft.Extensions.AI;

namespace Cauldron.TextToSpeechModels.AzureSpeech;

/// <summary>Speaks with the voices of Azure Speech through its REST API, where a multilingual voice tells the language from the text by itself.</summary>
public class AzureSpeechTextToSpeechClient : ITextToSpeechClient
{
    /// <summary>Azure Speech in the traces, named after the shape of Azure's other services in the OpenTelemetry conventions, which have no name for this one.</summary>
    private const string TelemetryProviderName = "azure.ai.speech";

    /// <summary>The bytes of a tenth of a second of speech, the longest piece that leaves for the page at once.</summary>
    private const int AudioPieceBytes = MorganaTextToSpeechModel.AudioBytesPerSecond / 10;

    /// <summary>The markup in which Azure wants to be told what to say.</summary>
    private static readonly XNamespace speechMarkup = "http://www.w3.org/2001/10/synthesis";

    /// <summary>Calls the resource of this installation, whose key it carries.</summary>
    private readonly HttpClient httpClient;

    /// <summary>Where the voices of the resource answer.</summary>
    private readonly Uri speechEndpoint;

    /// <summary>How many times a refused reply is asked for again.</summary>
    private readonly int maxRetries;

    /// <summary>Who speaks and with which family of voices, as the traces of each reply tell it.</summary>
    private readonly TextToSpeechClientMetadata ttsClientMetadata;

    /// <summary>Binds the client to the resource of the installation, to the family of voices that it chose and to the retries that it allows.</summary>
    public AzureSpeechTextToSpeechClient(HttpClient httpClient, Uri speechEndpoint, string defaultModelId, int maxRetries)
    {
        this.httpClient = httpClient;
        this.speechEndpoint = speechEndpoint;
        this.maxRetries = maxRetries;
        ttsClientMetadata = new TextToSpeechClientMetadata(TelemetryProviderName, speechEndpoint, defaultModelId);
    }

    /// <inheritdoc />
    public Task<TextToSpeechResponse> GetAudioAsync(string text, TextToSpeechOptions? options = null, CancellationToken cancellationToken = default)
        // Azure charges the same either way, so the whole reply is the streamed one gathered up.
        => GetStreamingAudioAsync(text, options, cancellationToken).ToTextToSpeechResponseAsync(cancellationToken);

    /// <inheritdoc />
    public async IAsyncEnumerable<TextToSpeechResponseUpdate> GetStreamingAudioAsync(string text, TextToSpeechOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        // Morgana speaks with the voice chosen for this installation. The words may hold any character that the markup keeps for itself, which is escaped here.
        // The manner of whoever wrote the reply stays out: a voice of Azure knows a few styles of its own at most and many know none.
        // Azure wants this one language declared whatever the reply is written in.
        string speech = new XElement(speechMarkup + "speak",
            new XAttribute("version", "1.0"),
            new XAttribute(XNamespace.Xml + "lang", "en-US"),
            new XElement(speechMarkup + "voice", new XAttribute("name", options?.VoiceId ?? string.Empty), text)
        ).ToString(SaveOptions.DisableFormatting);

        // Whoever stops listening closes the answer, which is what stops Azure from speaking on.
        using HttpResponseMessage speechResponse = await RequestSpeechAsync();
        await using Stream speechAudio = await speechResponse.Content.ReadAsStreamAsync(cancellationToken);

        // Each piece leaves for the page as it comes, however short.
        bool hasSpoken = false;
        byte[] audioPiece = new byte[AudioPieceBytes];
        while (await speechAudio.ReadAsync(audioPiece, cancellationToken) is > 0 and int pieceBytes)
        {
            hasSpoken = true;
            yield return new TextToSpeechResponseUpdate([new DataContent(audioPiece.AsMemory(0, pieceBytes).ToArray(), MorganaTextToSpeechModel.AudioMediaType)])
            {
                Kind = TextToSpeechResponseUpdateKind.AudioUpdating
            };
        }

        // Azure calls it a success even when the voice does not know the language of the reply: whoever runs Cauldron would never learn why she is mute.
        if (!hasSpoken)
            throw new HttpRequestException($"Azure answered without a sound: the voice '{options?.VoiceId}' may not speak the language of the reply.");

        #region Utilities
        // Hands over the answer of Azure once it has agreed to speak.
        async Task<HttpResponseMessage> RequestSpeechAsync()
        {
            for (int ttsAttempt = 0; ; ttsAttempt++)
            {
                // Morgana stays silent while she waits, so only a vendor that has just refused is given time.
                if (ttsAttempt > 0)
                    await Task.Delay(TimeSpan.FromMilliseconds(200 * ttsAttempt), cancellationToken);

                // Azure takes the words in its own markup and gives back the only format that the page can play.
                using HttpRequestMessage speechRequest = new HttpRequestMessage(HttpMethod.Post, speechEndpoint);
                speechRequest.Headers.Add("X-Microsoft-OutputFormat", "raw-24khz-16bit-mono-pcm");
                speechRequest.Content = new StringContent(speech, Encoding.UTF8, "application/ssml+xml");

                HttpResponseMessage response;
                try
                {
                    // The answer is read while it is being made: waiting for it whole would add seconds of silence before the first word.
                    response = await httpClient.SendAsync(speechRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                }
                catch (HttpRequestException) when (ttsAttempt < maxRetries)
                {
                    // A connection that failed may well be made a moment later.
                    continue;
                }

                // The sound is on its way: whoever plays it closes the answer.
                if (response.IsSuccessStatusCode)
                    return response;

                using (response)
                {
                    // Azure may well agree a moment later when it is busy, while a wrong key or an unknown voice stays wrong however often it is asked.
                    if (ttsAttempt < maxRetries && response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout or >= HttpStatusCode.InternalServerError)
                        continue;

                    // The reply stays in writing alone: Azure's own words say whether the key, the voice or the quota is at fault.
                    string refusal = await response.Content.ReadAsStringAsync(cancellationToken);
                    throw new HttpRequestException($"Azure refused to speak: {(int)response.StatusCode} {response.ReasonPhrase} {refusal}".TrimEnd(), null, response.StatusCode);
                }
            }
        }
        #endregion
    }

    /// <inheritdoc />
    public object? GetService(Type serviceType, object? serviceKey = null)
        // The traces of each reply ask here whose voice it is.
        => serviceKey is null && serviceType == typeof(TextToSpeechClientMetadata) ? ttsClientMetadata : null;

    /// <inheritdoc />
    public void Dispose()
    {
        // The client was made for this voice alone, while the connections under it belong to Cauldron.
        httpClient.Dispose();
        GC.SuppressFinalize(this);
    }
}