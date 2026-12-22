using System.Text.Json.Serialization;

namespace Morgana.Contracts;

/// <summary>
/// Interactive button displayed to the user for quick action selection.
/// The model generates quick replies through tool calls and this record is deserialised from them, so its shape is a stable contract.
/// </summary>
/// <param name="Id">Typically matches the intent name or action the button stands for.</param>
/// <param name="Label">The text shown on the button.</param>
/// <param name="Value">The message text sent on the user's behalf when the button is clicked.</param>
/// <param name="Termination">Reserved flag marking the button as an "exit to Morgana".</param>
/// <param name="Fields">The values that the user gives on a form before the button sends: Value carries each field's id between braces where its value goes. Null when the button sends at once.</param>
public record QuickReply(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("value")] string Value,
    [property: JsonPropertyName("termination")] bool? Termination=false,
    [property: JsonPropertyName("fields")] List<QuickReplyField>? Fields=null)
{
    // The visual characters that the button frame adds around its label.
    private const int ButtonPadding = 4;

    /// <summary>
    /// Estimated rendering footprint of this button in visual characters.
    /// Only the visible label contributes because Id and Value are wire-only and never surface to the user.
    /// </summary>
    public int EstimateCost() => Label.Length + ButtonPadding;

    /// <summary>The button for a channel that draws no form, which sends its label instead of a sentence with placeholders nobody can fill in.</summary>
    public QuickReply WithoutFields() =>
        // A button that asks for nothing already sends a whole sentence.
        Fields is { Count: > 0 } ? this with { Value = Label, Fields = null } : this;

    /// <summary>The button once its form is filled in, whose sentence carries <paramref name="fieldValues"/> in the place of each field's id.</summary>
    public QuickReply WithFieldValues(IReadOnlyDictionary<string, string> fieldValues)
    {
        // The channel sends a form only with every field filled in, so no placeholder is left in the sentence.
        // A day enters as year-month-day: a month in words would speak a language that may not be the conversation's.
        string sentence = Value;
        foreach (QuickReplyField field in Fields ?? [])
            sentence = sentence.Replace($"{{{field.Id}}}", fieldValues.GetValueOrDefault(field.Id, string.Empty), StringComparison.Ordinal);

        // Without its fields the button is an ordinary one: Morgana receives a sentence and never learns that a form wrote it.
        return this with { Value = sentence, Fields = null };
    }
}