using Morgana.Contracts;

namespace Morgana.AI.Interfaces;

/// <summary>Tells a channel how each speaker of a conversation sounds, for the channels that give Morgana a voice.</summary>
public interface IPersonalityFingerprintService
{
    /// <summary>The fingerprint of whoever signs as <paramref name="agentName"/>, such as <c>Morgana (Billing)</c>; Morgana's own when no agent does.</summary>
    /// <exception cref="InvalidOperationException">A prompt of the deployment declares voice tags that no speech service was taught.</exception>
    Task<PersonalityFingerprint> GetFingerprintAsync(string agentName);
}