using Microsoft.Extensions.Configuration;

namespace Cauldron.Services.Messages;

/// <summary>Morgana's voice as <c>Cauldron:TextToSpeech</c> describes it: the vendor that speaks for her, with which voice, what it costs and how long a conversation may listen.</summary>
public record TextToSpeechSettings
{
    /// <summary>Whether Morgana has a voice; off, the page offers no way to hear her and nothing is ever sent to the vendor.</summary>
    public bool Enabled { get; init; }

    /// <summary>The name of the vendor that speaks, any casing.</summary>
    public string Provider { get; init; } = string.Empty;

    /// <summary>How much patience the vendor is given, whichever it is.</summary>
    public TextToSpeechReliability Reliability { get; init; } = new TextToSpeechReliability();

    /// <summary>Which voice speaks; its manner is each speaker's own and comes with the reply.</summary>
    public TextToSpeechOptions Options { get; init; } = new TextToSpeechOptions();

    /// <summary>What the vendor charges for the model, as its <c>voices.json</c> says unless the installation declares a price of its own.</summary>
    public TextToSpeechPricing Pricing { get; init; } = new TextToSpeechPricing();

    /// <summary>The budget that a conversation may spend on listening.</summary>
    public TextToSpeechDustLimiting DustLimiting { get; init; } = new TextToSpeechDustLimiting();

    /// <summary>Reads the voice of this installation, laid over what its vendor says of the model that it chose.</summary>
    /// <param name="listedVoice">The entry of the vendor's <c>voices.json</c> for that model; null when the vendor does not list it.</param>
    public static TextToSpeechSettings Read(IConfiguration textToSpeech, IConfiguration? listedVoice)
    {
        // The vendor's entry has the shape of these settings, so the one can lie under the other key by key.
        ConfigurationBuilder settings = new ConfigurationBuilder();

        // A model that is not listed is left with no price, which the startup gate refuses while a budget depends on it.
        if (listedVoice is not null)
            settings.AddConfiguration(listedVoice);

        // What the installation declares comes last, so that a negotiated price wins over the vendor's public one.
        // An installation that says nothing of the voice has none.
        return settings.AddConfiguration(textToSpeech).Build().Get<TextToSpeechSettings>() ?? new TextToSpeechSettings();
    }
}

/// <summary>The patience that Cauldron has with the vendor.</summary>
public record TextToSpeechReliability
{
    /// <summary>How many more times a call that the vendor refused is tried, all of them within the silence that <see cref="TimeoutSeconds"/> allows.</summary>
    public int MaxRetries { get; init; }

    /// <summary>The seconds that the vendor may stay silent, before the first sound and between one piece and the next, before the reply is left to be read.</summary>
    public int TimeoutSeconds { get; init; }
}

/// <summary>The voice that Morgana speaks with.</summary>
public record TextToSpeechOptions
{
    /// <summary>The name under which the vendor serves the model.</summary>
    public string ModelId { get; init; } = string.Empty;

    /// <summary>The name under which the vendor serves the voice.</summary>
    public string VoiceId { get; init; } = string.Empty;
}

/// <summary>The prices of the vendor, which charges for the characters it reads, for the sound it makes or for both.</summary>
public record TextToSpeechPricing
{
    /// <summary>US dollars for a million characters of text.</summary>
    public decimal UsdPerMillionCharacters { get; init; }

    /// <summary>US dollars for a minute of sound.</summary>
    public decimal UsdPerMinute { get; init; }

    /// <summary>The value of one dust, the same as Morgana's own.</summary>
    private const decimal UsdPerDust = 0.015m;

    /// <summary>Tells how much dust a reply of <paramref name="characters"/> costs when it sounds for <paramref name="duration"/>.</summary>
    public double ConvertToDust(int characters, TimeSpan duration)
        // A vendor that charges one way leaves the other price at zero.
        => (double)((characters / 1_000_000m * UsdPerMillionCharacters + (decimal)duration.TotalMinutes * UsdPerMinute) / UsdPerDust);
}

/// <summary>The lifetime budget of a conversation's voice, apart from the dust that Morgana counts.</summary>
public record TextToSpeechDustLimiting
{
    /// <summary>Whether the budget applies; off, a conversation listens for as long as it lasts.</summary>
    public bool Enabled { get; init; }

    /// <summary>The dust that the voice may spend in one conversation.</summary>
    public double BudgetPerConversation { get; init; }

    /// <summary>The notice shown once, at the first reply that Morgana can only write.</summary>
    public string SpentMessage { get; init; } = string.Empty;
}