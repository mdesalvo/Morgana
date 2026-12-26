using System.ClientModel;
using System.ClientModel.Primitives;
using System.Runtime.CompilerServices;
using Cauldron.Services.Abstractions;
using Microsoft.Extensions.AI;
using OpenAI.Audio;

namespace Cauldron.TextToSpeechModels.Ollama;

/// <summary>Speaks with the voices of an Ollama server, which reads each reply as it is written.</summary>
public class OllamaTextToSpeechClient : ITextToSpeechClient
{
    /// <summary>Ollama's name in the traces, the same that OllamaSharp reports for the language models.</summary>
    private const string TelemetryProviderName = "ollama";

    /// <summary>The raw samples of Ollama, whose name neither the SDK nor Microsoft's abstractions offer as a constant.</summary>
    private const string AudioMediaType = "audio/pcm";

    /// <summary>The bytes of a tenth of a second of speech, the longest piece that leaves for the page at once.</summary>
    private const int AudioPieceBytes = MorganaTextToSpeechModel.SampleRate * 2 / 10;

    /// <summary>Calls the server of this installation.</summary>
    private readonly AudioClient audioClient;

    /// <summary>Who speaks and with which model unless a text names another, as the traces of each reply tell it.</summary>
    private readonly TextToSpeechClientMetadata ttsClientMetadata;

    /// <summary>Binds the client to the server of the installation and to the model that it chose.</summary>
    public OllamaTextToSpeechClient(AudioClient audioClient, Uri endpoint, string defaultModelId)
    {
        this.audioClient = audioClient;
        ttsClientMetadata = new TextToSpeechClientMetadata(TelemetryProviderName, endpoint, defaultModelId);
    }

    /// <inheritdoc />
    public Task<TextToSpeechResponse> GetAudioAsync(string text, TextToSpeechOptions? options = null, CancellationToken cancellationToken = default)
        // Ollama makes the same sound either way, so the whole reply is the streamed one gathered up.
        => GetStreamingAudioAsync(text, options, cancellationToken).ToTextToSpeechResponseAsync(cancellationToken);

    /// <inheritdoc />
    public async IAsyncEnumerable<TextToSpeechResponseUpdate> GetStreamingAudioAsync(string text, TextToSpeechOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        // Morgana speaks with the voice chosen for this installation, in the only format that the page can play.
        // The manner of whoever wrote the reply stays out: Ollama refuses a call that asks for one.
        BinaryContent speechRequest = BinaryContent.Create(BinaryData.FromObjectAsJson(new
        {
            model = options?.ModelId ?? ttsClientMetadata.DefaultModelId,
            input = text,
            voice = options?.VoiceId,
            response_format = GeneratedSpeechFormat.Pcm.ToString()
        }));

        // The answer is read while it is being made: waiting for it whole would add seconds of silence before the first word.
        // A refusal is thrown here with Ollama's own words, which list the voices of the model when the chosen one is not among them.
        ClientResult speechResult = await audioClient.GenerateSpeechAsync(speechRequest, new RequestOptions { BufferResponse = false, CancellationToken = cancellationToken });

        // Whoever stops listening closes the answer, which is what stops Ollama from speaking on.
        using PipelineResponse speechResponse = speechResult.GetRawResponse();
        Stream speechAudio = speechResponse.ContentStream ?? throw new HttpRequestException("Ollama answered without a sound.");

        // Each piece leaves for the page as it comes, however short.
        byte[] audioPiece = new byte[AudioPieceBytes];
        while (await speechAudio.ReadAsync(audioPiece, cancellationToken) is > 0 and int pieceBytes)
            yield return new TextToSpeechResponseUpdate([new DataContent(audioPiece.AsMemory(0, pieceBytes).ToArray(), AudioMediaType)])
            {
                Kind = TextToSpeechResponseUpdateKind.AudioUpdating
            };
    }

    /// <inheritdoc />
    public object? GetService(Type serviceType, object? serviceKey = null)
        // The traces of each reply ask here whose voice it is.
        => serviceKey is null && serviceType == typeof(TextToSpeechClientMetadata) ? ttsClientMetadata : null;

    /// <inheritdoc />
    public void Dispose()
        // The connections to the server belong to Cauldron, which closes them on its own.
        => GC.SuppressFinalize(this);
}