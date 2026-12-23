using Morgana.Contracts;

namespace Cauldron.Services.Interfaces;

/// <summary>Turns text into speech through the vendor that a customer subscribes to.</summary>
/// <remarks>Every implementation delivers raw PCM at 24 kHz, 16 bit little-endian, mono, converting whatever its vendor speaks, so nothing past this contract knows who spoke.</remarks>
public interface ITextToSpeechService
{
    /// <summary>Speaks <paramref name="text"/> in the language it is written in, piece by piece as the vendor makes it, throwing when the vendor refuses or breaks off.</summary>
    /// <param name="fingerprint">
    /// How the speaker sounds, on three levels of which an implementation uses the richest that its vendor understands;
    /// null leaves the voice to its own manner.
    /// </param>
    IAsyncEnumerable<ReadOnlyMemory<byte>> GetStreamingAudioAsync(string text, PersonalityFingerprint? fingerprint, CancellationToken cancellationToken);
}