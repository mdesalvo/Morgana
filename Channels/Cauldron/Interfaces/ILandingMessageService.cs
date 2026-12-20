namespace Cauldron.Interfaces;

/// <summary>Supplies the line shown under the glow while the chat comes up.</summary>
public interface ILandingMessageService
{
    /// <summary>Returns one line of the configured pool.</summary>
    string GetLandingMessage();
}