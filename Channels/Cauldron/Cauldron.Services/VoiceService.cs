using System.Collections.Concurrent;
using System.Security.Cryptography;
using Cauldron.Services.Interfaces;
using Cauldron.Services.Messages;
using Microsoft.Extensions.Logging;
using Morgana.Contracts;

namespace Cauldron.Services;

/// <summary>
/// Holds the replies that the browser may ask to hear and the dust that each conversation has spent on listening.
/// Registered as a singleton: the page sets a reply aside on its circuit while the browser asks for it over plain HTTP, where no circuit exists.
/// </summary>
public class VoiceService : IVoiceService
{
    /// <summary>The bytes of a second of speech in the one format that every vendor's service delivers.</summary>
    private const double AudioBytesPerSecond = 24_000 * 2;

    /// <summary>A reply waiting to be asked for: the conversation that pays for it, its words as they are said and the manner of whoever wrote them.</summary>
    private sealed record PreparedSpeech(string ConversationId, string Text, PersonalityFingerprint? Fingerprint);

    /// <summary>The replies set aside, by the id that the browser asks with.</summary>
    private readonly ConcurrentDictionary<string, PreparedSpeech> preparedSpeeches = new();

    /// <summary>
    /// The dust that each conversation has spent on its voice, by conversation.
    /// It lives as long as this process, so a reload of the page does not refill the budget.
    /// </summary>
    private readonly ConcurrentDictionary<string, double> spentDust = new();

    /// <summary>The vendor that speaks.</summary>
    private readonly ITextToSpeechService textToSpeechService;

    /// <summary>Takes from a reply the words that can be said aloud.</summary>
    private readonly IMarkdownRendererService markdownRenderer;

    /// <summary>The prices, the budget and the patience of this installation.</summary>
    private readonly TextToSpeechSettings settings;

    /// <summary>Receives the replies that the vendor failed to speak, of which the page shows nothing.</summary>
    private readonly ILogger logger;

    /// <summary>Binds the voice to its vendor and to the settings of the installation.</summary>
    public VoiceService(ITextToSpeechService textToSpeechService, IMarkdownRendererService markdownRenderer, TextToSpeechSettings settings, ILogger logger)
    {
        this.textToSpeechService = textToSpeechService;
        this.markdownRenderer = markdownRenderer;
        this.settings = settings;
        this.logger = logger;
    }

    /// <inheritdoc />
    public bool IsEnabled => settings.Enabled;

    /// <inheritdoc />
    public string SpentMessage => settings.DustLimiting.SpentMessage;

    /// <inheritdoc />
    public bool IsSpent(string conversationId)
        // The reply that crosses the budget is heard whole: only the ones after it are left to be read.
        => settings.DustLimiting.Enabled && spentDust.GetValueOrDefault(conversationId) >= settings.DustLimiting.BudgetPerConversation;

    /// <inheritdoc />
    public string? Prepare(string conversationId, string text, PersonalityFingerprint? fingerprint)
    {
        // A reply made of emoji or of a picture alone has nothing for the vendor to say.
        string spokenText = markdownRenderer.ToSpokenText(text);
        if (spokenText.Length == 0)
            return null;

        // The endpoint has no other guard than this id, so it must be impossible to guess: whoever held one could spend the visitor's dust.
        string speechId = RandomNumberGenerator.GetHexString(32, lowercase: true);
        preparedSpeeches[speechId] = new PreparedSpeech(conversationId, spokenText, fingerprint);
        return speechId;
    }

    /// <inheritdoc />
    public void Discard(string speechId)
        // Most visitors never ask, so without this every reply of every conversation would stay in memory.
        => preparedSpeeches.TryRemove(speechId, out _);

    /// <inheritdoc />
    public async Task<bool> SpeakAsync(string speechId, Stream audio, CancellationToken cancellationToken)
    {
        // Taken away before the vendor is called: a second request for the same reply finds nothing to pay for.
        if (!preparedSpeeches.TryRemove(speechId, out PreparedSpeech? speech))
            return false;

        // A single id pulls the whole attempt out of the log stream, beside what the page logged for the same conversation.
        using IDisposable? scope = logger.BeginScope(new Dictionary<string, object>
        {
            ["ConversationId"] = speech.ConversationId
        });

        // The vendor is given up on when it goes silent, however far into the reply that happens.
        TimeSpan longestSilence = TimeSpan.FromSeconds(settings.TimeoutSeconds);
        using CancellationTokenSource silenceDeadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        silenceDeadline.CancelAfter(longestSilence);

        // What was heard is what gets charged, whatever ends the reply.
        long audioBytes = 0;
        try
        {
            await foreach (ReadOnlyMemory<byte> piece in textToSpeechService.GetStreamingAudioAsync(speech.Text, speech.Fingerprint, silenceDeadline.Token))
            {
                // The vendor has given a sign of life. How long the visitor's own connection takes to carry it is not its silence.
                silenceDeadline.CancelAfter(Timeout.InfiniteTimeSpan);

                // Counted before it leaves: the vendor charges for it even when the visitor is gone.
                audioBytes += piece.Length;

                // Each piece leaves at once: Morgana starts speaking while the vendor is still making the rest.
                await audio.WriteAsync(piece, cancellationToken);
                await audio.FlushAsync(cancellationToken);

                // The wait for the next piece starts here.
                silenceDeadline.CancelAfter(longestSilence);
            }

            // A vendor that answers without a sound has not spoken.
            return audioBytes > 0;
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            // The visitor went on with the conversation or left: nobody is listening, so nothing went wrong.
            return false;
        }
        catch (Exception ex)
        {
            // The words are on the page already, so the visitor is told nothing: only whoever runs Cauldron can do something about it.
            logger.LogWarning(ex, "Morgana's voice failed after {AudioBytes} bytes of a reply of {Characters} characters", audioBytes, speech.Text.Length);
            Telemetry.SpeechFailures.Add(1);
            return false;
        }
        finally
        {
            // A call that gave no sound costs nothing. One cut short is charged for the sound that came.
            if (audioBytes > 0)
            {
                double dust = settings.Pricing.ConvertToDust(speech.Text.Length, TimeSpan.FromSeconds(audioBytes / AudioBytesPerSecond));
                spentDust.AddOrUpdate(speech.ConversationId, dust, (_, alreadySpentDust) => alreadySpentDust + dust);
                Telemetry.DustConsumed.Add(dust);
            }
        }
    }
}