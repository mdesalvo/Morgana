using Morgana.Contracts;

namespace Cauldron.Services.Interfaces;

/// <summary>
/// Cauldron's calls to Morgana's conversation REST API.
/// A call that Morgana refuses throws an <see cref="HttpRequestException"/> carrying her status; one that never reached her carries none.
/// </summary>
public interface IMorganaClientService
{
    /// <summary>Opens a conversation under the proposed id, which Morgana's answer may replace with one of her own.</summary>
    Task<StartConversationResponse?> StartConversationAsync(string candidateConversationId);

    /// <summary>Asks where a conversation stands, so that its state can be drawn again; one that Morgana does not know is refused with a 404.</summary>
    Task<ResumeConversationResponse?> ResumeConversationAsync(string conversationId);

    /// <summary>Returns Morgana's record of a conversation; null when she has none or when it cannot be read.</summary>
    Task<ConversationHistoryResponse?> GetHistoryAsync(string conversationId);

    /// <summary>Hands the visitor's message to Morgana, whose reply comes over the hub; a limit she has already explained there is refused with a 429.</summary>
    Task SendMessageAsync(string conversationId, string text);

    /// <summary>Asks Morgana to stop the conversation's actors, whatever she answers; its record stays.</summary>
    Task EndConversationAsync(string conversationId);
}