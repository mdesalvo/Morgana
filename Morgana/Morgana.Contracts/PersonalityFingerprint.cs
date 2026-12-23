using System.Text.Json.Serialization;

namespace Morgana.Contracts;

/// <summary>The manner of the agent behind a reply, told on three levels so that any speech service finds the one it understands.</summary>
/// <remarks>Its prompt is prose of the agent's own system prompt, so a channel with a public client keeps it on its server.</remarks>
/// <param name="Prompt">Morgana's personality followed by the agent's, for the services directed in words.</param>
/// <param name="Tags">Morgana's own tags followed by those the agent adds to them, none repeated.</param>
/// <param name="Expressiveness">How much the delivery varies, from -1 for level to 1 for vivid; 0 is Morgana's own.</param>
/// <param name="Pace">How quickly the agent speaks, from -1 for slow to 1 for quick; 0 is Morgana's own.</param>
public record PersonalityFingerprint(
    [property: JsonPropertyName("prompt")] string Prompt,
    [property: JsonPropertyName("tags")] IReadOnlyList<PersonalityTag> Tags,
    [property: JsonPropertyName("expressiveness")] double Expressiveness,
    [property: JsonPropertyName("pace")] double Pace);

/// <summary>A lasting way of speaking, never the emotion of a moment.</summary>
/// <remarks>The list is closed so that every speech service can be taught all of it; it travels by name, as the prompts declare it.</remarks>
[JsonConverter(typeof(JsonStringEnumConverter<PersonalityTag>))]
public enum PersonalityTag
{
    /// <summary>Close and well-disposed to whoever listens.</summary>
    Warm,
    /// <summary>Soft, with no edge in the voice.</summary>
    Gentle,
    /// <summary>Willing to take the time that the listener needs.</summary>
    Patient,
    /// <summary>Steady enough to put a worried listener at ease.</summary>
    Reassuring,
    /// <summary>Even, with no hurry and no swings.</summary>
    Calm,
    /// <summary>Slow on purpose, leaving room between the words.</summary>
    Unhurried,
    /// <summary>Quick and to the point.</summary>
    Brisk,
    /// <summary>Full of energy and variety.</summary>
    Lively,
    /// <summary>Light, with a smile in the voice.</summary>
    Playful,
    /// <summary>Decided, leaving no doubt about what is said.</summary>
    Firm,
    /// <summary>Composed and at a respectful distance.</summary>
    Formal,
    /// <summary>Every figure and every word said distinctly.</summary>
    Precise,
    /// <summary>Grave, for matters of weight.</summary>
    Solemn,
    /// <summary>Practical and plain, as between neighbours.</summary>
    DownToEarth
}