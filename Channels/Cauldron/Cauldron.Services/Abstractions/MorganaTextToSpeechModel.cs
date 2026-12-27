using System.Reflection;
using System.Text.Json;
using Cauldron.Services.Messages;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Cauldron.Services.Abstractions;

/// <summary>One vendor of Morgana's voice, which brings its prices, its own connection and the client that speaks.</summary>
/// <remarks>Every client delivers raw PCM at <see cref="SampleRate"/>, 16 bit little-endian, mono, converting whatever its vendor speaks, so nothing past it knows who spoke.</remarks>
public abstract class MorganaTextToSpeechModel
{
    /// <summary>The samples in a second of speech, the one rate that the page can play.</summary>
    public const int SampleRate = 24_000;

    /// <summary>The bytes in a second of speech, each sample taking two.</summary>
    public const int AudioBytesPerSecond = SampleRate * 2;

    /// <summary>The name that every client gives to the sound it delivers, which neither the vendors nor Microsoft's abstractions offer as a constant.</summary>
    public const string AudioMediaType = "audio/pcm";

    /// <summary>The name that <c>Cauldron:TextToSpeech:Provider</c> gives to this vendor.</summary>
    public abstract string Provider { get; }

    /// <summary>Each model of the vendor's <c>voices.json</c> as the configuration entry that prices it, by its <c>Options:ModelId</c>.</summary>
    private readonly Dictionary<string, IConfigurationSection> listedVoices;

    /// <summary>Reads the <c>voices.json</c> that the vendor's plugin embeds.</summary>
    /// <exception cref="InvalidOperationException">The plugin embeds no <c>voices.json</c> or lists in it a model that is malformed or repeated.</exception>
    protected MorganaTextToSpeechModel()
        // The file travels inside the plugin, so the prices are always those of the vendor that speaks.
        => listedVoices = ReadVoices(GetType().Assembly);

    /// <summary>Loads the vendors that the assemblies of the plugin directories bring, those of <c>plugins</c> first.</summary>
    /// <param name="configuredDirectories">The directories that the installation adds, relative to the application's own folder unless rooted.</param>
    public static List<MorganaTextToSpeechModel> LoadPlugins(IEnumerable<string> configuredDirectories, ILogger logger)
    {
        // Every vendor found, for the installation to pick its own by name.
        List<MorganaTextToSpeechModel> textToSpeechModels = [];

        // Made absolute, the same directory is scanned once however the configuration spells it.
        IEnumerable<string> pluginDirectories = configuredDirectories.Prepend("plugins")
            .Select(directory => Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory, AppContext.BaseDirectory)))
            .Distinct();

        foreach (string pluginDirectory in pluginDirectories)
        {
            // A directory that is not there costs only the vendors expected in it.
            if (!Directory.Exists(pluginDirectory))
            {
                logger.LogWarning("Plugin directory not found: {PluginDirectory}", pluginDirectory);
                continue;
            }

            foreach (string pluginFile in Directory.EnumerateFiles(pluginDirectory, "*.dll"))
            {
                // One broken file never stops the others: a vendor lost this way is reported by the startup gate if it is the chosen one.
                try
                {
                    // The SDK of a vendor lies in the same directory and brings no vendor of its own.
                    foreach (Type textToSpeechModelType in Assembly.LoadFrom(pluginFile).GetTypes()
                        .Where(type => !type.IsAbstract && type.IsSubclassOf(typeof(MorganaTextToSpeechModel))))
                    {
                        textToSpeechModels.Add((MorganaTextToSpeechModel)Activator.CreateInstance(textToSpeechModelType)!);
                        logger.LogInformation("Loaded {TextToSpeechModel} from {PluginFile}", textToSpeechModelType.Name, pluginFile);
                    }
                }
                catch (BadImageFormatException)
                {
                    logger.LogWarning("Skipped {PluginFile}: not a .NET assembly", pluginFile);
                }
                catch (Exception ex)
                {
                    // What went wrong inside the plugin is what its author has to read.
                    logger.LogError((ex as TargetInvocationException)?.InnerException ?? ex, "Failed to load {PluginFile}", pluginFile);
                }
            }
        }

        logger.LogInformation("Text-to-speech model loading completed: {TotalTextToSpeechModels} total providers discovered", textToSpeechModels.Count);

        // An empty list is no fault here: the startup gate says that the chosen vendor is missing.
        return textToSpeechModels;
    }

    /// <summary>The entry of the vendor's <c>voices.json</c> for <paramref name="modelId"/>, null when the file does not list it.</summary>
    public IConfigurationSection? GetListedVoice(string? modelId)
        // An installation that names no model has no price to look for.
        => modelId is null ? null : listedVoices.GetValueOrDefault(modelId);

    /// <summary>Tells everything that keeps the connection from reaching the vendor, each problem opening with the name of its field.</summary>
    public abstract IEnumerable<string> ValidateConnection(IConfigurationSection connectionSection);

    /// <summary>Builds the client that speaks each text with the model and the voice of its options, in the manner of the <c>PersonalityFingerprint</c> among their additional properties.</summary>
    /// <param name="ttsSettings">The retries that the vendor has to honour and the model that the installation chose; the silence and the dust are watched by Cauldron itself.</param>
    /// <param name="httpClientFactory">Opens the connections to the vendor through the client named <c>TextToSpeech</c>, which carries no token of Cauldron's.</param>
    public abstract ITextToSpeechClient CreateTextToSpeechClient(IConfigurationSection connectionSection, TextToSpeechSettings ttsSettings, IHttpClientFactory httpClientFactory);

    /// <summary>Reads the <c>voices.json</c> embedded in <paramref name="pluginAssembly"/> into the entry of each model that it lists.</summary>
    private static Dictionary<string, IConfigurationSection> ReadVoices(Assembly pluginAssembly)
    {
        // Every refusal names the plugin, so whoever installed it knows which DLL to rebuild.
        string pluginName = pluginAssembly.GetName().Name ?? pluginAssembly.ToString();

        // The file is mandatory even when it lists nothing: a plugin without it was built without its contract.
        string voicesResourceName = pluginAssembly.GetManifestResourceNames()
            .FirstOrDefault(name => name.EndsWith(".voices.json", StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"Voice plugin '{pluginName}' embeds no voices.json: every vendor embeds one, with an empty Voices array when it lists no model.");

        // A file that does not parse is refused like a missing one: either way nobody knows what the vendor costs.
        IConfigurationRoot voicesConfiguration;
        try
        {
            // Read with the same binder as the settings that are laid over it.
            using Stream voicesStream = pluginAssembly.GetManifestResourceStream(voicesResourceName)!;
            voicesConfiguration = new ConfigurationBuilder().AddJsonStream(voicesStream).Build();
        }
        catch (Exception ex) when (ex is JsonException or FormatException)
        {
            // The parser's own message says where the file broke.
            throw new InvalidOperationException($"Voice plugin '{pluginName}' embeds a voices.json that is not valid JSON: {ex.Message}", ex);
        }

        // An absent Voices array is a file written wrong, unlike an empty one, which lists nothing on purpose.
        IConfigurationSection voicesSection = voicesConfiguration.GetSection("Voices");
        if (!voicesSection.Exists())
            throw new InvalidOperationException($"Voice plugin '{pluginName}' embeds a voices.json without a Voices array.");

        // The name goes to the vendor as the installation wrote it, so its casing is part of the match.
        Dictionary<string, IConfigurationSection> voicesByModelId = new Dictionary<string, IConfigurationSection>(StringComparer.Ordinal);
        foreach (IConfigurationSection voiceSection in voicesSection.GetChildren())
        {
            // An entry without a name prices a model that no installation could choose.
            string? modelId = voiceSection["Options:ModelId"];
            if (string.IsNullOrWhiteSpace(modelId))
                throw new InvalidOperationException($"Voice plugin '{pluginName}' lists in its voices.json a model without Options:ModelId.");

            // A model listed twice would leave its price to whichever entry happened to come last.
            if (!voicesByModelId.TryAdd(modelId, voiceSection))
                throw new InvalidOperationException($"Voice plugin '{pluginName}' lists the model '{modelId}' twice in its voices.json.");
        }

        // Every model that the file names, each with its single entry.
        return voicesByModelId;
    }

    /// <summary>Tells whether the installation replaced the marker that Cauldron ships in place of a value that is not its own to choose.</summary>
    public static bool IsSupplied(string? value)
        // Left in place, a marker would only be found out by the vendor's refusal of the first reply.
        => !string.IsNullOrWhiteSpace(value) && value is not ("_SECURE_OVERRIDE_" or "_FUNCTIONAL_OVERRIDE_");
}

/// <summary>A vendor that reads the <c>Connection</c> section as <typeparamref name="TConnection"/>, whose fields are the ones it needs.</summary>
/// <typeparam name="TConnection">The connection that only this vendor knows.</typeparam>
public abstract class MorganaTextToSpeechModel<TConnection> : MorganaTextToSpeechModel
    where TConnection : new()
{
    /// <inheritdoc />
    public sealed override IEnumerable<string> ValidateConnection(IConfigurationSection connectionSection)
        // An installation that writes no connection is told what is missing like one that writes half of it.
        => ValidateConnection(connectionSection.Get<TConnection>() ?? new TConnection());

    /// <inheritdoc />
    public sealed override ITextToSpeechClient CreateTextToSpeechClient(IConfigurationSection connectionSection, TextToSpeechSettings ttsSettings, IHttpClientFactory httpClientFactory)
        // The client speaks over the same connection that was validated.
        => CreateTextToSpeechClient(connectionSection.Get<TConnection>() ?? new TConnection(), ttsSettings, httpClientFactory);

    /// <inheritdoc cref="ValidateConnection(IConfigurationSection)" />
    protected abstract IEnumerable<string> ValidateConnection(TConnection connection);

    /// <inheritdoc cref="CreateTextToSpeechClient(IConfigurationSection, TextToSpeechSettings, IHttpClientFactory)" />
    protected abstract ITextToSpeechClient CreateTextToSpeechClient(TConnection connection, TextToSpeechSettings ttsSettings, IHttpClientFactory httpClientFactory);
}