using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Morgana.AI.Providers;
using Morgana.AI.Services;
using Morgana.AI.Abstractions;
using Morgana.Contracts;
using PromptHarness.Infrastructure;
using Xunit;

namespace PromptHarness.Tests;

/// <summary>
/// The group asserting what a base tool tells the model about the text of its turn and about a card, a form, a variable or a hand-back it refuses.
/// An agent presents itself with one button for each of its own tools, of which the model writes the words alone. Past eight tools it does so in words.
/// The rich card's limit is measured as the prose states it: three sections nested below the card's own components pass and a fourth is refused.
/// A form passes only when its answers complete the sentence that the button sends.
/// Deterministic and free: a scripted chat client stands behind the real tool loop and every literal a model sees is spelled out, so a changed contract shows.
/// </summary>
public sealed class TurnEndingTests
{
    /// <summary>The fact a presentation tool appends while the turn has written no text.</summary>
    private const string NothingReachedFact = " Nothing has reached the user in this turn yet.";

    [Theory]
    [InlineData("SetQuickReplies")]
    [InlineData("SetRichCard")]
    [InlineData("SetTurnEnding")]
    public async Task Presentation_tool_called_before_any_text_states_that_nothing_reached_the_user(string toolName)
    {
        // The model calls the tool first and writes its words in the response after it.
        ScriptedChatClient model = new ScriptedChatClient(Call(toolName), Text("Here you are."));
        ToolRig rig = await ToolRig.CreateAsync(model);

        // One turn of the real loop, which runs the tool and hands its result back to the model.
        await rig.Agent.RunAsync([new ChatMessage(ChatRole.User, "Show my invoices")], rig.Session, cancellationToken: TestContext.Current.CancellationToken);

        // The result is the last thing the model reads before writing, so the fact closes it.
        Assert.EndsWith(NothingReachedFact, ResultOf(model, "call-1"), StringComparison.Ordinal);
    }

    [Theory]
    // The text and the call arrive in one message of the model. Buttons set this way end the turn, which has a case of its own below.
    [InlineData("SetRichCard", true)]
    [InlineData("SetTurnEnding", true)]
    // The text comes with an earlier call and the tool under test is called in the round after it.
    [InlineData("SetQuickReplies", false)]
    [InlineData("SetRichCard", false)]
    [InlineData("SetTurnEnding", false)]
    public async Task Presentation_tool_called_after_text_states_nothing(string toolName, bool sameMessage)
    {
        // Shape one carries text and call together; shape two writes text beside a lookup and calls the tool next.
        ScriptedChatClient model = sameMessage
            ? new ScriptedChatClient(TextAndCall("Let me set that up.", ToolCall(toolName)), Text("Here you are."))
            : new ScriptedChatClient(
                TextAndCall("Let me look.", new FunctionCallContent("call-0", "GetContextVariable", new Dictionary<string, object?> { ["variableName"] = "customerCode" })),
                Call(toolName),
                Text("Here you are."));
        ToolRig rig = await ToolRig.CreateAsync(model);

        // One turn of the real loop, whose text precedes the tool under test.
        await rig.Agent.RunAsync([new ChatMessage(ChatRole.User, "Show my invoices")], rig.Session, cancellationToken: TestContext.Current.CancellationToken);

        // The turn has already written its words, so the tool has no debt to announce.
        Assert.DoesNotContain("Nothing has reached the user", ResultOf(model, "call-1"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Words_of_an_earlier_turn_do_not_count_as_written_in_this_one()
    {
        // The model calls the tool first and writes its words after it.
        ScriptedChatClient model = new ScriptedChatClient(Call("SetQuickReplies"), Text("Here you are."));
        ToolRig rig = await ToolRig.CreateAsync(model);

        // The history holds an answer the user read in an earlier turn; the new phrase starts this one.
        await rig.Agent.RunAsync(
            [
                new ChatMessage(ChatRole.User, "Hello"),
                new ChatMessage(ChatRole.Assistant, "Hello, how can I help?"),
                new ChatMessage(ChatRole.User, "Show my invoices")
            ],
            rig.Session,
            cancellationToken: TestContext.Current.CancellationToken);

        // Only text after the new phrase counts, so the turn is still owed its words.
        Assert.EndsWith(NothingReachedFact, ResultOf(model, "call-1"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Presentation_tool_called_outside_a_tool_loop_claims_nothing()
    {
        // No model is involved: the tool is called directly, so no loop knows what the turn has written.
        ToolRig rig = await ToolRig.CreateAsync(new ScriptedChatClient());

        // A call made straight to the tool, as nothing in a deployment does.
        object? result = await rig.Tool.SetQuickReplies([new Morgana.Contracts.QuickReply("yes", "Yes", "Yes, please", false)]);

        // Without a loop there is nothing to state a fact about.
        Assert.DoesNotContain("Nothing has reached the user", result?.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    // The words and the form came together: the user's answer is all that is missing.
    [InlineData("First I must know who you are.", true, false, 1)]
    // The words are still owed, so the model is called to write them.
    [InlineData("", true, false, 2)]
    // A plain yes or no is the user's to press as much as a form is theirs to fill in.
    [InlineData("Shall I go on?", false, false, 1)]
    // Plain buttons owe their words too.
    [InlineData("", false, false, 2)]
    // The words may only announce what the other call looks for.
    [InlineData("Let me look.", true, true, 2)]
    public async Task Turn_ends_on_its_buttons_once_their_words_are_written(string text, bool hasForm, bool hasLookup, int expectedRequests)
    {
        // The model calls SetQuickReplies with its words, if any. The words of a second request exist in every case but only some ask for them.
        QuickReply button = new QuickReply("invoices", "Invoices", hasForm ? "Show the invoices of {code}" : "Show the invoices",
            Fields: hasForm ? [new QuickReplyField("code", "Your customer code?", QuickReplyFieldInput.Text)] : null);
        List<AIContent> contents = [new FunctionCallContent("call-1", "SetQuickReplies", new Dictionary<string, object?> { ["quickReplies"] = new List<QuickReply> { button } })];
        if (hasLookup)
            contents.Insert(0, new FunctionCallContent("call-0", "GetContextVariable", new Dictionary<string, object?> { ["variableName"] = "customerCode" }));
        if (text.Length > 0)
            contents.Insert(0, new TextContent(text));
        ScriptedChatClient model = new ScriptedChatClient(new ChatResponse(new ChatMessage(ChatRole.Assistant, contents)), Text("Here you are."), Text("Welcome back."));
        ToolRig rig = await ToolRig.CreateAsync(model);

        // The turn is read as a stream, which is how a deployed agent reads it.
        await foreach (AgentResponseUpdate _ in rig.Agent.RunStreamingAsync([new ChatMessage(ChatRole.User, "Show my invoices")], rig.Session, cancellationToken: TestContext.Current.CancellationToken)) { }
        Assert.Equal(expectedRequests, model.Requests.Count);

        // The next turn finds every call with its result before the user's answer: a provider refuses a history where one is missing.
        await rig.Agent.RunAsync([new ChatMessage(ChatRole.User, "Show the invoices of mine")], rig.Session, cancellationToken: TestContext.Current.CancellationToken);
        List<ChatMessage> nextTurnMessages = [.. model.Requests[^1].Messages];
        Assert.Equal(ChatRole.User, nextTurnMessages[^1].Role);
        Assert.Equal(
            nextTurnMessages.SelectMany(message => message.Contents.OfType<FunctionCallContent>()).Select(call => call.CallId),
            nextTurnMessages.SelectMany(message => message.Contents.OfType<FunctionResultContent>()).Select(result => result.CallId));

        // A turn that ended on its buttons left the result right before the answer, with no request for words that were already there.
        if (expectedRequests == 1)
        {
            Assert.Equal(ChatRole.Tool, nextTurnMessages[^2].Role);
            Assert.Equal("Quick reply buttons set successfully. The user will see 1 interactive options below your message.",
                nextTurnMessages[^2].Contents.OfType<FunctionResultContent>().Single().Result?.ToString());
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(null)]
    public async Task Button_without_a_label_is_refused(string? label)
    {
        // The label comes from the model's own JSON, where it can be missing altogether.
        ToolRig rig = await ToolRig.CreateAsync(new ScriptedChatClient());
        QuickReply blankButton = new JsonObject { ["id"] = "order", ["label"] = label, ["value"] = "I want to order" }.Deserialize<QuickReply>()!;

        // The good button beside it is not drawn either, so the model writes them again together.
        object? result = await rig.Tool.SetQuickReplies([new QuickReply("stock", "Stock", "What do you have?"), blankButton]);
        Assert.Equal("Error: No quick replies were set. Button 'order': its 'label' is empty.", result?.ToString());
    }

    [Theory]
    [InlineData("I want {quantity} of these", "text", null, "Error: No quick replies were set.")]
    [InlineData("I want {plant}", "choice", null, "Error: No quick replies were set.")]
    [InlineData("I want {plant}", "choice", "Rose", "Quick reply buttons set successfully")]
    [InlineData("I want {plant}", "text", null, "Quick reply buttons set successfully")]
    [InlineData("I want {plant}", "list", null, "Quick reply buttons set successfully")]
    [InlineData("I want these", "text", null, "Quick reply buttons set successfully")]
    public async Task Form_is_refused_when_its_answers_could_not_complete_the_sentence(string sentence, string input, string? option, string expectedOpening)
    {
        // The button is built from JSON because the kind of a field is a word of the wire, which the model writes.
        ToolRig rig = await ToolRig.CreateAsync(new ScriptedChatClient());
        JsonArray? options = option is null ? null : [option];
        QuickReply button = new JsonObject
        {
            ["id"] = "order",
            ["label"] = "Order",
            ["value"] = sentence,
            ["fields"] = new JsonArray(new JsonObject { ["id"] = "plant", ["label"] = "Which plant?", ["input"] = input, ["options"] = options })
        }.Deserialize<QuickReply>()!;

        // A button that would send a sentence with a hole in it never reaches a channel.
        object? result = await rig.Tool.SetQuickReplies([button]);
        Assert.StartsWith(expectedOpening, result?.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Form_filled_in_becomes_an_ordinary_button_with_the_answers_in_its_sentence()
    {
        // The answers come in another order than the sentence reads them; the day is spelled as both channels hand it over.
        QuickReply button = new QuickReply("order", "Order", "I want {quantity} of {plant} by {day}", Fields:
        [
            new QuickReplyField("plant", "Which plant?", QuickReplyFieldInput.Text),
            new QuickReplyField("quantity", "How many?", QuickReplyFieldInput.Number),
            new QuickReplyField("day", "By when?", QuickReplyFieldInput.Date)
        ]);
        QuickReply filledButton = button.WithFieldValues(new Dictionary<string, string> { ["plant"] = "Aloe", ["quantity"] = "2", ["day"] = "2027-01-15" });

        // What Morgana receives is a customer's sentence: no field and no placeholder travels with it.
        Assert.Equal("I want 2 of Aloe by 2027-01-15", filledButton.Value);
        Assert.Null(filledButton.Fields);
    }

    [Theory]
    [InlineData("moving house", "I want 2 roses, 1 aloe\nWould you tell us why? moving house")]
    [InlineData("", "I want 2 roses, 1 aloe")]
    [InlineData(null, "I want 2 roses, 1 aloe")]
    public void Form_writes_the_items_of_a_list_in_the_sentence_and_an_optional_answer_after_it(string? reason, string expectedSentence)
    {
        // The sentence has a place for the plants alone, so the reason is not owed.
        QuickReplyField plants = new QuickReplyField("plants", "Which plants and how many?", QuickReplyFieldInput.List);
        QuickReplyField why = new QuickReplyField("why", "Would you tell us why?", QuickReplyFieldInput.Text);
        QuickReply button = new QuickReply("order", "Order", "I want {plants}", Fields: [plants, why]);
        Assert.True(button.Requires(plants));
        Assert.False(button.Requires(why));

        // The rows arrive one per line, a blank one among them as a channel may leave it.
        Dictionary<string, string> fieldValues = new Dictionary<string, string> { ["plants"] = "2 roses\n \n1 aloe" };
        if (reason is not null)
            fieldValues["why"] = reason;

        // An optional question left empty leaves no trace that the agent could read as a value.
        Assert.Equal(expectedSentence, button.WithFieldValues(fieldValues).Value);
    }

    [Theory]
    [InlineData(3, true)]
    [InlineData(4, false)]
    public async Task Rich_card_nests_sections_three_deep_as_its_prose_promises(int nestedSections, bool admitted)
    {
        // The tool description promises "components > section > section > section" and refuses a fourth level.
        ToolRig rig = await ToolRig.CreateAsync(new ScriptedChatClient());

        // The innermost section holds one datum; each further section wraps the one before it.
        string components = """[{"type":"key_value","key":"Total","value":"€130.00"}]""";
        for (int sectionLevel = nestedSections; sectionLevel >= 1; sectionLevel--)
            components = $$"""[{"type":"section","title":"Level {{sectionLevel}}","components":{{components}}}]""";

        // The card as a model would hand it to the tool.
        object? result = await rig.Tool.SetRichCard($$"""{"title":"Invoice","components":{{components}}}""");

        // Admitted, the model reads the confirmation; refused, the depth it went past.
        if (admitted)
            Assert.StartsWith("Rich card set successfully.", result?.ToString(), StringComparison.Ordinal);
        else
            Assert.StartsWith("Error: Rich card exceeds maximum nesting depth of 3 (found: 4).", result?.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"title":"placeholder","components":[]}""")]
    [InlineData("""{"title":"x"}""")]
    public async Task Rich_card_with_nothing_to_show_never_replaces_the_one_already_set(string emptyCard)
    {
        // The turn has already drawn the card the user is meant to read.
        ToolRig rig = await ToolRig.CreateAsync(new ScriptedChatClient());
        const string answeringCard = """{"title":"Moon Orchid","components":[{"type":"key_value","key":"Water","value":"Once a week"}]}""";
        await rig.Tool.SetRichCard(answeringCard);

        // The idle second call a model may add beside it.
        object? result = await rig.Tool.SetRichCard(emptyCard);

        // The model reads that the earlier card stands and the turn still holds that card.
        Assert.Equal("Error: Rich card has no components. Nothing was changed: a card already set in this turn stays.", result?.ToString());
        Assert.Equal(answeringCard, rig.Provider.GetFrameworkKeyValue(rig.Session, "rich_card"));
    }

    [Theory]
    [InlineData("SetRichCard", "a rich card")]
    [InlineData("SetQuickReplies", "quick replies")]
    public async Task Turn_carrying_a_card_or_buttons_is_never_handed_back(string offeringToolName, string turnOffer)
    {
        // The model sets what the user is meant to answer, takes its work for finished and writes its words after both calls.
        ScriptedChatClient model = new ScriptedChatClient(
            new ChatResponse(new ChatMessage(ChatRole.Assistant,
            [
                new FunctionCallContent("call-0", offeringToolName, ToolCall(offeringToolName).Arguments),
                ToolCall("SetTurnEnding")
            ])),
            Text("Here is how to look after it."));
        ToolRig rig = await ToolRig.CreateAsync(model);

        // One turn of the real loop, which runs the two calls in the order the model wrote them.
        await rig.Agent.RunAsync([new ChatMessage(ChatRole.User, "How should I look after my moon orchid?")], rig.Session, cancellationToken: TestContext.Current.CancellationToken);

        // The model reads that it remains in service with its words still owed and no hand-back is on record.
        Assert.Equal(
            $"Error: No turn ending was set. This turn carries {turnOffer}, so your work is not concluded: you remain in service." + NothingReachedFact,
            ResultOf(model, "call-1"));
        Assert.Null(rig.Provider.GetFrameworkKeyValue(rig.Session, "turn_ending"));
    }

    [Fact]
    public async Task Empty_list_of_buttons_never_holds_back_a_farewell()
    {
        // A model that means "no buttons" may say it with an empty list before taking its leave.
        ToolRig rig = await ToolRig.CreateAsync(new ScriptedChatClient());
        await rig.Tool.SetQuickReplies([]);

        // The hand-back of a turn that offers the user nothing.
        object? result = await rig.Tool.SetTurnEnding();

        // No button is on screen, so the conversation returns to Morgana.
        Assert.StartsWith("Turn ending set:", result?.ToString(), StringComparison.Ordinal);
        Assert.Equal(true, rig.Provider.GetFrameworkKeyValue(rig.Session, "turn_ending"));
    }

    [Fact]
    public async Task Variable_that_no_tool_declares_is_never_written()
    {
        // An agent whose tools declare the customer code and nothing else.
        ToolRig rig = await ToolRig.CreateAsync(new ScriptedChatClient(), new Dictionary<string, bool> { ["customerCode"] = false });

        // A name the model made up and the one its tools ask for.
        object? inventedResult = await rig.Tool.SetContextVariable("ignored", "ignored");
        object? declaredResult = await rig.Tool.SetContextVariable("customerCode", "P994E");

        // The invented name leaves no trace in the context, so no later turn declares it to the model.
        Assert.Equal("Error: 'ignored' is not a context-scoped input of any of your tools. Nothing was written.", inventedResult?.ToString());
        Assert.Null(rig.Provider.GetVariable(rig.Session, "ignored"));

        // The declared name is written.
        Assert.Equal("Information customerCode inserted in context with value: P994E", declaredResult?.ToString());
        Assert.Equal("P994E", rig.Provider.GetVariable(rig.Session, "customerCode"));
    }

    [Fact]
    public async Task Presentation_prepares_one_button_for_each_tool_of_the_agent()
    {
        // The gardener's shape: tools of its own beside a colleague that it may consult.
        ScriptedChatClient model = new ScriptedChatClient(Call("PresentCapabilities"), Text("Here is what I can do."));
        ToolRig rig = await ToolRig.CreateAsync(model, domainToolNames: ["GetPlantPage", "consult_inventory", "GetSeasonalTasks"]);

        // One turn of the real loop, which knows what the model was offered.
        await rig.Agent.RunAsync([new ChatMessage(ChatRole.User, "What can you do for me?")], rig.Session, cancellationToken: TestContext.Current.CancellationToken);

        // Neither the tools that every agent holds nor the colleague would mean anything to the user. The words are the only thing left to write.
        Assert.Equal(
            "The buttons of your presentation, their words still to be written:\n"
            + """[{"id":"GetPlantPage","label":"[the step in a few words]","value":"[what the user would say to ask for this step]"},"""
            + """{"id":"GetSeasonalTasks","label":"[the step in a few words]","value":"[what the user would say to ask for this step]"}]""",
            ResultOf(model, "call-1"));
    }

    [Fact]
    public async Task Presentation_takes_the_words_of_the_model_and_nothing_else()
    {
        // The model hands the buttons back in another order, two of them renamed and one with a form that nobody asked for.
        ScriptedChatClient model = new ScriptedChatClient(
            Call("PresentCapabilities"),
            Buttons("""
                [{"id":"GetSeasonalTasks","label":"This month","value":"What does this month ask of my plants?"},
                 {"id":"list-plants","label":"All the plants","value":"Which plants do you know?"},
                 {"id":"plant-page","label":"Care of a plant","value":"Tell me about {plant}","fields":[{"id":"plant","label":"Which plant?","input":"text"}]}]
                """),
            Text("Here is what I can do."));
        ToolRig rig = await ToolRig.CreateAsync(model, domainToolNames: ["ListPlants", "GetPlantPage", "GetSeasonalTasks"]);

        // One turn of the real loop, from the prepared buttons to the ones that the user will see.
        await rig.Agent.RunAsync([new ChatMessage(ChatRole.User, "What can you do for me?")], rig.Session, cancellationToken: TestContext.Current.CancellationToken);

        // The buttons are back in the order of the tools and under their names. The label speaks for the user where the sentence left a value out.
        Assert.Equal(
            [
                new QuickReply("ListPlants", "All the plants", "Which plants do you know?"),
                new QuickReply("GetPlantPage", "Care of a plant", "Care of a plant"),
                new QuickReply("GetSeasonalTasks", "This month", "What does this month ask of my plants?")
            ],
            ButtonsSet(rig));
    }

    [Fact]
    public async Task Presentation_leaves_out_a_button_that_nobody_wrote_words_for()
    {
        // One label is handed back as it was prepared.
        ScriptedChatClient model = new ScriptedChatClient(
            Call("PresentCapabilities"),
            Buttons("""
                [{"id":"GetPlantPage","label":"[the step in a few words]","value":"[what the user would say to ask for this step]"},
                 {"id":"GetSeasonalTasks","label":"This month","value":"What does this month ask of my plants?"}]
                """),
            Text("Here is what I can do."));
        ToolRig rig = await ToolRig.CreateAsync(model, domainToolNames: ["GetPlantPage", "GetSeasonalTasks"]);

        // One turn of the real loop, in which only one button gets its words.
        await rig.Agent.RunAsync([new ChatMessage(ChatRole.User, "What can you do for me?")], rig.Session, cancellationToken: TestContext.Current.CancellationToken);

        // The user never reads a placeholder and the button that has its words is still worth showing.
        Assert.Equal([new QuickReply("GetSeasonalTasks", "This month", "What does this month ask of my plants?")], ButtonsSet(rig));
    }

    [Theory]
    // The most tools that are shown as buttons and the first number past them.
    [InlineData(8, false)]
    [InlineData(9, true)]
    public async Task Presentation_of_too_many_tools_is_told_in_words_alone(int toolCount, bool isToldInWords)
    {
        // Whatever it was told, the model picks one of its tools and offers a button for it.
        ScriptedChatClient model = new ScriptedChatClient(
            Call("PresentCapabilities"),
            Buttons("""[{"id":"Tool1","label":"First step","value":"Do the first step"}]"""),
            Text("Here is what I can do."));
        ToolRig rig = await ToolRig.CreateAsync(model, domainToolNames: [.. Enumerable.Range(1, toolCount).Select(number => $"Tool{number}")]);

        // One turn of the real loop, in which the model tries to show a button in either case.
        await rig.Agent.RunAsync([new ChatMessage(ChatRole.User, "What can you do for me?")], rig.Session, cancellationToken: TestContext.Current.CancellationToken);

        // Past the limit the model is told how many tools its words have to cover. Up to it the buttons are handed over.
        if (isToldInWords)
            Assert.Equal("Your own tools are 9, too many to be buttons: this presentation is told in words alone.", ResultOf(model, "call-1"));
        else
            Assert.StartsWith("The buttons of your presentation", ResultOf(model, "call-1"), StringComparison.Ordinal);

        // A button that got through would show one step out of nine as if it were all that the agent can do.
        Assert.Equal(isToldInWords, ResultOf(model, "call-2") == "Error: No quick replies were set. This presentation is told in words alone.");
        Assert.Equal(isToldInWords ? 0 : 1, ButtonsSet(rig).Count);
    }

    [Fact]
    public async Task Presentation_of_an_agent_with_no_tool_of_its_own_says_so()
    {
        // An agent whose MCP server gave nothing holds the base tools alone.
        ScriptedChatClient model = new ScriptedChatClient(Call("PresentCapabilities"), Text("I can answer your questions."));
        ToolRig rig = await ToolRig.CreateAsync(model);

        // One turn of the real loop, whose list holds the base tools and no other.
        await rig.Agent.RunAsync([new ChatMessage(ChatRole.User, "What can you do for me?")], rig.Session, cancellationToken: TestContext.Current.CancellationToken);

        // Told that it holds none, the model has no list to complete on its own.
        Assert.Equal("You hold no tool of your own.", ResultOf(model, "call-1"));
    }

    [Fact]
    public async Task Presentation_is_never_given_to_a_colleague()
    {
        // The session carries the mark of a turn served for a colleague.
        ScriptedChatClient model = new ScriptedChatClient(Call("PresentCapabilities"), Text("That is on my card."));
        ToolRig rig = await ToolRig.CreateAsync(model, domainToolNames: ["GetPlantPage"]);
        await rig.Provider.SetVariableAsync(rig.Session, "peer_consultation", true);

        // The colleague's question reaches the model as any other phrase.
        await rig.Agent.RunAsync([new ChatMessage(ChatRole.User, "What can you do?")], rig.Session, cancellationToken: TestContext.Current.CancellationToken);

        // The refusal names no tool, so none can travel out in the answer.
        Assert.Equal("Error: Nothing to present. The question comes from a colleague and not from the user.", ResultOf(model, "call-1"));
    }

    /// <summary>A model answer made of text alone.</summary>
    private static ChatResponse Text(string text) => new ChatResponse(new ChatMessage(ChatRole.Assistant, text));

    /// <summary>A model answer made of one call to the tool, with arguments that the tool accepts.</summary>
    private static ChatResponse Call(string toolName) => new ChatResponse(new ChatMessage(ChatRole.Assistant, [ToolCall(toolName)]));

    /// <summary>A model answer that hands the given buttons to <c>SetQuickReplies</c>, identified as <c>call-2</c>.</summary>
    private static ChatResponse Buttons(string quickRepliesJson) => new ChatResponse(new ChatMessage(ChatRole.Assistant,
        [new FunctionCallContent("call-2", "SetQuickReplies", new Dictionary<string, object?> { ["quickReplies"] = JsonSerializer.Deserialize<JsonElement>(quickRepliesJson) })]));

    /// <summary>The buttons that the turn left for the user, none when none were set.</summary>
    private static List<QuickReply> ButtonsSet(ToolRig rig)
        => rig.Provider.GetFrameworkKeyValue(rig.Session, "quick_replies") is string quickRepliesJson
            ? JsonSerializer.Deserialize<List<QuickReply>>(quickRepliesJson)! : [];

    /// <summary>A model answer that writes some text and calls a tool in the same message.</summary>
    private static ChatResponse TextAndCall(string text, FunctionCallContent call)
        => new ChatResponse(new ChatMessage(ChatRole.Assistant, [new TextContent(text), call]));

    /// <summary>The call of a presentation tool, identified as <c>call-1</c> with valid arguments.</summary>
    private static FunctionCallContent ToolCall(string toolName)
    {
        // Each tool takes its own parameter: one button, a minimal card as JSON text or nothing at all.
        Dictionary<string, object?>? arguments = toolName switch
        {
            "SetQuickReplies" => new Dictionary<string, object?>
            {
                ["quickReplies"] = JsonSerializer.SerializeToElement(new[] { new { id = "yes", label = "Yes", value = "Yes, please", termination = false } })
            },
            "SetRichCard" => new Dictionary<string, object?>
            {
                ["richCard"] = """{"title":"Account","subtitle":null,"components":[{"type":"divider"}]}"""
            },
            _ => null
        };

        // The id every assertion reads the result back by.
        return new FunctionCallContent("call-1", toolName, arguments);
    }

    /// <summary>The text of the tool result that the model read in the request after the call.</summary>
    private static string ResultOf(ScriptedChatClient model, string callId)
        => model.Requests
            .SelectMany(request => request.Messages)
            .SelectMany(message => message.Contents.OfType<FunctionResultContent>())
            .First(functionResult => functionResult.CallId == callId)
            .Result?.ToString() ?? string.Empty;

    /// <summary>A plain tool and an agent whose model sits behind the real tool loop, sharing one session.</summary>
    private sealed class ToolRig
    {
        /// <summary>The tool that the loop exposes to the model.</summary>
        public required MorganaTool Tool { get; init; }

        /// <summary>The agent whose model is the scripted client behind the loop.</summary>
        public required ChatClientAgent Agent { get; init; }

        /// <summary>The provider holding what the tool wrote, read back to see what a refused call left behind.</summary>
        public required MorganaAIContextProvider Provider { get; init; }

        /// <summary>The session that the tool reads and writes its context in.</summary>
        public required AgentSession Session { get; init; }

        /// <summary>Wires the tool, the loop and the session around the scripted model, for an agent whose tools declare <paramref name="declaredVariables"/> and which holds <paramref name="domainToolNames"/> beside the base tools.</summary>
        public static async Task<ToolRig> CreateAsync(ScriptedChatClient model, Dictionary<string, bool>? declaredVariables = null, string[]? domainToolNames = null)
        {
            // The loop is the real one: the tools are only told what the turn wrote because it runs them.
            IChatClient loop = new ChatClientBuilder(model).UseFunctionInvocation().Build();

            // The provider keeps the tool's variables and declares the held ones as a deployed agent's does, through the real composer.
            MorganaAIContextProvider provider = new MorganaAIContextProvider(
                NullLogger.Instance,
                new ConfigurationPromptComposerService(new ConfigurationPromptResolverService(new ScriptedDomain())),
                declaredVariables);

            // The session belongs to an agent that carries no tools: it only holds the tool's context variables.
            AgentSession session = await new ChatClientAgent(new ScriptedChatClient()).CreateSessionAsync();
            MorganaTool tool = new MorganaTool(
                NullLogger.Instance,
                () => new MorganaTool.ToolContext(provider, session, "conversation-1"));

            // The base tools offered to the model are the tool's own methods.
            ChatClientAgent agent = new ChatClientAgent(loop, new ChatClientAgentOptions
            {
                AIContextProviders = [provider],
                ChatOptions = new ChatOptions
                {
                    Tools =
                    [
                        AIFunctionFactory.Create(tool.GetContextVariable, "GetContextVariable"),
                        AIFunctionFactory.Create(tool.SetQuickReplies, "SetQuickReplies"),
                        AIFunctionFactory.Create(tool.SetRichCard, "SetRichCard"),
                        AIFunctionFactory.Create(tool.SetTurnEnding, "SetTurnEnding"),
                        AIFunctionFactory.Create(tool.PresentCapabilities, "PresentCapabilities"),

                        // The agent's own tools are only offered: no case has the model call one.
                        .. (domainToolNames ?? []).Select(toolName => AIFunctionFactory.Create(() => string.Empty, toolName))
                    ]
                }
            });

            // What a test drives and reads back: the tool called directly, the agent run through the loop, what they wrote and their shared session.
            return new ToolRig { Tool = tool, Agent = agent, Provider = provider, Session = session };
        }
    }
}