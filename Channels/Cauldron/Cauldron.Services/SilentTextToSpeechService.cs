using Cauldron.Services.Interfaces;
using Morgana.Contracts;

namespace Cauldron.Services;

/// <summary>Stands where the vendor would be in an installation that gives Morgana no voice.</summary>
public class SilentTextToSpeechService : ITextToSpeechService
{
    /// <inheritdoc />
    public IAsyncEnumerable<ReadOnlyMemory<byte>> GetStreamingAudioAsync(string text, PersonalityFingerprint? fingerprint, CancellationToken cancellationToken)
        // The page offers no horn while the voice is off, so nobody is waiting for a sound.
        => AsyncEnumerable.Empty<ReadOnlyMemory<byte>>();
}