using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Morgana.AI.Providers;
using Morgana.AI.Services;
using Morgana.AI.Tools;
using Morgana.Contracts;
using PromptHarness.Infrastructure;
using Xunit;

namespace PromptHarness.Tests;

/// <summary>
/// The group asserting what a base tool tells the model about the text of its turn and about a card, a button, a variable or a hand-back it refuses.
/// A landing declaration reaches the model on the landing turn alone.
/// The rich card's limit is measured as the prose states it: three sections nested below the card's own components pass and a fourth is refused.
/// Deterministic and free: a scripted chat client stands behind the real tool loop and every literal a model sees is spelled out, so a changed contract shows.
/// </summary>
public sealed class TurnEndingTests
{
    /// <summary>The fact a presentation tool appends while the turn has written no text.</summary>
    private const string NothingReachedFact = " Nothing has reached the user in this turn yet.";

    /// <summary>The marker that opens the landing declaration.</summary>
    private const string LandingMarker = "[THE USER HAS JUST CHOSEN YOU]";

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
    // A yes or no is the user's to press, so the turn waits for them.
    [InlineData("Shall I go on?", false, 1)]
    // The words are still owed, so the model is called to write them.
    [InlineData("", false, 2)]
    // The words may only announce what the other call looks for.
    [InlineData("Let me look.", true, 2)]
    public async Task Turn_ends_on_its_buttons_once_their_words_are_written(string text, bool hasLookup, int expectedRequests)
    {
        // The model calls SetQuickReplies with its words, if any. The words of a second request exist in every case but only some ask for them.
        QuickReply button = new QuickReply("invoices", "Invoices", "Show the invoices");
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
        await rig.Agent.RunAsync([new ChatMessage(ChatRole.User, "Show the invoices")], rig.Session, cancellationToken: TestContext.Current.CancellationToken);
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
        Assert.Null(rig.Provider.GetFrameworkKeyValue(rig.Session, "quick_replies"));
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
    public async Task Landing_declaration_reaches_the_model_on_the_landing_turn_alone()
    {
        // The real composer over the embedded morgana.json: the landing declaration is authored there.
        ConfigurationPromptComposerService composer = new ConfigurationPromptComposerService(
            new ConfigurationPromptResolverService(new ScriptedDomain()));
        MorganaAIContextProvider provider = new MorganaAIContextProvider(NullLogger.Instance, composer);
        ScriptedChatClient model = new ScriptedChatClient(Text("Welcome."), Text("Here you are."));
        ChatClientAgent agent = new ChatClientAgent(model, new ChatClientAgentOptions
        {
            AIContextProviders = [provider],
            ChatOptions = new ChatOptions { Instructions = "You keep the accounts book." }
        });
        AgentSession session = await agent.CreateSessionAsync(TestContext.Current.CancellationToken);

        // The landing turn: the session holds the key that the agent sets when the user pressed Morgana's button.
        await provider.SetVariableAsync(session, "landing", true);
        await agent.RunAsync("What can you do with my invoices?", session, cancellationToken: TestContext.Current.CancellationToken);

        // The agent drops the key at the end of the turn, which the next turn then runs without.
        provider.DropVariable(session, "landing");
        await agent.RunAsync("Show my invoices", session, cancellationToken: TestContext.Current.CancellationToken);

        // The per-run instructions land in ChatOptions.Instructions of the request, not in a system message.
        Assert.Contains(LandingMarker, model.Requests[0].Options!.Instructions, StringComparison.Ordinal);
        Assert.DoesNotContain(LandingMarker, model.Requests[1].Options!.Instructions, StringComparison.Ordinal);
    }

    /// <summary>A model answer made of text alone.</summary>
    private static ChatResponse Text(string text) => new ChatResponse(new ChatMessage(ChatRole.Assistant, text));

    /// <summary>A model answer made of one call to the tool, with arguments that the tool accepts.</summary>
    private static ChatResponse Call(string toolName) => new ChatResponse(new ChatMessage(ChatRole.Assistant, [ToolCall(toolName)]));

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
            .Single(functionResult => functionResult.CallId == callId)
            .Result?.ToString() ?? string.Empty;

    /// <summary>A plain tool and an agent whose model sits behind the real tool loop, sharing one session.</summary>
    private sealed class ToolRig
    {
        /// <summary>The tool that the loop exposes to the model.</summary>
        public required MorganaTool Tool { get; init; }

        /// <summary>The agent whose model is the scripted client behind the loop.</summary>
        public required ChatClientAgent Agent { get; init; }

        /// <summary>The provider that holds what the tool sets during the turn.</summary>
        public required MorganaAIContextProvider Provider { get; init; }

        /// <summary>The session that the tool reads and writes its context in.</summary>
        public required AgentSession Session { get; init; }

        /// <summary>Wires the tool, the loop and the session around the scripted model, for an agent whose tools declare <paramref name="declaredVariables"/>.</summary>
        public static async Task<ToolRig> CreateAsync(ScriptedChatClient model, Dictionary<string, bool>? declaredVariables = null)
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
                        AIFunctionFactory.Create(tool.SetTurnEnding, "SetTurnEnding")
                    ]
                }
            });

            // The pieces a test drives: the tool called directly, the agent run through the loop, their shared session and the provider that reads it.
            return new ToolRig { Tool = tool, Agent = agent, Provider = provider, Session = session };
        }
    }
}