using System.Globalization;
using System.Text;
using Morgana.Contracts;
using Morgana.Terminal.Messages;
using Spectre.Console;

namespace Morgana.Terminal.Services;

/// <summary>
/// The options a reply offers, as a channel that declares quick replies shows them in place of the prompt.
/// While they are on offer they are the prompt of the turn, so the text input is suspended. The key loop reads the offer
/// without a lock through IsOffering, while every other call comes under the render lock of the UI that owns it.
/// An option that carries fields opens its form in place of the options and asks for one value at a time, as a command does
/// for its own. The line being typed stays the prompt's: the form holds the question and never the keystrokes.
/// </summary>
public sealed class QuickReplyPromptService
{
    /// <summary>The foreground of the options that are not highlighted, the dimmed grey the rich card body uses.</summary>
    private const string RestingForeground = "grey70";

    /// <summary>The style of the controls line.</summary>
    private const string HintStyle = "grey54 italic";

    /// <summary>The controls line, which names the command palette too, since a terminal gives no cue that an option can be picked.</summary>
    private const string HintText = "↑↓ move · Enter choose · / commands · Esc quit";

    /// <summary>The controls line of a form, where Enter answers a question instead of sending a turn.</summary>
    private const string FormHintText = "Enter accepts · Esc back to the options";

    /// <summary>The style of a question of the form, the dimmed grey that a command's own questions wear.</summary>
    private const string QuestionStyle = "grey70";

    /// <summary>The style of the line saying why an answer was refused, which is a refusal rather than a hint.</summary>
    private const string RefusalStyle = "orange1";

    /// <summary>The spelling of a day that the form asks for, the one that cannot be read with day and month swapped.</summary>
    private const string DateSpelling = "yyyy-MM-dd";

    /// <summary>Measures and cuts every row to the width that the UI's row budget counts on.</summary>
    private readonly TerminalCellService cells;

    /// <summary>Colours the option that closes the branch the conversation is in.</summary>
    private readonly TerminalTheme theme;

    /// <summary>Backing store of <see cref="IsOffering"/>, written under the render lock and read by the key loop without it.</summary>
    private volatile bool isOffering;

    /// <summary>The options of the current turn; null when none are on offer.</summary>
    private IReadOnlyList<QuickReply>? offeredReplies;

    /// <summary>The position of the highlighted option among <see cref="offeredReplies"/>.</summary>
    private int highlightedIndex;

    /// <summary>The option whose form is open; null while none is.</summary>
    private QuickReply? formReply;

    /// <summary>What the user has answered so far on the form, by field.</summary>
    private readonly Dictionary<string, string> fieldValues = [];

    /// <summary>The items given so far for the list being asked.</summary>
    private readonly List<string> listItems = [];

    /// <summary>Why the last answer was refused, said on screen until the question is answered; null when nothing was.</summary>
    private string? refusedAnswerReason;

    /// <summary>Builds the offer on the cell measurement and the channel's theme.</summary>
    public QuickReplyPromptService(TerminalCellService cells, TerminalTheme theme)
    {
        // The offer measures its rows with the UI's own cells and paints them in the channel's theme.
        this.cells = cells;
        this.theme = theme;
    }

    /// <summary>Tells whether options are on offer, which suspends the text input until one is picked or the offer is dismissed.</summary>
    public bool IsOffering => isOffering;

    /// <summary>Tells whether the form of an option is open, which gives the prompt's Enter a different meaning.</summary>
    public bool IsFormOpen => formReply is not null;

    /// <summary>Puts <paramref name="quickReplies"/> on offer with the highlight on the first.</summary>
    public void Offer(IReadOnlyList<QuickReply> quickReplies)
    {
        // The flag goes up last, so the key loop never sees an offer whose options are not set yet.
        offeredReplies = quickReplies;
        highlightedIndex = 0;
        formReply = null;
        isOffering = true;
    }

    /// <summary>Takes the offer away, for a turn sent in answer to it or a conversation that no longer branches.</summary>
    public void Dismiss()
    {
        // The flag goes down first, so the key loop stops treating keys as picks before the options are gone.
        isOffering = false;
        offeredReplies = null;
        highlightedIndex = 0;
        formReply = null;
    }

    /// <summary>Puts the form away with what it had gathered and brings the options back, the same one highlighted.</summary>
    public void CloseForm()
    {
        // The options own the keys again only once the form no longer does.
        formReply = null;
        isOffering = true;
    }

    /// <summary>
    /// Takes <paramref name="answer"/> for the field being asked, returning the option with its sentence complete once nothing is left to ask.
    /// An answer that the field cannot take leaves the same question standing, as does each item of a list until an empty answer ends it.
    /// </summary>
    public QuickReply? AcceptFieldValue(string answer)
    {
        // With no form open there is nothing to answer.
        if (formReply is not { } openReply)
            return null;

        // Spaces around the answer are the user's: they would show in the middle of the sentence.
        QuickReplyField field = openReply.Fields![fieldValues.Count];
        string fieldValue = answer.Trim();

        // The list decides the spelling, so an answer typed in another case still reads as the agent wrote it.
        if (field.Input == QuickReplyFieldInput.Choice)
            fieldValue = field.Options!.FirstOrDefault(option => string.Equals(option, fieldValue, StringComparison.OrdinalIgnoreCase)) ?? string.Empty;

        // What the sentence has a place for cannot be left out and nothing given can be of another kind.
        bool isRequired = openReply.Requires(field);
        refusedAnswerReason = field.Input switch
        {
            // Nothing is owed to an optional question; a choice emptied above was a word outside its list, which is told apart by what was typed.
            _ when !isRequired && answer.Trim().Length == 0 => null,
            // The items already given are enough for a list, so an empty answer ends it.
            QuickReplyFieldInput.List when listItems.Count > 0 => null,
            // A whole number, the only one that the contract knows.
            QuickReplyFieldInput.Number when !int.TryParse(fieldValue, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _) => "This takes a whole number",
            // One spelling alone, since any other could swap day and month.
            QuickReplyFieldInput.Date when !DateOnly.TryParseExact(fieldValue, DateSpelling, CultureInfo.InvariantCulture, DateTimeStyles.None, out _) => "This takes a day written as year-month-day",
            // An answer outside the list was emptied above.
            QuickReplyFieldInput.Choice when fieldValue.Length == 0 => "This takes one of the choices",
            // Any words will do, as long as there are some.
            _ when fieldValue.Length == 0 => "This cannot be left out",
            // The answer goes into the sentence.
            _ => null
        };

        // The question stays with the reason under it.
        if (refusedAnswerReason is not null)
            return null;

        // A list goes on asking for its next item until an empty answer ends it.
        if (field.Input == QuickReplyFieldInput.List && fieldValue.Length > 0)
        {
            listItems.Add(fieldValue);
            return null;
        }

        // The next question is the first field without a value; one skipped keeps an empty value, so that it is not asked again.
        // The items of a list are handed over one per line, as the sentence expects them. The next list starts from none.
        fieldValues[field.Id] = field.Input == QuickReplyFieldInput.List ? string.Join('\n', listItems) : fieldValue;
        listItems.Clear();
        if (fieldValues.Count < openReply.Fields.Count)
            return null;

        // The form has done its work: the option is sent as if it had carried this sentence from the start.
        CloseForm();
        return openReply.WithFieldValues(fieldValues);
    }

    /// <summary>
    /// The option that <paramref name="key"/> picks, Enter on the highlighted one; null for any other key and for an option that opens its form instead.
    /// The arrows work on both axes so the user need not guess how the options are laid out. The offer stands until Dismiss,
    /// since the caller sends the pick before the prompt changes.
    /// </summary>
    public QuickReply? HandleKey(ConsoleKey key)
    {
        // The offer may have been dismissed between the key loop's lock-free read and this call
        if (offeredReplies is not { Count: > 0 } replies)
            return null;

        // Keys not listed here mean nothing to the offer
        switch (key)
        {
            // Up and Left walk towards the first option, wrapping to the last
            case ConsoleKey.UpArrow or ConsoleKey.LeftArrow:
                highlightedIndex = (highlightedIndex - 1 + replies.Count) % replies.Count;
                return null;

            // Down and Right walk towards the last option, wrapping to the first
            case ConsoleKey.DownArrow or ConsoleKey.RightArrow:
                highlightedIndex = (highlightedIndex + 1) % replies.Count;
                return null;

            // Enter on an option that needs values asks for them: its sentence is not ready to be sent
            case ConsoleKey.Enter when replies[highlightedIndex].Fields is { Count: > 0 }:
                fieldValues.Clear();
                listItems.Clear();
                refusedAnswerReason = null;
                formReply = replies[highlightedIndex];

                // The text prompt takes the keys back, since the answers are typed there
                isOffering = false;
                return null;

            // Enter picks what is highlighted
            case ConsoleKey.Enter:
                return replies[highlightedIndex];

            // Any other key leaves the offer as it was
            default:
                return null;
        }
    }

    /// <summary>The form as rows of at most <paramref name="width"/> cells: the option being filled in, the question asked, then the controls; empty when no form is open.</summary>
    public List<Markup> RenderForm(int width)
    {
        // With no form open there is nothing to draw.
        if (formReply is not { } openReply)
            return [];

        // How many questions there are is told from the first one: they come one at a time and nothing else would say it.
        QuickReplyField field = openReply.Fields![fieldValues.Count];
        bool isRequired = openReply.Requires(field);
        string title = $"{openReply.Label} · {fieldValues.Count + 1} of {openReply.Fields.Count}{(isRequired ? string.Empty : " (optional)")}";

        // What the question takes is said with it, since a terminal has no control that shows it.
        string question = field.Input switch
        {
            // The choices are the answer to be typed.
            QuickReplyFieldInput.Choice => $"{field.Label} ({string.Join(", ", field.Options!)})",
            // The order of the parts is what the user could get wrong.
            QuickReplyFieldInput.Date => $"{field.Label} (year-month-day)",
            // Words and numbers need no instructions.
            _ => field.Label
        };

        // Both arrive from the network; the question wraps because cutting it could hide a choice.
        List<Markup> rows =
        [
            new Markup($"[{theme.MorganaColor}]{Markup.Escape(cells.Trunc(cells.SanitizeForTerminal(title), width))}[/]"),
            .. cells.WrapWords(cells.SanitizeForTerminal(question), width).Select(slice => new Markup($"[{QuestionStyle}]{Markup.Escape(slice)}[/]"))
        ];

        // The prompt is cleared at every item, so the list would otherwise show nothing of what it already holds.
        if (listItems.Count > 0)
            rows.Add(new Markup($"[{QuestionStyle}]{Markup.Escape(cells.Trunc(cells.SanitizeForTerminal($"  {string.Join(", ", listItems)}"), width))}[/]"));

        // What was refused is said where it happened, so an Enter that did nothing does not read as a dead key.
        if (refusedAnswerReason is { } reason)
            rows.Add(new Markup($"[{RefusalStyle}]{Markup.Escape(cells.Trunc(reason, width))}[/]"));

        // What an empty Enter does changes with the question and nothing else on screen would suggest it.
        string controls = (listItems.Count, isRequired) switch
        {
            // The list holds something, so it can be closed.
            (> 0, _) => $"{FormHintText} · empty Enter ends the list",
            // The value is not owed.
            (_, false) => $"{FormHintText} · empty Enter skips it",
            // An empty Enter would be refused.
            _ => FormHintText
        };

        // The rows of the form, top to bottom.
        rows.Add(new Markup($"[{HintStyle}]{Markup.Escape(cells.Trunc(controls, width))}[/]"));
        return rows;
    }

    /// <summary>The offer as rows of at most <paramref name="width"/> cells: the controls line, then one option per row; empty when nothing is on offer.</summary>
    public List<Markup> RenderPrompt(int width)
    {
        // Nothing on offer draws nothing
        if (offeredReplies is not { } replies)
            return [];

        // The controls line opens the surface, cell-wrapped so it too keeps to one markup per row
        List<Markup> rows = [.. cells.Wrap(HintText, width).Select(slice => new Markup($"[{HintStyle}]{Markup.Escape(slice)}[/]"))];

        // The options stack vertically, the highlighted one inverted
        for (int index = 0; index < replies.Count; index++)
            rows.Add(RenderOption(replies[index], index == highlightedIndex, width));

        // The controls line and the options, top to bottom.
        return rows;
    }

    /// <summary>One option as its own row: a caret, then the padded label, truncated so that caret and padding never push it past <paramref name="width"/>.</summary>
    private Markup RenderOption(QuickReply reply, bool highlighted, int width)
    {
        // The label comes from the network, so it is cleaned before it is measured and cut.
        // An option that will ask for something first ends with the dots that say so on any menu.
        string label = cells.Trunc(cells.SanitizeForTerminal(reply.Fields is { Count: > 0 } ? $"{reply.Label} …" : reply.Label), Math.Max(1, width - 4));

        // The caret is two columns wide whether lit or not, which keeps the options aligned
        StringBuilder rowMarkup = new(width + 32);
        if (highlighted)
            rowMarkup.Append('[').Append(TerminalTheme.UserColor).Append("]❯[/] ");
        else
            rowMarkup.Append("  ");

        // The label sits in a padded chip styled by its kind and highlight
        rowMarkup.Append('[').Append(ChipStyle(reply, highlighted)).Append("] ").Append(Markup.Escape(label)).Append(" [/]");

        // The option as one markup of at most the width.
        return new Markup(rowMarkup.ToString());
    }

    /// <summary>
    /// The style of an option's label: Morgana's colour for one that hands the conversation back, the user's colour or grey otherwise.
    /// An ordinary option inverts to dark on the user's colour when highlighted and rests in grey otherwise; one that terminates
    /// the branch wears the Morgana colour instead, which tells at a glance where picking it leads.
    /// </summary>
    private string ChipStyle(QuickReply reply, bool highlighted)
    {
        // An option that closes the branch is tinted in Morgana's colour
        if (reply.Termination == true)
            return highlighted ? $"white on {theme.MorganaColor}" : theme.MorganaColor;

        // Any other option follows the user's accent when highlighted
        return highlighted ? $"black on {TerminalTheme.UserColor}" : RestingForeground;
    }
}