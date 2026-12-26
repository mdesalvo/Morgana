using Cauldron.Services.Abstractions;
using Cauldron.Services.Interfaces;
using Cauldron.Services.Messages;
using Google.GenAI;
using Google.GenAI.Types;

namespace Cauldron.TextToSpeechModels.Google;

/// <summary>Google as a vendor of Morgana's voice, serving the Gemini text-to-speech models on the ApiKey of a Gemini API project.</summary>
/// <remarks>Its voices.json carries the standard prices, converted from tokens at the 25 a second that Google counts for the audio it makes.</remarks>
public class GoogleTextToSpeechModel : MorganaTextToSpeechModel<GoogleConnection>
{
    /// <inheritdoc />
    public override string Provider => "Google";

    /// <inheritdoc />
    protected override IEnumerable<string> ValidateConnection(GoogleConnection connection)
    {
        // Left to the first reply, a missing key would only be heard as silence.
        if (!IsSupplied(connection.ApiKey))
            yield return "ApiKey is required while Cauldron:TextToSpeech:Enabled is true. Supply it through user-secrets or an environment variable.";

        // An installation may go through a gateway of its own, which has to be an address that can be called.
        if (IsSupplied(connection.Endpoint)
             && (!Uri.TryCreate(connection.Endpoint, UriKind.Absolute, out Uri? endpoint) || endpoint.Scheme is not ("http" or "https")))
            yield return "Endpoint must be an absolute http(s) base URL. Leave it out to call Google directly.";
    }

    /// <inheritdoc />
    protected override ITextToSpeechService CreateTextToSpeechService(GoogleConnection connection, TextToSpeechSettings settings, IHttpClientFactory httpClientFactory)
    {
        HttpOptions httpOptions = new HttpOptions
        {
            // The SDK knows Google's public address, so an installation has to name one only to go through its own gateway.
            BaseUrl = IsSupplied(connection.Endpoint) ? connection.Endpoint : null,
            // Google serves its voices under this version alone, while the SDK calls v1 unless told otherwise.
            ApiVersion = "v1beta",
            // Google counts the first call among its attempts, the installation only the ones after it.
            RetryOptions = new HttpRetryOptions { Attempts = settings.Reliability.MaxRetries + 1 }
        };

        // Cauldron's own client for the vendor sets no limit on the whole call, which would cut a long reply short.
        ClientOptions clientOptions = new ClientOptions { HttpClientFactory = () => httpClientFactory.CreateClient("TextToSpeech") };

        // One client speaks for every conversation, since the key and the voice are the installation's.
        // The connection alone decides how Google is reached, so no environment variable can switch it to Vertex AI or to another key.
        Client googleClient = new Client(enterprise: false, vertexAI: false, apiKey: connection.ApiKey, httpOptions: httpOptions, clientOptions: clientOptions);
        return new GoogleTextToSpeechService(googleClient, settings.Options);
    }
}

/// <summary>How Cauldron reaches Google's Gemini API.</summary>
public record GoogleConnection
{
    /// <summary>The secret key of the Gemini API project that pays for the voice.</summary>
    public string ApiKey { get; init; } = string.Empty;

    /// <summary>The base address of the API; left on its marker, Google's public one is called.</summary>
    public string Endpoint { get; init; } = string.Empty;
}