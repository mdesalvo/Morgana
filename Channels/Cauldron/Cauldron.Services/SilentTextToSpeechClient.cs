using Microsoft.Extensions.AI;

namespace Cauldron.Services;

/// <summary>Stands where the vendor would be in an installation that gives Morgana no voice.</summary>
public class SilentTextToSpeechClient : ITextToSpeechClient
{
    /// <inheritdoc />
    public Task<TextToSpeechResponse> GetAudioAsync(string text, TextToSpeechOptions? options = null, CancellationToken cancellationToken = default)
        // Whoever asks for the whole reply at once gets the same silence.
        => Task.FromResult(new TextToSpeechResponse());

    /// <inheritdoc />
    public IAsyncEnumerable<TextToSpeechResponseUpdate> GetStreamingAudioAsync(string text, TextToSpeechOptions? options = null, CancellationToken cancellationToken = default)
        // The page offers no horn while the voice is off, so nobody is waiting for a sound.
        => AsyncEnumerable.Empty<TextToSpeechResponseUpdate>();

    /// <inheritdoc />
    public object? GetService(Type serviceType, object? serviceKey = null)
        // No vendor stands behind this voice, so there is nothing but itself to hand out.
        => serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    /// <inheritdoc />
    public void Dispose()
        // Silence holds no connection to close.
        => GC.SuppressFinalize(this);
}