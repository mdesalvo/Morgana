namespace Cauldron.Blazor.Interfaces;

/// <summary>Supplies the lines shown under the glow while the chat comes up.</summary>
public interface ILandingMessageService
{
    /// <summary>Returns one line of the configured pool.</summary>
    string GetLandingMessage();

    /// <summary>Returns the line that takes the landing line's place while Morgana cannot be reached.</summary>
    string GetUnreachableMessage();
}