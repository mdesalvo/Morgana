namespace Alembic.Models;

/// <summary>
/// An agent's six sections as the shell shows them, keyed by the rail that writes each.
/// </summary>
public static class AgentSections
{
    /// <summary>The rail whose prose stands with the agent's voice tags.</summary>
    public const int PersonalityRail = 2;

    /// <summary>The rail whose content is the tools rather than prose.</summary>
    public const int ToolkitRail = 3;

    /// <summary>Every section rail, in the order the track walks them.</summary>
    public static IReadOnlyList<int> All { get; } = [1, 2, 3, 4, 5, 6];

    /// <summary>
    /// A section's prose as the client reads it; <c>null</c> while unwritten.
    /// The Toolkit has no prose and answers <c>null</c>: callers list its tools instead.
    /// </summary>
    public static string? Prose(AgentDraft agent, int rail) => rail switch
    {
        // Each prose rail reads its section without the label; any other rail, the Toolkit included, has none.
        1 => AgentRows.Plain(agent.Target),
        PersonalityRail => AgentRows.Plain(agent.Personality),
        4 => AgentRows.Plain(agent.Territory),
        5 => AgentRows.Plain(agent.Instructions),
        6 => AgentRows.Plain(agent.Formatting),
        _ => null
    };
}