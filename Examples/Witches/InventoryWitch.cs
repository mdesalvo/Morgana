using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Morgana.AI.Abstractions;
using Morgana.AI.Adapters;
using Morgana.AI.Attributes;
using Morgana.AI.Interfaces;
using static Morgana.AI.Records;

namespace Examples.Witches;

/// <summary>The shop assistant of The Greenhouse &amp; Nursery, who answers on stock and confirms orders.</summary>
[HandlesIntent("inventory")]
[RequiresLLMTier(LLMTier.Efficiency)]
public class InventoryWitch : MorganaWitch
{
    /// <summary>Hands the adapter to the base, which builds the agent from its prompt, its tools and its colleagues.</summary>
    public InventoryWitch(
        string conversationId,
        ILanguageModelService llmService,
        IPromptResolverService promptResolverService,
        IConversationPersistenceService conversationPersistenceService,
        ILogger logger,
        MorganaWitchAdapter morganaWitchAdapter,
        IConfiguration configuration) : base(conversationId, llmService, promptResolverService, conversationPersistenceService, logger, morganaWitchAdapter, configuration) { }
}