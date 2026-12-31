using System.ComponentModel;
using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Morgana.AI.Adapters;
using Morgana.AI.Providers;
using Morgana.Contracts;

namespace Morgana.AI.Abstractions;

/// <summary>
/// Base class of every tool class, holding the base tools every agent has ahead of its own and the session of the turn in flight.
/// What a tool returns states facts (what was written, what the response does and does not carry) and never instructs:
/// it reaches the model mid-turn from outside the composed prompt, the one layer with no declared precedence.
/// A tool that needs the agent to behave a certain way is asking for a line of domain Instructions or for a global policy.
/// </summary>
public class MorganaTool
{
    /// <summary>
    /// How deep sections may nest below a card's own components, which sit at level 0: the card plus three levels of sections.
    /// It is measured as the RichCardUsage policy and the tool's description state it, so the refusal speaks the model's own terms.
    /// </summary>
    private const int MaxCardDepth = 3;

    /// <summary>The most components a card may hold, those inside sections included.</summary>
    private const int MaxCardComponents = 50;

    /// <summary>The most tools that a presentation shows as buttons: past it the user would read a menu and a model drops the entries it is asked to write.</summary>
    private const int MaxPresentationButtons = 8;

    /// <summary>
    /// Writes the tool's diagnostics, the context-access lines among them.
    /// Those lines are the only trace of a context variable's name, which the PromptHarness parses.
    /// </summary>
    protected readonly ILogger toolLogger;

    /// <summary>
    /// Returns the context provider, the session and the conversation of the turn in flight.
    /// It is called on every tool invocation, because a tool instance outlives the turn whose session it serves.
    /// </summary>
    protected readonly Func<ToolContext> getToolContext;

    /// <summary>Binds the tool to its logger and to the source of the turn in flight, as <see cref="Adapters.MorganaAgentAdapter"/> wires every tool class.</summary>
    /// <param name="toolLogger">Writes the tool's diagnostics.</param>
    /// <param name="getToolContext">Returns the <see cref="ToolContext"/> of the turn in flight.</param>
    public MorganaTool(
        ILogger toolLogger,
        Func<ToolContext> getToolContext)
    {
        this.toolLogger = toolLogger;
        this.getToolContext = getToolContext;
    }

    // =========================================================================
    // CONTEXT SYSTEM TOOLS
    // =========================================================================

    /// <summary>Reads a variable from the agent's context, answering its value or the fact that it is not held.</summary>
    /// <param name="variableName">The variable to read, such as <c>customerCode</c>.</param>
    /// <returns>The held value; otherwise the line saying the variable is not in context.</returns>
    [Description("Reads a value from a CLOSED vocabulary of agent-context keys. Legal variable names are ONLY names a tool's own description flags as a context-scoped input — its 'CONTEXT-SCOPED INPUTS OF THIS TOOL' line (for example 'customerCode') — or reserved ephemeral keys used by the framework. Call this tool BEFORE asking the user for any such value — if it returns a value, USE IT; ask the user only if it reports missing. While the lookup is pending you have learned nothing yet, so do NOT write text asking the user for the very value you are looking up: resolve it first, then write once, against what you then know. A question your own next tool call answers reaches the user as a demand for something you already had. NEVER call this tool with a name taken from the user's message (a species, product code, entity, or topic the user is asking ABOUT) — those are query subjects, not variable names; use your domain tool to look them up instead.")]
    public Task<object> GetContextVariable(
        [Description("The name of the variable for which you are requesting read access to the agent's context (for example: customerCode)")] string variableName)
    {
        // This agent's own context, into which the shared registry was merged at the start of the turn:
        // a value the user gave a colleague answers here too.
        ToolContext ctx = getToolContext();
        object? value = ctx.Provider.GetVariable(ctx.Session, variableName);

        // A held value answers the lookup and the user is not asked for it.
        if (value != null)
        {
            toolLogger.LogInformation(
                Constants.ObservableLogs.ContextHit,
                Constants.ObservableLogs.ToolName, GetType().Name, Constants.ObservableLogs.Hit, variableName, value);

            return Task.FromResult(value);
        }

        toolLogger.LogInformation(
            Constants.ObservableLogs.ContextMiss,
            Constants.ObservableLogs.ToolName, GetType().Name, Constants.ObservableLogs.Miss, variableName);

        // The variable is not held: from here on asking the user for it is legitimate.
        return Task.FromResult<object>(
            $"Information {variableName} not available in context: you need to engage SetContextVariable to set it.");
    }

    /// <summary>
    /// Writes a variable to the agent's context, answering what was written or that no tool declares the name.
    /// A variable that a tool parameter declares as shared also reaches the conversation's <c>shared_context</c>, where every other agent reads it.
    /// </summary>
    /// <param name="variableName">The variable to write, such as <c>customerCode</c>.</param>
    /// <param name="variableValue">The value to store.</param>
    /// <returns>The line naming the variable and the value written; otherwise the reason nothing was written.</returns>
    [Description("Writes a value to a CLOSED vocabulary of agent-context keys. Legal variable names are ONLY names a tool's own description flags as a context-scoped input — its 'CONTEXT-SCOPED INPUTS OF THIS TOOL' line (for example 'customerCode') — or reserved ephemeral keys managed by the framework. The only legitimate writes are values for such an input — and every such value you obtain MUST be written, whether the user gave it in answer to your question or volunteered it unprompted in their very first message. Write it as soon as you have it, before or alongside the tool call that consumes it; a value you merely pass to a tool without persisting is gone for every later turn. NEVER invent a variable name, NEVER store user input under a new key, NEVER use this tool to 'save progress', 'grant access', 'remember what the user said', or mirror the subject of the user's question. If you feel the urge to invent a key, STOP: call your domain tool or answer the user in plain text instead.")]
    public async Task<object> SetContextVariable(
        [Description("The name of the variable for which you are requesting write access to the agent's context (for example: 'customerCode')")] string variableName,
        [Description("The value of the variable for which you are requesting write access to the agent's context")] string variableValue)
    {
        ToolContext ctx = getToolContext();

        // An invented name would be declared to the model on every later turn.
        if (!ctx.Provider.IsDeclaredByTool(variableName))
        {
            toolLogger.LogWarning(
                Constants.ObservableLogs.ContextSetRefused,
                Constants.ObservableLogs.ToolName, GetType().Name, Constants.ObservableLogs.Set, variableName);
            return $"Error: '{variableName}' is not a context-scoped input of any of your tools. Nothing was written.";
        }

        // Written to the session of the turn in flight, which also forwards a shared variable to the registry.
        await ctx.Provider.SetVariableAsync(ctx.Session, variableName, variableValue);

        toolLogger.LogInformation(
            Constants.ObservableLogs.ContextSet,
            Constants.ObservableLogs.ToolName, GetType().Name, Constants.ObservableLogs.Set, variableName, variableValue);

        // The write confirmed with the value stored, so the model sees what it now holds.
        return $"Information {variableName} inserted in context with value: {variableValue}";
    }

    // =========================================================================
    // TURN ENDING SYSTEM TOOL
    // =========================================================================

    /// <summary>
    /// Hands the conversation back to Morgana when the user takes their leave.
    /// An agent stays in service by default, so this out-of-band signal is the one declaration a turn makes about where the conversation goes next.
    /// </summary>
    /// <returns>The line confirming the hand-back; otherwise the reason the agent remains in service.</returns>
    [Description("Call this tool only when the user takes their leave of you: it hands the conversation back to Morgana. In every other turn you remain in service and need no call. Call it before writing your text response: your farewell is the last thing in the turn. Never write a marker, token, tag or symbol in your text to mean it. Quick replies and a rich card keep you in service whatever this tool says: a turn offering a choice awaits the answer.")]
    public async Task<object> SetTurnEnding()
    {
        ToolContext ctx = getToolContext();

        // A card or buttons await the user's answer, so the agent stays in service.
        string? turnOffer =
            ctx.Provider.GetFrameworkKeyValue(ctx.Session, Constants.ContextKeys.RichCard) is not null ? "a rich card"
            : ctx.Provider.GetFrameworkKeyValue(ctx.Session, Constants.ContextKeys.QuickReplies) is not null ? "quick replies"
            : null;

        if (turnOffer != null)
        {
            toolLogger.LogWarning("SetTurnEnding called in a turn that carries {TurnOffer}", turnOffer);
            return $"Error: No turn ending was set. This turn carries {turnOffer}, so your work is not concluded: you remain in service." + NothingReachedUserFact();
        }

        // Read by the agent at the end of the turn, which is when the conversation actually returns to Morgana.
        await ctx.Provider.SetVariableAsync(ctx.Session, Constants.ContextKeys.TurnEnding, true);

        toolLogger.LogInformation("LLM handed the conversation back to Morgana via SetTurnEnding tool");

        // The hand-back confirmed, with the fact that the farewell is still to be written while it is.
        return "Turn ending set: once this turn ends, the conversation returns to Morgana." + NothingReachedUserFact();
    }

    /// <summary>
    /// States that the turn has shown the user nothing yet; once the turn has written some text it states nothing.
    /// A presentation tool is called before the text it accompanies, so its result is the last thing the model reads before writing:
    /// told as a fact, it shows that the words are still owed, while a turn that already wrote them reads nothing inviting it to write them twice.
    /// </summary>
    private static string NothingReachedUserFact()
    {
        // The messages the tool loop runs on: the history, the turn's phrase and what the model answered since.
        // Outside a tool loop nobody knows what the turn has written, so no fact is claimed.
        IList<ChatMessage>? loopMessages = FunctionInvokingChatClient.CurrentContext?.Messages;
        if (loopMessages is null)
            return string.Empty;

        // Back from the newest message to the turn's phrase: whatever precedes it the user read in an earlier turn.
        for (int index = loopMessages.Count - 1; index >= 0 && loopMessages[index].Role != ChatRole.User; index--)
        {
            // Only the model's own text reaches the user: a tool call or a thinking block carries none.
            if (loopMessages[index].Role == ChatRole.Assistant
                && loopMessages[index].Contents.OfType<TextContent>().Any(textContent => !string.IsNullOrWhiteSpace(textContent.Text)))
                return string.Empty;
        }

        // The turn has written nothing yet: its text is what the user will read.
        return " Nothing has reached the user in this turn yet.";
    }

    // =========================================================================
    // QUICK REPLY SYSTEM TOOL
    // =========================================================================

    /// <summary>Attaches the buttons the channel draws below the turn's text.</summary>
    /// <param name="quickReplies">The buttons, each with its id, label and value, the optional termination flag and the optional fields of its form.</param>
    /// <returns>The line confirming how many buttons the user will see; otherwise the reason they were refused.</returns>
    [Description("Draws the interactive buttons the user can click. Call this tool BEFORE writing your text response — the buttons render below the message. WHETHER a turn emits buttons at all and which ones is decided entirely by the Quick Reply Doctrine; this tool only draws what that rule has already settled.")]
    public async Task<object> SetQuickReplies(
        [Description("Array of button definitions. Each button: 'id' (unique), 'label' (display text in a few words, emoji encouraged), 'value' (the complete message sent on the user's behalf on click) and optionally 'termination' (boolean, exit button only) or 'fields'. A button with 'fields' opens a form with one input per field and the user's answers complete 'value' before it is sent. Each field: 'id' (the name that 'value' carries between braces where the answer goes), 'label' (the question to the user, in the words they would use), 'input' ('text', 'number', 'date', 'choice' or 'list') and 'options' (array of strings, for 'choice' only). Use 'list' when the tool takes an array: one field asks for everything that an item needs and the user adds one row per item. A field that 'value' does not name is optional: the user may leave it empty. Format: [{\"id\":\"option1\",\"label\":\"🔧 Option 1\",\"value\":\"User message for option 1\"},{\"id\":\"option2\",\"label\":\"🔧 Option 2\",\"value\":\"User message for option 2 with {first} and {second}\",\"fields\":[{\"id\":\"first\",\"label\":\"Question for the first value\",\"input\":\"text\"},{\"id\":\"second\",\"label\":\"Question for a value with many items\",\"input\":\"list\"},{\"id\":\"third\",\"label\":\"Question for an optional value\",\"input\":\"text\"}]}]. Labels are action-oriented; values read as something the user would actually type.")] List<QuickReply> quickReplies)
    {
        ToolContext ctx = getToolContext();

        // In a presentation it is settled beforehand which buttons there are, whatever the model offers here.
        if (ctx.Provider.GetFrameworkKeyValue(ctx.Session, Constants.ContextKeys.Presentation) is string presentationJson)
        {
            List<Records.PresentationButton> presentationButtons = JsonSerializer.Deserialize<List<Records.PresentationButton>>(presentationJson, Records.DefaultJsonSerializerOptions)!;

            // An agent of many tools is told in words: the few buttons that a model picks out of them would hide the others.
            if (presentationButtons.Count == 0)
            {
                toolLogger.LogWarning("SetQuickReplies refused the buttons of a presentation told in words");
                return "Error: No quick replies were set. This presentation is told in words alone.";
            }

            // What arrives is read for its words, which go back into the buttons as they were prepared.
            quickReplies = GetPresentationReplies(presentationButtons, quickReplies ?? []);
        }

        // No buttons leaves the turn's context untouched: the model reads that nothing was set.
        if (quickReplies == null || quickReplies.Count == 0)
        {
            toolLogger.LogWarning("SetQuickReplies called with no quick replies");
            return "Warning: No quick replies were set (empty data).";
        }

        // One faulty button refuses them all: the user would find it blank or press it and send a broken sentence.
        foreach (QuickReply quickReply in quickReplies)
        {
            // The sentence with the place of every field taken out: a brace still standing is a placeholder without its field.
            List<QuickReplyField> quickReplyFields = quickReply.Fields ?? [];
            string sentenceWithoutFields = quickReplyFields.Aggregate(quickReply.Value,
                (sentence, field) => sentence.Replace($"{{{field.Id}}}", string.Empty, StringComparison.Ordinal));

            // The first fault found is the one that the model is told, a button at a time.
            string? refusal = quickReply switch
            {
                // The user could not tell what pressing it would do.
                _ when string.IsNullOrWhiteSpace(quickReply.Label) => "its 'label' is empty",

                // The exit must leave at the first press.
                { Termination: true } when quickReplyFields.Count > 0 => "the exit button carries no 'fields'",

                // A placeholder without its field would reach the agent as it stands.
                _ when sentenceWithoutFields.Contains('{') => "every placeholder in 'value' needs its field",

                // A list with nothing in it could never be answered and the form never sent.
                _ when quickReplyFields.Any(field => field is { Input: QuickReplyFieldInput.Choice, Options: not { Count: > 0 } })
                    => "a 'choice' field needs its 'options'",

                // Any other button can be drawn and sent.
                _ => null
            };

            // The model reads which button is at fault and that the user will see none.
            if (refusal != null)
            {
                toolLogger.LogWarning("SetQuickReplies refused button '{ButtonId}': {Refusal}", quickReply.Id, refusal);
                return $"Error: No quick replies were set. Button '{quickReply.Id}': {refusal}.";
            }
        }

        // Kept in the turn's ephemeral context, where the agent reads them once the turn ends and attaches them to its answer.
        await ctx.Provider.SetVariableAsync(ctx.Session, Constants.ContextKeys.QuickReplies,
            JsonSerializer.Serialize(quickReplies, Records.DefaultJsonSerializerOptions));

        toolLogger.LogInformation("LLM set {Count} quick reply buttons via SetQuickReplies tool", quickReplies.Count);

        // Buttons ask the user to choose, so once their words are written the turn has nothing left to do but wait for the answer.
        // Asked to go on, a model with nothing to add plays the user's part: it presses its own button or fills in its own form and acts on it.
        // The words count when they came with this call and nothing else did: beside a lookup they may only announce it.
        if (FunctionInvokingChatClient.CurrentContext is { FunctionCount: 1 } invocation
            && invocation.Messages.LastOrDefault(message => message.Role == ChatRole.Assistant) is { } callingMessage
            && !string.IsNullOrWhiteSpace(callingMessage.Text))
        {
            // The model is not called again in this turn. It reads this line at the next one, beside what the user answered.
            invocation.Terminate = true;
            return $"Quick reply buttons set successfully. The user will see {quickReplies.Count} interactive options below your message.";
        }

        // The buttons confirmed, with the fact that the text they sit under is still to be written while it is.
        return $"Quick reply buttons set successfully. The user will see {quickReplies.Count} interactive options. Now provide your text response to the user - the quick reply buttons will appear below your message." + NothingReachedUserFact();

        #region Utilities
        List<QuickReply> GetPresentationReplies(List<Records.PresentationButton> presentationButtons, List<QuickReply> writtenReplies)
        {
            // A reply without a label has no words to give, since the user would find its button blank.
            List<QuickReply> labelledReplies = [.. writtenReplies.Where(reply => Records.PresentationButton.HasWords(reply.Label))];

            // A model may rename the buttons it was asked to leave alone. As many strangers as there are buttons left are those buttons, in the same order.
            List<Records.PresentationButton> unnamedButtons = [.. presentationButtons.Where(button => !labelledReplies.Any(reply => IsReplyOf(reply, button)))];
            List<QuickReply> renamedReplies = [.. labelledReplies.Where(reply => !presentationButtons.Any(button => IsReplyOf(reply, button)))];
            bool areRenamedInOrder = unnamedButtons.Count == renamedReplies.Count;

            // The presentation keeps the order of the agent's tools, whatever order the words came in.
            List<QuickReply> presentationReplies = [];
            foreach (Records.PresentationButton button in presentationButtons)
            {
                // The words come under the button's own name or, once renamed, at its place among the others.
                QuickReply? writtenReply = labelledReplies.FirstOrDefault(reply => IsReplyOf(reply, button))
                                           ?? (areRenamedInOrder ? renamedReplies[unnamedButtons.IndexOf(button)] : null);

                // A button that nobody wrote words for is left out: the others are still worth showing.
                if (writtenReply is null)
                {
                    toolLogger.LogWarning("SetQuickReplies found no words for button '{ButtonId}' of the presentation", button.Id);
                    continue;
                }

                presentationReplies.Add(button.WithWords(writtenReply));
            }

            // The buttons as they were prepared, now with their words.
            return presentationReplies;
        }

        bool IsReplyOf(QuickReply reply, Records.PresentationButton button) => string.Equals(reply.Id, button.Id, StringComparison.OrdinalIgnoreCase);
        #endregion
    }

    // =========================================================================
    // RICH CARD SYSTEM TOOL
    // =========================================================================

    /// <summary>Attaches the card the channel draws below the turn's text, refusing one that does not parse, holds nothing or exceeds the card's limits.</summary>
    /// <param name="richCard">The card as a JSON string: title, optional subtitle and components.</param>
    /// <returns>The line confirming the card; otherwise the reason it was refused.</returns>
    [Description("Render structured information as a visual card instead of a wall of text. Use for invoices, profiles, reports, comparisons — any data that benefits from visual hierarchy. Call this tool before writing your text response: the card renders below your message.\n\n=== ROOT STRUCTURE (MANDATORY) ===\n{\"title\": \"string (required)\", \"subtitle\": \"string (optional)\", \"components\": [array (required)]}\nRoot MUST carry 'title' and 'components'. NEVER 'sections', 'data' or any other wrapper.\n\n=== THE 8 COMPONENT TYPES ===\nCompose these like building blocks: pick each one by the SEMANTIC NATURE of the data (labeled field? prose? list? status? picture?), group related ones with 'section', separate groups with 'divider'.\n\n1. text_block — narrative prose: explanations, warnings, notes. Not for labeled data (use key_value) or item lists (use list).\n   content (string, required) · style (optional): \"normal\" (default) | \"bold\" | \"muted\" | \"small\"\n   {\"type\": \"text_block\", \"content\": \"⚠️ Payment is 53 days overdue. Late fees may apply.\", \"style\": \"bold\"}\n\n2. key_value — one labeled field: any \"Label: Value\" datum. For 2+ homogeneous fields side by side use grid instead.\n   key (string, required) · value (string, required) · emphasize (bool, optional, default false)\n   {\"type\": \"key_value\", \"key\": \"Due Date\", \"value\": \"15/12/2025\", \"emphasize\": true}\n\n3. divider — a horizontal rule between logical groups. Not between every component.\n   no properties\n   {\"type\": \"divider\"}\n\n4. list — an enumeration of related items: line items, steps, features. For labeled pairs use key_value or grid.\n   items (array of strings, required) · style (optional): \"bullet\" (default) | \"numbered\" | \"plain\"\n   {\"type\": \"list\", \"items\": [\"Premium 100Mbps Plan: €90.00\", \"Static IP: €5.00\"], \"style\": \"bullet\"}\n\n5. section — a nestable container grouping components under a heading.\n   title (string, required) · subtitle (string, optional) · components (array, required)\n   Max depth 3 from root: components > section > section > section is allowed, a fourth level is not.\n   {\"type\": \"section\", \"title\": \"Billing Details\", \"components\": [{\"type\": \"key_value\", \"key\": \"Period\", \"value\": \"October 2025\"}]}\n\n6. grid — a compact multi-column layout for homogeneous key-value pairs (profile fields, quarterly figures). Items are simple pairs only, never nested content.\n   columns (integer, required, 2-4 recommended) · items (array of {\"key\", \"value\"}, required)\n   {\"type\": \"grid\", \"columns\": 3, \"items\": [{\"key\": \"Q1\", \"value\": \"€45K\"}, {\"key\": \"Q2\", \"value\": \"€52K\"}, {\"key\": \"Q3\", \"value\": \"€48K\"}]}\n\n7. badge — a short status or category tag: Paid, Overdue, Priority, Draft.\n   text (string, required) · variant (optional): \"success\" (positive: Paid, Active) | \"warning\" (attention: Pending, Due Soon) | \"error\" (negative: Overdue, Failed) | \"info\" (New, Beta) | \"neutral\" (default, no semantics)\n   {\"type\": \"badge\", \"text\": \"Overdue\", \"variant\": \"error\"}\n\n8. image — a picture from a URL. Whenever tool output carries an image URL, use this component and NEVER a markdown link inside a text_block.\n   src (string, required) · alt (string, recommended) · caption (string, optional) · size (optional): \"small\" (200px) | \"medium\" (400px, default) | \"large\" (600px) | \"full\" (container width)\n   {\"type\": \"image\", \"src\": \"https://example.com/product.jpg\", \"alt\": \"Premium Widget Model X\", \"caption\": \"In store - €49.99\", \"size\": \"medium\"}\n\n=== RULES ===\nEvery component object carries 'type' as its FIRST property and that type is exactly one of the eight above. Serialize the whole structure to a JSON string before passing it to the tool.\n\n=== EXAMPLES ===\n\nFlat (user profile):\n{\"title\": \"User Profile\", \"subtitle\": \"Account [Number]\", \"components\": [{\"type\": \"image\", \"src\": \"https://example.com/avatar.jpg\", \"alt\": \"User avatar\", \"size\": \"small\"}, {\"type\": \"key_value\", \"key\": \"Name\", \"value\": \"[User Name]\"}, {\"type\": \"key_value\", \"key\": \"Member Since\", \"value\": \"January 2023\"}, {\"type\": \"divider\"}, {\"type\": \"badge\", \"text\": \"Active\", \"variant\": \"success\"}]}\n\nNested (invoice with sections):\n{\"title\": \"Invoice [Number]\", \"subtitle\": \"Due 15/12/2025\", \"components\": [{\"type\": \"section\", \"title\": \"Billing Details\", \"components\": [{\"type\": \"key_value\", \"key\": \"Customer\", \"value\": \"[Company Name]\"}, {\"type\": \"key_value\", \"key\": \"Status\", \"value\": \"Pending\", \"emphasize\": true}]}, {\"type\": \"divider\"}, {\"type\": \"section\", \"title\": \"Line Items\", \"components\": [{\"type\": \"list\", \"items\": [\"Premium 100Mbps Plan: €90.00\", \"Installation Fee: €35.00\"], \"style\": \"bullet\"}]}, {\"type\": \"divider\"}, {\"type\": \"key_value\", \"key\": \"TOTAL\", \"value\": \"€130.00\", \"emphasize\": true}]}")]
    public async Task<object> SetRichCard(
        [Description("JSON string carrying the complete card structure — see this tool's description for the root shape and the eight component types. It MUST be strictly valid JSON, deserializable on the first attempt: a malformed payload is silently dropped and the user sees nothing. If uncertain, simplify the card rather than risk an unclosed brace.")] string richCard)
    {
        try
        {
            // The card the model wrote, read into the shape every channel renders.
            RichCard? parsedRichCard = JsonSerializer.Deserialize<RichCard>(
                richCard, Records.DefaultJsonSerializerOptions);

            // A JSON null is no card.
            if (parsedRichCard == null)
            {
                toolLogger.LogWarning("SetRichCard called with invalid JSON structure");
                return "Error: Rich card JSON structure is invalid.";
            }

            // An empty card would replace the one already set in this turn.
            if (parsedRichCard.Components is not { Count: > 0 })
            {
                toolLogger.LogWarning("SetRichCard called with no components: '{Title}'", parsedRichCard.Title);
                return "Error: Rich card has no components. Nothing was changed: a card already set in this turn stays.";
            }

            // The card's own components are level 0 and each section opens one more, up to the three levels every channel renders.
            int depth = CalculateMaxDepth(parsedRichCard.Components, 0);
            if (depth > MaxCardDepth)
            {
                toolLogger.LogWarning("SetRichCard called with excessive nesting depth: {Depth} (max 3)", depth);

                // Refused with the depth found, so the model can write a flatter card.
                return $"Error: Rich card exceeds maximum nesting depth of 3 (found: {depth}). Please simplify the card structure.";
            }

            // Every component counts, those inside sections included, against the size a card may reach.
            int totalComponents = CountComponents(parsedRichCard.Components);
            if (totalComponents > MaxCardComponents)
            {
                toolLogger.LogWarning("SetRichCard called with too many components: {TotalComponents} (max 50)", totalComponents);

                // Refused with the count found, so the model can write a more focused card.
                return $"Error: Rich card has too many components: {totalComponents} (max 50). Please create a more focused card.";
            }

            // Kept in the turn's ephemeral context as the model wrote it, where the agent reads it once the turn ends.
            ToolContext ctx = getToolContext();
            await ctx.Provider.SetVariableAsync(ctx.Session, Constants.ContextKeys.RichCard, richCard);

            toolLogger.LogInformation(
                "LLM set rich card '{Title}' with {TotalComponents} components (depth: {Depth}) via SetRichCard tool",
                parsedRichCard.Title, totalComponents, depth);

            // The card confirmed, with the fact that the text it renders under is still to be written while it is.
            return $"Rich card set successfully. The user will see a structured visual card titled '{parsedRichCard.Title}'. You can now provide additional context or explanation in text if needed." + NothingReachedUserFact();
        }
        catch (JsonException ex)
        {
            // A card that is not valid JSON is refused.
            toolLogger.LogError(ex, "Failed to parse rich card JSON in SetRichCard");
            return "Error: Rich card JSON format is invalid. Please check the structure and try again.";
        }
    }

    /// <summary>The deepest level a card's components reach, starting from <paramref name="currentDepth"/> for <paramref name="components"/>.</summary>
    private static int CalculateMaxDepth(List<CardComponent> components, int currentDepth)
    {
        // Components without sections reach only their own level, which stays the depth until a section goes deeper.
        int maxDepth = currentDepth;

        // Only a section holds components of its own, one level further down.
        foreach (CardComponent component in components)
        {
            // The deepest branch decides the card's depth.
            if (component is SectionComponent section)
            {
                int sectionDepth = CalculateMaxDepth(section.Components, currentDepth + 1);
                maxDepth = Math.Max(maxDepth, sectionDepth);
            }
        }

        // The depth SetRichCard holds against MaxCardDepth.
        return maxDepth;
    }

    /// <summary>Counts <paramref name="components"/> together with every component their sections hold.</summary>
    private static int CountComponents(List<CardComponent> components)
    {
        // The components at this level, each section counted as one.
        int count = components.Count;

        // A section's own components add to the total, at every level.
        foreach (CardComponent component in components)
        {
            if (component is SectionComponent section)
                count += CountComponents(section.Components);
        }

        // The count SetRichCard holds against MaxCardComponents.
        return count;
    }

    // =========================================================================
    // CAPABILITIES SYSTEM TOOL
    // =========================================================================

    /// <summary>Prepares the agent's presentation, one button for each of its own tools.</summary>
    /// <returns>The buttons as JSON, their words still to be written; otherwise the reason there are none.</returns>
    [Description("The user asks what you can do for them or how you can help and names nothing to be done yet. Returns the buttons of your presentation as a JSON array, one for each of your own tools. The only thing asked of you is to write the 'label' and the 'value' of each button where the text in square brackets stands, inferring both from the description of the tool that its 'id' names. Rename nothing, reorder nothing, add nothing and remove nothing: the rest of the array is not yours to change. Add no 'fields' either, since what a step needs is asked for once the user has chosen it. Then give the whole array to SetQuickReplies. When your tools are too many to be buttons it returns no array: sum up their descriptions for the user in a few sentences that leave none out, grouped by purpose and with no button. Call none of your own tools in this turn.")]
    public async Task<object> PresentCapabilities()
    {
        ToolContext ctx = getToolContext();

        // A colleague may never be given the names of an agent's tools: what this agent does is on its card.
        if (ctx.Provider.GetFrameworkKeyValue(ctx.Session, Constants.ContextKeys.ServingConsultation) is not null)
        {
            toolLogger.LogWarning("PresentCapabilities called while answering a colleague");
            return "Error: Nothing to present. The question comes from a colleague and not from the user.";
        }

        // The base tools serve every agent alike, so they tell the user nothing about this one.
        HashSet<string> baseToolNames = [.. MorganaToolAdapter.GetToolMethods(typeof(MorganaTool)).Select(method => method.Name)];

        // What the model was offered in this very turn, the only list that also holds the tools of an MCP server.
        // A colleague is asked on the user's behalf and is no step that the user can choose.
        List<Records.PresentationButton> presentationButtons =
        [
            .. (FunctionInvokingChatClient.CurrentContext?.Options?.Tools ?? [])
                .Where(tool => !baseToolNames.Contains(tool.Name)
                                && !tool.Name.StartsWith(Constants.AgentToAgent.PeerFunctionNamePrefix, StringComparison.OrdinalIgnoreCase))
                .Select(tool => new Records.PresentationButton(tool.Name, Records.PresentationButton.LabelPlaceholder, Records.PresentationButton.ValuePlaceholder))
        ];

        toolLogger.LogInformation("LLM presents {Count} tools of its own via PresentCapabilities tool", presentationButtons.Count);

        // An agent whose MCP server is down holds none, as does one that lives on its prose alone.
        if (presentationButtons.Count == 0)
            return "You hold no tool of your own.";

        // An agent of many tools is told in words, which can group them where a wall of buttons cannot.
        bool isToldInWords = presentationButtons.Count > MaxPresentationButtons;

        // Kept for SetQuickReplies, which takes the words of these buttons and nothing else. With none kept it lets no button through.
        string presentationJson = JsonSerializer.Serialize(isToldInWords ? [] : presentationButtons, Records.DefaultJsonSerializerOptions);
        await ctx.Provider.SetVariableAsync(ctx.Session, Constants.ContextKeys.Presentation, presentationJson);

        // The number tells the model how much its few sentences have to cover.
        if (isToldInWords)
            return $"Your own tools are {presentationButtons.Count}, too many to be buttons: this presentation is told in words alone.";

        // The same buttons that were kept, so what the model reads and what its words are put back into never differ.
        return $"The buttons of your presentation, their words still to be written:\n{presentationJson}";
    }

    // =========================================================================
    // TOOL CONTEXT
    // =========================================================================

    /// <summary>
    /// The agent's context provider, the session of the turn in flight and the conversation, as a tool reads them on each call.
    /// They travel outside the tool's parameters, so the model sees only what it is asked to fill in.
    /// </summary>
    public readonly struct ToolContext
    {
        /// <summary>The agent's context provider, which reads and writes the session's variables.</summary>
        public MorganaAIContextProvider Provider { get; }

        /// <summary>The session of the turn in flight (see <see cref="MorganaAgent.CurrentSession"/>).</summary>
        public AgentSession Session { get; }

        /// <summary>
        /// The conversation the agent serves, which the model can never write.
        /// A domain tool scoping persisted state to this conversation uses it rather than a context variable the model could have set.
        /// </summary>
        public string ConversationId { get; }

        /// <summary>Pairs the agent's context provider with the session and the conversation of the turn in flight.</summary>
        /// <param name="provider">The agent's context provider.</param>
        /// <param name="session">The session of the turn in flight.</param>
        /// <param name="conversationId">The conversation the agent serves.</param>
        public ToolContext(MorganaAIContextProvider provider, AgentSession session, string conversationId)
        {
            Provider = provider;
            Session = session;
            ConversationId = conversationId;
        }
    }
}