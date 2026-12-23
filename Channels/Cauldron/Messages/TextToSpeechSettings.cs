namespace Cauldron.Messages;

/// <summary>Morgana's voice as <c>Cauldron:TextToSpeech</c> describes it: the vendor that speaks for her, how it is asked, what it costs and how long a conversation may listen.</summary>
public record TextToSpeechSettings
{
    /// <summary>Whether Morgana has a voice; off, the page offers no way to hear her and nothing is ever sent to the vendor.</summary>
    public bool Enabled { get; init; }

    /// <summary>The name of the vendor that speaks, any casing.</summary>
    public string Provider { get; init; } = string.Empty;

    /// <summary>The seconds that the vendor may stay silent, before the first sound and between one piece and the next, before the reply is left to be read.</summary>
    public int TimeoutSeconds { get; init; }

    /// <summary>Where the vendor answers and under which key.</summary>
    public TextToSpeechConnection Connection { get; init; } = new();

    /// <summary>Which voice speaks; its manner is each speaker's own and comes with the reply.</summary>
    public TextToSpeechOptions Options { get; init; } = new();

    /// <summary>What the vendor charges.</summary>
    public TextToSpeechPricing Pricing { get; init; } = new();

    /// <summary>The budget that a conversation may spend on listening.</summary>
    public TextToSpeechDustLimiting DustLimiting { get; init; } = new();
}

/// <summary>The access to the vendor.</summary>
public record TextToSpeechConnection
{
    /// <summary>The secret key of the subscription that pays for the voice.</summary>
    public string ApiKey { get; init; } = string.Empty;

    /// <summary>The base address of the service, which also chooses the region where a vendor offers more than one.</summary>
    public string Endpoint { get; init; } = string.Empty;
}

/// <summary>The voice that Morgana speaks with.</summary>
public record TextToSpeechOptions
{
    /// <summary>The name under which the vendor serves the model.</summary>
    public string ModelId { get; init; } = string.Empty;

    /// <summary>The name under which the vendor serves the voice.</summary>
    public string VoiceId { get; init; } = string.Empty;

    /// <summary>The options that only one vendor reads, such as the <c>Style</c> of Google or the stability of others, by name.</summary>
    public Dictionary<string, string> AdditionalProperties { get; init; } = [];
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