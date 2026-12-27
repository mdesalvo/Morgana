using System.ClientModel;
using System.ClientModel.Primitives;
using Cauldron.Services.Abstractions;
using Cauldron.Services.Messages;
using Microsoft.Extensions.AI;
using OpenAI;
using OpenAI.Audio;

namespace Cauldron.TextToSpeechModels.Ollama;

/// <summary>Ollama as a vendor of Morgana's voice, serving the speech models of the server that the installation names.</summary>
/// <remarks>Its voices.json lists no model, since a voice made on the installation's own server has no price: one that is paid for declares its own Pricing.</remarks>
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
        // The installation names its server as it does for Morgana's language models: where the voices are on it is known here.
        // A server behind a gateway may have a path or a query of its own in the address: both are kept.
        UriBuilder speechEndpoint = new UriBuilder(connection.Endpoint);
        speechEndpoint.Path = $"{speechEndpoint.Path.TrimEnd('/')}/v1";

        OpenAIClientOptions openAIClientOptions = new OpenAIClientOptions
        {
            // Every call of the SDK goes to the server of the installation in place of OpenAI's own.
            Endpoint = speechEndpoint.Uri,
            // A server busy with another reply may well speak a moment later, as many times as the installation allows.
            RetryPolicy = new ClientRetryPolicy(ttsSettings.Reliability.MaxRetries),
            // Cauldron's own client for the vendor sets no limit on the whole call, which would cut a long reply short.
            Transport = new HttpClientPipelineTransport(httpClientFactory.CreateClient("TextToSpeech"))
        };

        // A server that guards its voices needs the key of the installation, while one that speaks to anybody ignores whatever name it is given.
        ApiKeyCredential apiKeyCredential = new ApiKeyCredential(IsSupplied(connection.ApiKey) ? connection.ApiKey : "ollama");

        // One client speaks for every conversation, since the server is the installation's.
        AudioClient audioClient = new AudioClient(ttsSettings.Options.ModelId!, apiKeyCredential, openAIClientOptions);
        return new OllamaTextToSpeechClient(audioClient, openAIClientOptions.Endpoint, ttsSettings.Options.ModelId!);
    }
}

/// <summary>How Cauldron reaches the Ollama server of the installation.</summary>
public record OllamaConnection
{
    /// <summary>The key that the server asks for; left on its marker, the server is expected to speak to anybody.</summary>
    public string ApiKey { get; init; } = string.Empty;

    /// <summary>The address of the server, local or remote, without the path of any API.</summary>
    public string Endpoint { get; init; } = string.Empty;
}