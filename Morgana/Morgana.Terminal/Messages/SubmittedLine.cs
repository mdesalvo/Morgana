using Morgana.Contracts;

namespace Morgana.Terminal.Messages;

/// <summary>
/// What Enter took off the prompt: the line and what it resolved to while the palette's highlight still belonged to it.
/// Resolved before anything is awaited, so the prompt can be cleared at once.
/// </summary>
/// <param name="Text">The line as typed; the value given to what the form was asking for while a form is open.</param>
/// <param name="Command">The command the palette resolved the line to; null when the line is no command line or names none.</param>
/// <param name="WasFillingIn">True when the line answered a form, of a command or of a quick reply, rather than opening a turn or a command.</param>
/// <param name="FormInvocation">The command the form has just gathered every value for; null while the form is still asking.</param>
/// <param name="CompletedReply">The quick reply whose form has just gathered every value; null while the form is still asking.</param>
public sealed record SubmittedLine(
    string Text,
    CommandDescriptor? Command,
    bool WasFillingIn,
    CommandInvocation? FormInvocation,
    QuickReply? CompletedReply);