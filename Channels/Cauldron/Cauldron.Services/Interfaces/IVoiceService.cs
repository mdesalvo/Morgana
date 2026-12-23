using Morgana.Contracts;

namespace Cauldron.Services.Interfaces;

/// <summary>Decides which of Morgana's replies may be heard and keeps the account of what each conversation spends on listening.</summary>
public interface IVoiceService
{
    /// <summary>Whether this installation gives Morgana a voice.</summary>
    bool IsEnabled { get; }

    /// <summary>The notice that tells the visitor why Morgana falls silent once the voice's budget is spent.</summary>
    string SpentMessage { get; }

    /// <summary>Tells whether <paramref name="conversationId"/> has spent the whole budget of its voice.</summary>
    bool IsSpent(string conversationId);

    /// <summary>Sets a reply aside for the browser to hear and returns the id it is asked with, null when it holds nothing to say aloud.</summary>
    /// <param name="fingerprint">How whoever wrote the reply sounds, null when Morgana did not tell.</param>
    string? Prepare(string conversationId, string text, PersonalityFingerprint? fingerprint);

    /// <summary>Drops a reply that nobody will ask to hear any more.</summary>
    void Discard(string speechId);

    /// <summary>
    /// Speaks into <paramref name="audio"/> the reply set aside as <paramref name="speechId"/>, telling whether it was heard to its end.
    /// The id is spent by asking, so a reply is paid for once at most.
    /// </summary>
    Task<bool> SpeakAsync(string speechId, Stream audio, CancellationToken cancellationToken);
}