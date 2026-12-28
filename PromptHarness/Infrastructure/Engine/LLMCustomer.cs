using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Morgana.AI;
using Morgana.AI.Interfaces;
using Morgana.Contracts;

namespace PromptHarness.Infrastructure.Engine;

/// <summary>A form as the customer filled it in.</summary>
/// <param name="ButtonId">The button whose form was chosen.</param>
/// <param name="Answers">One answer for each question of the form.</param>
public sealed record FilledForm(string ButtonId, List<FormAnswer> Answers);

/// <summary>The customer's answer to one question of a form.</summary>
/// <param name="FieldId">The question answered.</param>
/// <param name="Value">What the customer wrote.</param>
public sealed record FormAnswer(string FieldId, string Value);

/// <summary>
/// The customer who fills in a form: the questions are written by the agent at runtime, so a scenario can only state what the customer wants and knows.
/// It reads what the screen shows, never the sentence that the form will send.
/// </summary>
public sealed class LLMCustomer
{
    /// <summary>The options the forms are shown and the answers read back with.</summary>
    private static readonly JsonSerializerOptions FormSerializerOptions = new(JsonSerializerDefaults.Web);

    /// <summary>The customer itself, on the tier that the judge runs on.</summary>
    private readonly Lazy<AIAgent> customerAgent;

    /// <summary>Where the customer's prose and the template of the offered forms come from.</summary>
    private readonly HarnessPromptService harnessPromptService;

    /// <summary>Holds the customer to be composed over the tiers of the deployment under test.</summary>
    public LLMCustomer(ILanguageModelService llmService, HarnessPromptService harnessPromptService)
    {
        // The template of the offered forms is read at each form.
        this.harnessPromptService = harnessPromptService;

        // Most runs fill in no form, so the customer is composed at the first one. Its tier is fixed as the judge's is:
        // a careless customer would read as a badly written form.
        customerAgent = new Lazy<AIAgent>(() => llmService.GetChatClient(Records.LLMTier.Efficiency).AsAIAgent(new ChatClientAgentOptions
        {
            Id = "harness-customer",
            Name = "Customer",
            ChatOptions = new ChatOptions { Instructions = harnessPromptService.ComposeCustomerInstructions() }
        }));
    }

    /// <summary>Chooses among the forms of <paramref name="message"/> the one that serves <paramref name="wishes"/> and returns its button with the customer's answers in its sentence.</summary>
    /// <exception cref="InvalidOperationException">Thrown when the message offers no form or when the answers are not those that a channel would let through.</exception>
    public async Task<QuickReply> FillFormAsync(string wishes, ChannelMessage message)
    {
        // Without a form there is nothing to certify and the run says so.
        List<QuickReply> formButtons = [.. (message.QuickReplies ?? []).Where(quickReply => quickReply.Fields is { Count: > 0 })];
        if (formButtons.Count == 0)
            throw new InvalidOperationException("fillForm: the last answer offered no form");

        // The sentence is left out: a customer who read it would write answers that fit it, hiding a form that asks badly.
        string offeredForms = JsonSerializer.Serialize(formButtons.Select(button => new { button.Id, button.Label, button.Fields }), FormSerializerOptions);
        AgentResponse<FilledForm> response = await customerAgent.Value.RunAsync<FilledForm>(
            harnessPromptService.ResolvePromptInjection(HarnessPromptService.CustomerPromptId, "OfferedForms",
                ("wishes", wishes), ("text", message.Text ?? string.Empty), ("forms", offeredForms)),
            serializerOptions: FormSerializerOptions);

        // A provider that ignores the schema lets its model wrap the answers in a markdown fence, which would read as a form left unfilled.
        string filledFormJson = response.Text
            .Replace("```json", string.Empty)
            .Replace("```", string.Empty);

        // An empty answer pressed no button, so the run fails here instead of blaming the form.
        FilledForm filledForm = JsonSerializer.Deserialize<FilledForm>(filledFormJson, FormSerializerOptions)
            ?? throw new JsonException("fillForm: the customer returned no form");

        // The button is one of those on screen, whatever the customer answered.
        QuickReply chosenButton = formButtons.FirstOrDefault(button => string.Equals(button.Id, filledForm.ButtonId, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"fillForm: the customer chose '{filledForm.ButtonId}', which offers no form");

        // A channel keeps the form open until every question has an answer, so an unanswered one is never sent.
        Dictionary<string, string> fieldValues = filledForm.Answers.ToDictionary(answer => answer.FieldId, answer => answer.Value.Trim(), StringComparer.Ordinal);
        if (chosenButton.Fields!.FirstOrDefault(field => string.IsNullOrEmpty(fieldValues.GetValueOrDefault(field.Id))) is { } unansweredField)
            throw new InvalidOperationException($"fillForm: the customer left '{unansweredField.Label}' without an answer");

        // The same completion that Cauldron and Grimoire send.
        return chosenButton.WithFieldValues(fieldValues);
    }
}