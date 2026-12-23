using Cauldron.Blazor.Interfaces;

namespace Cauldron.Blazor.Services;

/// <summary>
/// Supplies the lines shown under the glow: a whimsical one while Morgana warms up, a plain one while she cannot be reached.
/// Registered as a singleton: the pool is read once and shared by every circuit.
/// </summary>
public class LandingMessageService : ILandingMessageService
{
    /// <summary>The pool of landing lines that a visitor may be shown.</summary>
    private readonly string[] landingMessages;

    /// <summary>The line told under the glow while Morgana cannot be reached.</summary>
    private readonly string unreachableMessage;

    /// <summary>Picks the line; also the lock that guards its own state.</summary>
    private readonly Random random = new Random();

    /// <summary>Reads the pool of landing lines from configuration.</summary>
    public LandingMessageService(IConfiguration configuration)
    {
        // A configuration without lines falls back on one, so the glow is never left with nothing to say.
        landingMessages = configuration.GetSection("Cauldron:LandingMessages").Get<string[]>()
                            ?? ["\uD83D\uDD2E Warming up the magic... almost there! \uD83D\uDD2E"];

        // A configuration without it still tells the visitor plainly that Morgana is missing rather than late.
        unreachableMessage = configuration["Cauldron:UnreachableMessage"]
                             ?? "Morgana cannot be reached right now: this page keeps calling her and wakes as soon as she answers.";
    }

    /// <summary>Returns one line of the configured pool, picked at random.</summary>
    public string GetLandingMessage()
    {
        // Random is not thread-safe and this singleton is shared across concurrent circuits,
        // so the lock keeps two simultaneous page loads from corrupting its internal state.
        lock (random)
        {
            // Any line of the pool is as good as another.
            return landingMessages[random.Next(landingMessages.Length)];
        }
    }

    /// <summary>Returns the line told while Morgana cannot be reached.</summary>
    public string GetUnreachableMessage() => unreachableMessage;
}