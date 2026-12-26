using System.ClientModel;
using System.ClientModel.Primitives;
using Cauldron.Services.Abstractions;
using Cauldron.Services.Messages;
using Microsoft.Extensions.AI;
using OpenAI;
using OpenAI.Audio;

namespace Cauldron.TextToSpeechModels.Ollama;

/// <summary>Ollama as a vendor of Morgana's voice, serving the speech models that the installation holds on a server of its own.</summary>
/// <remarks>Its voices.json lists no model, since nobody charges for a voice made at home: an installation that counts its dust declares its own Pricing.</remarks>
public class OllamaTextToSpeechModel : MorganaTextToSpeechModel<OllamaConnection>
{
    /// <inheritdoc />
    public override string Provider => "Ollama";

    /// <inheritdoc />
    protected override IEnumerable<string> ValidateConnection(OllamaConnection connection)
    {
        // Ollama has no public address to fall back on: only the installation knows where its server is.
        if (!IsSupplied(connection.Endpoint)
             || !Uri.TryCreate(connection.Endpoint, UriKind.Absolute, out Uri? endpoint) || endpoint.Scheme is not ("http" or "https"))
            yield return "Endpoint must be the absolute http(s) address of an Ollama server, such as http://localhost:11434, while Cauldron:TextToSpeech:Enabled is true. Supply it through user-secrets or an environment variable.";
    }

    /// <inheritdoc />
    protected override ITextToSpeechClient CreateTextToSpeechClient(OllamaConnection connection, TextToSpeechSettings ttsSettings, IHttpClientFactory httpClientFactory)
    {
        OpenAIClientOptions openAIClientOptions = new OpenAIClientOptions
        {
            // The installation names its server as it does for Morgana's language models: where the voices are on it is known here.
            Endpoint = new Uri($"{connection.Endpoint.TrimEnd('/')}/v1"),
            // A server busy with another reply may well speak a moment later, as many times as the installation allows.
            RetryPolicy = new ClientRetryPolicy(ttsSettings.Reliability.MaxRetries),
            // Cauldron's own client for the vendor sets no limit on the whole call, which would cut a long reply short.
            Transport = new HttpClientPipelineTransport(httpClientFactory.CreateClient("TextToSpeech"))
        };

        // One client speaks for every conversation. The SDK demands a key, which Ollama never reads.
        AudioClient audioClient = new AudioClient(ttsSettings.Options.ModelId!, new ApiKeyCredential("ollama"), openAIClientOptions);
        return new OllamaTextToSpeechClient(audioClient, openAIClientOptions.Endpoint, ttsSettings.Options.ModelId!);
    }
}

/// <summary>How Cauldron reaches the Ollama server of the installation.</summary>
public record OllamaConnection
{
    /// <summary>The address of the server, local or remote, without the path of any API.</summary>
    public string Endpoint { get; init; } = string.Empty;
}