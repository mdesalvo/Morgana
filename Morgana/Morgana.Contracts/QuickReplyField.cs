using System.Text.Json.Serialization;

namespace Morgana.Contracts;

/// <summary>
/// One value that a quick reply asks of the user before it is sent, drawn as an input of the form that the button opens.
/// A field that the reply's Value does not name is optional and the user may leave it empty.
/// </summary>
/// <param name="Id">The name that the reply's Value carries between braces where this value goes.</param>
/// <param name="Label">The question that the user reads beside the input.</param>
/// <param name="Input">The kind of value, which decides the input that the channel draws.</param>
/// <param name="Options">The entries to choose from, for a choice alone.</param>
public record QuickReplyField(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("input")] QuickReplyFieldInput Input,
    [property: JsonPropertyName("options")] List<string>? Options=null);

/// <summary>The kinds of value that a <see cref="QuickReplyField"/> takes, all of which a channel drawing forms must be able to draw.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<QuickReplyFieldInput>))]
public enum QuickReplyFieldInput
{
    /// <summary>Words of the user's own, a name or a code among them.</summary>
    [JsonStringEnumMemberName("text")] Text,
    /// <summary>A whole number.</summary>
    [JsonStringEnumMemberName("number")] Number,
    /// <summary>A day of the calendar.</summary>
    [JsonStringEnumMemberName("date")] Date,
    /// <summary>One entry of a short list, which <see cref="QuickReplyField.Options"/> carries.</summary>
    [JsonStringEnumMemberName("choice")] Choice,
    /// <summary>As many items as the user wants, each a row in words of their own.</summary>
    [JsonStringEnumMemberName("list")] List
}