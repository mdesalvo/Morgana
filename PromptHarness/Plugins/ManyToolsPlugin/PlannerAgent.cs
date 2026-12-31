using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Morgana.AI;
using Morgana.AI.Abstractions;
using Morgana.AI.Adapters;
using Morgana.AI.Attributes;
using Morgana.AI.Interfaces;

namespace ManyToolsPlugin;

/// <summary>The planner of the customers' gardens, whose nine tools are one more than a presentation shows as buttons.</summary>
[HandlesIntent("planner")]
[RequiresLLMTier(Records.LLMTier.Efficiency)]
public class PlannerAgent : MorganaAgent
{
    /// <summary>Hands the adapter to the base, which builds the agent from its prompt and the nine tools of <see cref="PlannerTool"/>.</summary>
    public PlannerAgent(string conversationId,
        ILanguageModelService llmService,
        IPromptResolverService promptResolverService,
        IConversationPersistenceService persistenceService,
        ILogger logger,
        MorganaAgentAdapter adapter,
        IConfiguration configuration)
        : base(conversationId, llmService, promptResolverService, persistenceService, logger, adapter, configuration) { }
}