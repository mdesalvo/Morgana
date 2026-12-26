using System.ClientModel;
using Cauldron.Services.Abstractions;
using Cauldron.Services.Messages;
using Microsoft.Extensions.AI;
using OpenAI.Realtime;

namespace Cauldron.TextToSpeechModels.OpenAI;

/// <summary>OpenAI as a vendor of Morgana's voice, serving the GPT realtime models on the ApiKey of an OpenAI project.</summary>
/// <remarks>Its voices.json carries the standard prices, converted from tokens at the 20 a second that OpenAI counts for the audio it makes, the characters being paid twice: as the text to read and as the transcript that comes with the sound.</remarks>
public class OpenAITextToSpeechModel : MorganaTextToSpeechModel<OpenAIConnection>
{
    /// <inheritdoc />
    public override string Provider => "OpenAI";

    /// <inheritdoc />
    protected override IEnumerable<string> ValidateConnection(OpenAIConnection connection)
    {
        // Left to the first reply, a missing key would only be heard as silence.
        if (!IsSupplied(connection.ApiKey))
            yield return "ApiKey is required while Cauldron:TextToSpeech:Enabled is true. Supply it through user-secrets or an environment variable.";

        // An installation may go through a gateway of its own, which has to be an address that can be called.
        if (IsSupplied(connection.Endpoint)
             && (!Uri.TryCreate(connection.Endpoint, UriKind.Absolute, out Uri? endpoint) || endpoint.Scheme is not ("http" or "https")))
            yield return "Endpoint must be an absolute http(s) base URL. Leave it out to call OpenAI directly.";
    }

    /// <inheritdoc />
    protected override ITextToSpeechClient CreateTextToSpeechClient(OpenAIConnection connection, TextToSpeechSettings ttsSettings, IHttpClientFactory httpClientFactory)
    {
        // The SDK knows OpenAI's public address, so an installation has to name one only to go through its own gateway.
        RealtimeClientOptions realtimeClientOptions = new RealtimeClientOptions();
        if (IsSupplied(connection.Endpoint))
            realtimeClientOptions.Endpoint = new Uri(connection.Endpoint);

        // One client speaks for every conversation, since the key is the installation's.
        // It speaks over web sockets, which the SDK opens by itself: Cauldron's own HTTP client for the vendor has no part in it.
        RealtimeClient realtimeClient = new RealtimeClient(new ApiKeyCredential(connection.ApiKey), realtimeClientOptions);
        return new OpenAITextToSpeechClient(new OpenAIRealtimeClient(realtimeClient, ttsSettings.Options.ModelId!), ttsSettings.Reliability.MaxRetries);
    }
}

/// <summary>How Cauldron reaches OpenAI's Realtime API.</summary>
public record OpenAIConnection
{
    /// <summary>The secret key of the OpenAI project that pays for the voice.</summary>
    public string ApiKey { get; init; } = string.Empty;

    /// <summary>The base address of the API, version included; left on its marker, OpenAI's public one is called.</summary>
    public string Endpoint { get; init; } = string.Empty;
}