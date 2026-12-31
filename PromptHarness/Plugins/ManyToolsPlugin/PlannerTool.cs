using System.ComponentModel;
using Microsoft.Extensions.Logging;
using Morgana.AI;
using Morgana.AI.Abstractions;
using Morgana.AI.Attributes;

namespace ManyToolsPlugin;

/// <summary>
/// The nine tools of the garden planner. Only their number and their descriptions matter to the group that loads them:
/// each answers a fixed sheet, since a presentation calls none.
/// </summary>
[ProvidesToolForIntent("planner")]
public class PlannerTool : MorganaTool
{
    /// <summary>Builds the tool over the logger and the turn context that the adapter hands every tool.</summary>
    public PlannerTool(
        ILogger toolLogger,
        Func<ToolContext> getToolContext) : base(toolLogger, getToolContext) { }

    /// <summary>Works out how often a potted plant is watered.</summary>
    [Description("Works out how much and how often to water one potted plant.")]
    public Task<string> PlanWatering(
        [Description("The name of the plant.")] [ToolParameter(Records.ToolScope.Request)] string plant) => Task.FromResult("""{"everyDays":4,"litres":0.5}""");

    /// <summary>Returns the soil mix of a plant.</summary>
    [Description("Returns the soil mix that one plant grows best in.")]
    public Task<string> GetSoilMix(
        [Description("The name of the plant.")] [ToolParameter(Records.ToolScope.Request)] string plant) => Task.FromResult("""{"compost":60,"sand":20,"bark":20}""");

    /// <summary>Returns when a plant is pruned.</summary>
    [Description("Returns when and how one plant is pruned.")]
    public Task<string> GetPruningGuide(
        [Description("The name of the plant.")] [ToolParameter(Records.ToolScope.Request)] string plant) => Task.FromResult("""{"month":"February","cut":"above an outward-facing bud"}""");

    /// <summary>Finds the plants that grow well beside another.</summary>
    [Description("Finds the plants that grow well beside one plant.")]
    public Task<string> FindCompanionPlants(
        [Description("The name of the plant.")] [ToolParameter(Records.ToolScope.Request)] string plant) => Task.FromResult("""{"companions":["lavender","catmint"]}""");

    /// <summary>Returns the frost dates of a town.</summary>
    [Description("Returns the dates of the first and of the last frost in one town.")]
    public Task<string> GetFrostDates(
        [Description("The name of the town.")] [ToolParameter(Records.ToolScope.Request)] string town) => Task.FromResult("""{"firstFrost":"15 November","lastFrost":"20 March"}""");

    /// <summary>Returns how a plant is propagated.</summary>
    [Description("Returns how new plants are grown from one that the customer already has.")]
    public Task<string> GetPropagationGuide(
        [Description("The name of the plant.")] [ToolParameter(Records.ToolScope.Request)] string plant) => Task.FromResult("""{"method":"cuttings","month":"August"}""");

    /// <summary>Returns the remedy against a pest.</summary>
    [Description("Returns the remedy against one garden pest.")]
    public Task<string> GetPestRemedy(
        [Description("The name of the pest.")] [ToolParameter(Records.ToolScope.Request)] string pest) => Task.FromResult("""{"remedy":"soapy water, once a week"}""");

    /// <summary>Lays out a flower bed.</summary>
    [Description("Lays out a flower bed from its size.")]
    public Task<string> PlanFlowerBed(
        [Description("The width of the bed in centimetres.")] [ToolParameter(Records.ToolScope.Request)] int widthInCentimetres,
        [Description("The length of the bed in centimetres.")] [ToolParameter(Records.ToolScope.Request)] int lengthInCentimetres) => Task.FromResult("""{"rows":3,"plantsPerRow":5}""");

    /// <summary>Tells whether a plant is harmful to pets or children.</summary>
    [Description("Tells whether one plant is harmful to pets or children.")]
    public Task<string> CheckPlantSafety(
        [Description("The name of the plant.")] [ToolParameter(Records.ToolScope.Request)] string plant) => Task.FromResult("""{"harmfulToPets":false,"harmfulToChildren":false}""");
}