using System.Collections.Concurrent;
using System.Security.Cryptography;
using Cauldron.Services.Abstractions;
using Cauldron.Services.Interfaces;
using Cauldron.Services.Messages;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Morgana.Contracts;

namespace Cauldron.Services;

/// <summary>
/// Holds the replies that the browser may ask to hear and the dust that each conversation has spent on listening.
/// Registered as a singleton: the page sets a reply aside on its circuit while the browser asks for it over plain HTTP, where no circuit exists.
/// </summary>
public class VoiceService : IVoiceService
{
    /// <summary>The bytes of a second of speech in the one format that every vendor's client delivers.</summary>
    private const double AudioBytesPerSecond = MorganaTextToSpeechModel.SampleRate * 2;

    /// <summary>Stands for the conversation in the account and in the logs of a recording, which belongs to every visitor and is charged to none.</summary>
    private const string PresentationConversationId = "presentation";

    /// <summary>The replies set aside, by the id that the browser asks with, each with its words as they are said in place of its text.</summary>
    private readonly ConcurrentDictionary<string, ChannelMessage> preparedSpeeches = new();

    /// <summary>The welcomes set aside, by the id that the browser asks with, each with the recording that its visitor will hear.</summary>
    private readonly ConcurrentDictionary<string, PresentationRecording> preparedPresentations = new();

    /// <summary>The sound of the welcome that Morgana gives today, by its words: it holds one at a time.</summary>
    private readonly ConcurrentDictionary<string, Lazy<PresentationRecording>> presentationRecordings = new();

    /// <summary>
    /// The dust that each conversation has spent on its voice, by conversation.
    /// It lives as long as this process, so a reload of the page does not refill the budget.
    /// </summary>
    private readonly ConcurrentDictionary<string, double> spentDust = new();

    /// <summary>The vendor that speaks.</summary>
    private readonly ITextToSpeechClient textToSpeechClient;

    /// <summary>Takes from a reply the words that can be said aloud.</summary>
    private readonly IMarkdownRendererService markdownRenderer;

    /// <summary>The prices, the budget and the patience of this installation.</summary>
    private readonly TextToSpeechSettings settings;

    /// <summary>Receives the replies that the vendor failed to speak, of which the page shows nothing.</summary>
    private readonly ILogger logger;

    /// <summary>Binds the voice to its vendor and to the settings of the installation.</summary>
    public VoiceService(ITextToSpeechClient textToSpeechClient, IMarkdownRendererService markdownRenderer, TextToSpeechSettings settings, ILogger logger)
    {
        this.textToSpeechClient = textToSpeechClient;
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
    public string? Prepare(ChannelMessage message)
    {
        // A reply made of emoji or of a picture alone has nothing for the vendor to say.
        string spokenText = markdownRenderer.ToSpokenText(message.Text);
        if (spokenText.Length == 0)
            return null;

        // The endpoint has no other guard than this id, so it must be impossible to guess: whoever held one could spend the visitor's dust.
        string speechId = RandomNumberGenerator.GetHexString(32, lowercase: true);
        ChannelMessage speech = message with { Text = spokenText };

        // The welcome alone is the same for every visitor: any other reply is private to its conversation, so it is spoken once and never kept.
        // Only the words that Morgana sends decide what is recorded, so no visitor can have it made again by playing with the horn.
        if (string.Equals(message.MessageType, ChannelMessageTypes.Presentation, StringComparison.OrdinalIgnoreCase))
            preparedPresentations[speechId] = presentationRecordings.GetOrAdd(
                spokenText,
                welcome => new Lazy<PresentationRecording>(() =>
                {
                    // The recording runs apart from the page that received the welcome, which may close at any moment.
                    PresentationRecording presentationRecording = new PresentationRecording();
                    _ = Task.Run(() => RecordPresentationAsync(speech, presentationRecording));
                    return presentationRecording;
                })
            ).Value;
        else
            preparedSpeeches[speechId] = speech;

        return speechId;
    }

    /// <inheritdoc />
    public void Discard(string speechId)
        // Most visitors never ask, so without this every reply of every conversation would stay in memory.
        => _ = preparedSpeeches.TryRemove(speechId, out _) || preparedPresentations.TryRemove(speechId, out _);

    /// <inheritdoc />
    public async Task<bool> SpeakAsync(string speechId, Stream audio, CancellationToken cancellationToken)
    {
        // Taken away before the vendor is called: a second request for the same reply finds nothing to pay for.
        if (preparedSpeeches.TryRemove(speechId, out ChannelMessage? speech))
            return await SynthesizeAsync(speech, piece => DeliverAsync(piece, audio, cancellationToken), cancellationToken);

        // The id belongs to no reply that is still waiting to be heard.
        if (!preparedPresentations.TryRemove(speechId, out PresentationRecording? presentationRecording))
            return false;

        try
        {
            // The conversation is charged nothing. Whoever leaves while the welcome is still being recorded only stops listening to it.
            return await presentationRecording.PlayAsync(audio, cancellationToken);
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            // The visitor chose a button or left before the welcome reached them, which is no failure.
            return false;
        }
    }

    /// <summary>Records Morgana's welcome from its first word to its last for whoever is listening already and for whoever will.</summary>
    private async Task RecordPresentationAsync(ChannelMessage presentation, PresentationRecording presentationRecording)
    {
        // New words mean that Morgana restarted and wrote her welcome again: nobody will be greeted with the old one any more.
        foreach (string formerWelcome in presentationRecordings.Keys.Where(welcome => welcome != presentation.Text))
            presentationRecordings.TryRemove(formerWelcome, out _);

        // No visitor can cut it short: only the vendor's own silence ends it early.
        bool isWhole = await SynthesizeAsync(presentation with { ConversationId = PresentationConversationId }, presentationRecording.AddAsync, CancellationToken.None);

        // A failure is not kept: the next visitor whom Morgana welcomes has it recorded again.
        if (!isWhole)
            presentationRecordings.TryRemove(presentation.Text, out _);

        // Whoever is still listening learns how the welcome ended.
        presentationRecording.Close(isWhole);
    }

    /// <summary>Sends a piece of sound to the browser of whoever is listening.</summary>
    private static async Task DeliverAsync(ReadOnlyMemory<byte> piece, Stream audio, CancellationToken cancellationToken)
    {
        // Each piece leaves at once: Morgana starts speaking while the vendor is still making the rest.
        await audio.WriteAsync(piece, cancellationToken);
        await audio.FlushAsync(cancellationToken);
    }

    /// <summary>Has the vendor speak <paramref name="speech"/>, hands over each piece of its sound and charges what was heard, telling whether it came to its end.</summary>
    private async Task<bool> SynthesizeAsync(ChannelMessage speech, Func<ReadOnlyMemory<byte>, Task> deliverPiece, CancellationToken cancellationToken)
    {
        // A single id pulls the whole attempt out of the log stream, beside what the page logged for the same conversation.
        using IDisposable? scope = logger.BeginScope(new Dictionary<string, object>
        {
            ["ConversationId"] = speech.ConversationId
        });

        // The vendor is given up on when it goes silent, however far into the reply that happens.
        // The visitor who leaves has no part in it: cancelling the call for them would be traced as a failure of the vendor.
        TimeSpan longestSilence = TimeSpan.FromSeconds(settings.Reliability.TimeoutSeconds);
        using CancellationTokenSource silenceDeadline = new CancellationTokenSource();
        silenceDeadline.CancelAfter(longestSilence);

        // Every reply has options of its own: two of them may be spoken at once, each in the manner of whoever wrote it.
        TextToSpeechOptions options = settings.Options.Clone();

        // A reply that comes with no fingerprint leaves the voice to its own manner.
        if (speech.PersonalityFingerprint is not null)
            options.AdditionalProperties = new AdditionalPropertiesDictionary { [nameof(PersonalityFingerprint)] = speech.PersonalityFingerprint };

        // What was heard is what gets charged, whatever ends the reply.
        long audioBytes = 0;
        try
        {
            await foreach (TextToSpeechResponseUpdate update in textToSpeechClient.GetStreamingAudioAsync(speech.Text, options, silenceDeadline.Token))
            {
                // The vendor has given a sign of life. How long the visitor's own connection takes to carry it is not its silence.
                silenceDeadline.CancelAfter(Timeout.InfiniteTimeSpan);

                // Nobody listens any more: the vendor's call is simply closed here and nothing went wrong.
                if (cancellationToken.IsCancellationRequested)
                    return false;

                // A vendor may tell of its progress too: only the sound is for the page.
                foreach (DataContent piece in update.Contents.OfType<DataContent>())
                {
                    // Counted before it leaves: the vendor charges for it even when the visitor is gone.
                    audioBytes += piece.Data.Length;

                    // The wait for whoever receives it is outside the vendor's deadline, which stands still until the next piece is asked for.
                    await deliverPiece(piece.Data);
                }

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

    /// <summary>The sound of a welcome, which every visitor hears from its first word while the vendor may still be making the rest.</summary>
    private sealed class PresentationRecording
    {
        /// <summary>The sound made so far, in order; whoever reads or changes the recording holds its lock.</summary>
        private readonly List<byte[]> pieces = [];

        /// <summary>Wakes the visitors who have heard all there is, at the next piece or at the end.</summary>
        private TaskCompletionSource progress = NewProgress();

        /// <summary>Whether the vendor came to the end of the welcome; null while it is still speaking.</summary>
        private bool? isWhole;

        /// <summary>Adds the piece that the vendor has just made.</summary>
        public Task AddAsync(ReadOnlyMemory<byte> piece)
        {
            // The vendor's client may use its memory again, while this sound is kept until Morgana changes her welcome.
            lock (pieces)
            {
                pieces.Add(piece.ToArray());
                WakeListeners();
            }

            // No visitor holds the vendor back: each one hears at the pace of their own connection.
            return Task.CompletedTask;
        }

        /// <summary>Ends the recording, telling whether the welcome is whole.</summary>
        public void Close(bool isWhole)
        {
            lock (pieces)
            {
                // Whoever asks for a broken welcome from here on would hear it stop halfway: they are left to read it.
                if (!isWhole)
                    pieces.Clear();

                this.isWhole = isWhole;
                WakeListeners();
            }
        }

        /// <summary>Plays the welcome from its first word into <paramref name="audio"/>, telling whether it was heard to its end.</summary>
        public async Task<bool> PlayAsync(Stream audio, CancellationToken cancellationToken)
        {
            // Every visitor is at a point of their own.
            int heardPieces = 0;
            while (true)
            {
                // What comes next is read together with the signal of what follows it, so no piece can slip in between.
                byte[]? piece;
                Task nextProgress;
                lock (pieces)
                {
                    piece = heardPieces < pieces.Count ? pieces[heardPieces] : null;
                    // The visitor has heard all that will ever come.
                    if (piece is null && isWhole is { } hasReachedEnd)
                        return hasReachedEnd;

                    nextProgress = progress.Task;
                }

                // The visitor is as far as the vendor: they wait for it here, unless they leave first.
                if (piece is null)
                {
                    await nextProgress.WaitAsync(cancellationToken);
                    continue;
                }

                // A recording made long ago leaves as fast as the connection carries it.
                await DeliverAsync(piece, audio, cancellationToken);
                heardPieces++;
            }
        }

        /// <summary>Tells the waiting visitors that the recording has changed.</summary>
        private void WakeListeners()
        {
            // The signal for the change after this one is in place before anybody wakes and looks for it.
            TaskCompletionSource reachedProgress = progress;
            progress = NewProgress();
            reachedProgress.SetResult();
        }

        /// <summary>Makes a signal whose listeners go on by themselves, so that a visitor's connection never runs on the vendor's time.</summary>
        private static TaskCompletionSource NewProgress()
            // Resumed in place, a listener would also run inside the lock of the recording.
            => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}