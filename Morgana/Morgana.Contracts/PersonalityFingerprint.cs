using System.Text.Json.Serialization;

namespace Morgana.Contracts;

/// <summary>The manner of the agent behind a reply, told on three levels so that any speech service finds the one it understands.</summary>
/// <remarks>Its prompt is prose of the agent's own system prompt, so a channel with a public client keeps it on its server.</remarks>
/// <param name="Prompt">Morgana's personality followed by the agent's, for the services directed in words.</param>
/// <param name="Tags">The tags that the agent declares, none repeated; Morgana's own for an agent that declares none.</param>
/// <param name="Variation">How much the delivery varies, from -1 for level to 1 for vivid; 0 is the voice as its vendor made it.</param>
/// <param name="Speed">How quickly the agent speaks, from -1 for slow to 1 for quick; 0 is the voice as its vendor made it.</param>
public record PersonalityFingerprint(
    [property: JsonPropertyName("prompt")] string Prompt,
    [property: JsonPropertyName("tags")] IReadOnlyList<PersonalityTag> Tags,
    [property: JsonPropertyName("variation")] double Variation,
    [property: JsonPropertyName("speed")] double Speed);

/// <summary>A lasting way of speaking, never the emotion of a moment.</summary>
/// <remarks>The list is closed so that every speech service can be taught all of it; it travels by name, as the prompts declare it.</remarks>
[JsonConverter(typeof(JsonStringEnumConverter<PersonalityTag>))]
public enum PersonalityTag
{
    /// <summary>Quick and to the point.</summary>
    Brisk,
    /// <summary>Even, with no hurry and no swings.</summary>
    Calm,
    /// <summary>Practical and plain, as between neighbours.</summary>
    DownToEarth,
    /// <summary>Decided, leaving no doubt about what is said.</summary>
    Firm,
    /// <summary>Composed and at a respectful distance.</summary>
    Formal,
    /// <summary>Soft, with no edge in the voice.</summary>
    Gentle,
    /// <summary>Full of energy and variety.</summary>
    Lively,
    /// <summary>Veiled, as if more were known than is being said.</summary>
    Mysterious,
    /// <summary>Willing to take the time that the listener needs.</summary>
    Patient,
    /// <summary>Light, with a smile in the voice.</summary>
    Playful,
    /// <summary>Every figure and every word said distinctly.</summary>
    Precise,
    /// <summary>Steady enough to put a worried listener at ease.</summary>
    Reassuring,
    /// <summary>Grave, for matters of weight.</summary>
    Solemn,
    /// <summary>Slow on purpose, leaving room between the words.</summary>
    Unhurried,
    /// <summary>Close and well-disposed to whoever listens.</summary>
    Warm
}