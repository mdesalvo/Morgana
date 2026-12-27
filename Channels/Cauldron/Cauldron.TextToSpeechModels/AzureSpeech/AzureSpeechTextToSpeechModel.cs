using Cauldron.Services.Abstractions;
using Cauldron.Services.Messages;
using Microsoft.Extensions.AI;

namespace Cauldron.TextToSpeechModels.AzureSpeech;

/// <summary>Azure Speech as a vendor of Morgana's voice, serving the neural voices of the Speech or Microsoft Foundry resource that the installation names.</summary>
/// <remarks>A voice of Azure has no model behind it to choose, so its voices.json lists the two families that Azure prices apart: Neural and NeuralHD.</remarks>
public class AzureSpeechTextToSpeechModel : MorganaTextToSpeechModel<AzureSpeechConnection>
{
    /// <inheritdoc />
    public override string Provider => "AzureSpeech";

    /// <inheritdoc />
    protected override IEnumerable<string> ValidateConnection(AzureSpeechConnection connection)
    {
        // Left to the first reply, a missing key would only be heard as silence.
        if (!IsSupplied(connection.ApiKey))
            yield return "ApiKey is required while Cauldron:TextToSpeech:Enabled is true. Supply it through user-secrets or an environment variable.";

        // Azure has no address common to everybody: each resource answers at its own.
        if (!IsSupplied(connection.Endpoint)
             || !Uri.TryCreate(connection.Endpoint, UriKind.Absolute, out Uri? endpoint) || endpoint.Scheme is not ("http" or "https"))
            yield return "Endpoint must be the absolute http(s) address of an Azure resource, such as https://your-resource.cognitiveservices.azure.com, while Cauldron:TextToSpeech:Enabled is true. Supply it through user-secrets or an environment variable.";
    }

    /// <inheritdoc />
    protected override ITextToSpeechClient CreateTextToSpeechClient(AzureSpeechConnection connection, TextToSpeechSettings ttsSettings, IHttpClientFactory httpClientFactory)
    {
        // The portal gives the address of the resource, while the voices answer on this path of it, be the address its own or that of its region.
        // An installation behind a gateway may have a path or a query of its own in the address: both are kept.
        UriBuilder speechEndpoint = new UriBuilder(connection.Endpoint);
        speechEndpoint.Path = $"{speechEndpoint.Path.TrimEnd('/')}/tts/cognitiveservices/v1";

        // Cauldron's own client for the vendor sets no limit on the whole call, which would cut a long reply short.
        // One client speaks for every conversation, since the key is the installation's.
        HttpClient httpClient = httpClientFactory.CreateClient("TextToSpeech");
        httpClient.DefaultRequestHeaders.Add("Ocp-Apim-Subscription-Key", connection.ApiKey);

        // Azure asks every call for the name of the application that makes it.
        httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("Cauldron");
        return new AzureSpeechTextToSpeechClient(httpClient, speechEndpoint.Uri, ttsSettings.Options.ModelId!, ttsSettings.Reliability.MaxRetries);
    }
}

/// <summary>How Cauldron reaches the Azure resource of the installation.</summary>
public record AzureSpeechConnection
{
    /// <summary>One of the two secret keys of the resource that pays for the voice.</summary>
    public string ApiKey { get; init; } = string.Empty;

    /// <summary>The address of the resource as the Azure portal shows it, without the path of any API.</summary>
    public string Endpoint { get; init; } = string.Empty;
}