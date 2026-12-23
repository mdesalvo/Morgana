using System.Net.Http.Json;
using Cauldron.Services.Interfaces;
using Cauldron.Services.Messages;
using Microsoft.Extensions.Logging;
using Morgana.Contracts;

namespace Cauldron.Services;

/// <summary>Calls Morgana's conversation REST API on behalf of one visitor; her replies come over the hub and never from here.</summary>
public class MorganaClientService : IMorganaClientService
{
    /// <summary>Calls Morgana's conversation REST API with the channel's token.</summary>
    private readonly HttpClient _httpClient;

    /// <summary>Receives what Morgana said of a call she refused, which the caller only knows by its status.</summary>
    private readonly ILogger _logger;

    /// <summary>Binds the client to the signed connection and to the log of Cauldron.</summary>
    public MorganaClientService(
        HttpClient httpClient,
        ILogger logger)
    {
        _httpClient = httpClient;
        _logger = logger;
    }

    /// <inheritdoc/>
    public async Task<StartConversationResponse?> StartConversationAsync(string candidateConversationId)
    {
        // Cauldron announces itself by name and declares every capability, so Morgana adapts nothing of what it sends.
        StartConversationRequest request = new(
            ConversationId: candidateConversationId,
            ChannelMetadata: CauldronChannelMetadata.Profile);

        // Morgana settles the handshake and creates the conversation's actors.
        HttpResponseMessage response = await _httpClient.PostAsJsonAsync(
            "/api/morgana/conversation/start", request);

        // A refused handshake is a fault of the installation, such as a key that does not match: only the body tells the operator which.
        if (!response.IsSuccessStatusCode)
        {
            string errorContent = await response.Content.ReadAsStringAsync();
            _logger.LogError("Failed to start conversation: {StatusCode} - {Error}", response.StatusCode, errorContent);
        }

        // The caller tells the visitor with the status alone.
        response.EnsureSuccessStatusCode();

        // The id in the answer is the one every later call and every push is keyed on.
        return await response.Content.ReadFromJsonAsync<StartConversationResponse>();
    }

    /// <inheritdoc/>
    public async Task<ResumeConversationResponse?> ResumeConversationAsync(string conversationId)
    {
        // Morgana only says where the conversation stands: its actors come back later, with its first message.
        HttpResponseMessage response = await _httpClient.PostAsync(
            $"/api/morgana/conversation/{conversationId}/resume", content: null);

        // A stale id is the ordinary refusal here, so the caller weighs the status before calling it a failure.
        response.EnsureSuccessStatusCode();

        // The active agent and the dust level, which the page draws before the transcript.
        return await response.Content.ReadFromJsonAsync<ResumeConversationResponse>();
    }

    /// <inheritdoc/>
    public async Task<ConversationHistoryResponse?> GetHistoryAsync(string conversationId)
    {
        try
        {
            _logger.LogInformation("Retrieving history for conversation {ConversationId}", conversationId);

            // Morgana's persisted record of the conversation.
            HttpResponseMessage response = await _httpClient.GetAsync(
                $"/api/morgana/conversation/{conversationId}/history");

            // The record was found: its messages go to the caller as they are.
            if (response.IsSuccessStatusCode)
            {
                ConversationHistoryResponse? history = await response.Content
                    .ReadFromJsonAsync<ConversationHistoryResponse>();

                _logger.LogInformation(
                    "Retrieved {MessagesLength} messages for conversation {ConversationId}", history?.Messages?.Length ?? 0, conversationId);

                // The caller redraws the transcript or looks for missed replies in it.
                return history;
            }

            // Expected whenever a saved id outlives the conversation behind it; null lets the
            // caller fall back to a fresh conversation rather than treating it as an error.
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                _logger.LogWarning("Conversation {ConversationId} not found (404)", conversationId);
                return null;
            }

            // Any other status: the body is read only so the failure is diagnosable from the log.
            string errorContent = await response.Content.ReadAsStringAsync();
            _logger.LogError(
                "Failed to retrieve history for {ConversationId}: {ResponseStatusCode} - {ErrorContent}", conversationId, response.StatusCode, errorContent);

            // A history that cannot be read is reported as absent: the caller decides how to recover.
            return null;
        }
        catch (Exception ex)
        {
            // Morgana unreachable or the body unreadable: the same outcome as any other failure.
            _logger.LogError(ex, "Exception retrieving history for conversation {ConversationId}", conversationId);
            return null;
        }
    }

    /// <inheritdoc/>
    public async Task SendMessageAsync(string conversationId, string text)
    {
        // The visitor's words, which Morgana answers over the hub.
        HttpResponseMessage response = await _httpClient.PostAsJsonAsync(
            $"/api/morgana/conversation/{conversationId}/message", new SendMessageRequest(Text: text));

        _logger.LogInformation("Message sent, response status: {StatusCode}", response.StatusCode);

        // A refused message has no reply to wait for: the caller must free the composer.
        response.EnsureSuccessStatusCode();
    }

    /// <inheritdoc/>
    public async Task EndConversationAsync(string conversationId)
    {
        // Morgana stops the conversation's actors: the manager, the supervisor, the guard, the classifier, the router and the agents.
        // The persisted history is untouched: this frees actors and deletes no data.
        await _httpClient.PostAsync($"/api/morgana/conversation/{conversationId}/end", content: null);
    }
}