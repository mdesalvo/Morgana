using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Morgana.AI.Abstractions;
using Morgana.AI.Adapters;
using Morgana.AI.Attributes;
using Morgana.AI.Interfaces;
using static Morgana.AI.Records;

namespace Examples.Witches;

/// <summary>The head gardener of The Greenhouse &amp; Nursery, whose tools all come from the GardeningMCP server.</summary>
[HandlesIntent("gardening")]
[RequiresLLMTier(LLMTier.Economy)]
[UsesMCPServer(GardeningWitch.AlmanacServerAddress)]
public class GardeningWitch : MorganaWitch
{
    /// <summary>The address where the GardeningMCP server answers, shared by this agent and the server.</summary>
    public const string AlmanacServerAddress = "http://localhost:5006/mcp";

    /// <summary>Hands the adapter to the base, which builds the agent from its prompt and the tools its server offers.</summary>
    public GardeningWitch(
        string conversationId,
        ILanguageModelService llmService,
        IPromptResolverService promptResolverService,
        IConversationPersistenceService conversationPersistenceService,
        ILogger logger,
        MorganaWitchAdapter morganaWitchAdapter,
        IConfiguration configuration) : base(conversationId, llmService, promptResolverService, conversationPersistenceService, logger, morganaWitchAdapter, configuration) { }
}