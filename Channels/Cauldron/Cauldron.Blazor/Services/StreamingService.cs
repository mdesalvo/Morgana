using System.Globalization;
using Cauldron.Blazor.Interfaces;
using Cauldron.Blazor.Messages;
using Morgana.Contracts;

namespace Cauldron.Blazor.Services;

/// <summary>
/// Drives the typewriter effect for streaming responses: buffers the chunks arriving from SignalR and releases them into the visible message a few characters per tick.
/// Chunks and finalization arrive on the circuit's thread while the typewriter ticks on the thread pool, so every read
/// and write of the session goes through _sessionLock.
/// </summary>
public class StreamingService : IStreamingService
{
    /// <summary>Holds the message list that the streaming message is added to.</summary>
    private readonly IChatStateService _chatStateService;

    /// <summary>Supplies the typewriter pace.</summary>
    private readonly IConfiguration _configuration;

    /// <summary>
    /// Guards the buffer, the timer and the streaming message.
    /// Without it a finalization landing mid-tick empties the buffer under the tick's feet and the resulting exception on
    /// the timer thread brings the whole process down.
    /// </summary>
    private readonly Lock _sessionLock = new();

    /// <summary>Holds the received text that the typewriter has not revealed yet.</summary>
    private string _streamingBuffer = string.Empty;

    /// <summary>Releases the buffer into the message; null when no response is being typed out.</summary>
    private Timer? _typewriterTimer;

    /// <summary>The message on screen that the typewriter is writing into; null between responses.</summary>
    private ChatMessage? _currentStreamingMessage;

    /// <summary>The complete message of the response being typed out; null while the response is still arriving.</summary>
    private ChannelMessage? _completeMessage;

    /// <summary>Completes once the response being typed out is whole on screen.</summary>
    private TaskCompletionSource? _revealCompletion;

    /// <summary>The milliseconds between two ticks of the typewriter.</summary>
    private int _tickMilliseconds;

    /// <summary>The characters each tick reveals.</summary>
    private int _tickChars;

    /// <summary>The longest that the typewriter goes on after the complete message has arrived.</summary>
    private const int LongestRemainderMilliseconds = 3000;

    /// <summary>Raised when the UI should re-render (after each typewriter tick or streaming state change).</summary>
    public event Action? OnStateChanged;

    /// <summary>
    /// True while a response is still arriving.
    /// A response whose complete message has arrived no longer counts, even while it is still being typed out: the next
    /// message must not be taken as its ending.
    /// </summary>
    public bool IsStreaming
    {
        get
        {
            lock (_sessionLock)
                return _currentStreamingMessage is not null && _completeMessage is null;
        }
    }

    /// <summary>Completes once the response being typed out is whole on screen, at once when none is.</summary>
    public Task RevealCompletion
    {
        get
        {
            lock (_sessionLock)
                return _revealCompletion?.Task ?? Task.CompletedTask;
        }
    }

    /// <summary>
    /// True while text already received is still being revealed.
    /// A turn in this state is alive: Morgana has spoken and the screen is simply catching up with it.
    /// </summary>
    public bool IsRevealing
    {
        get
        {
            lock (_sessionLock)
                return _streamingBuffer.Length > 0 || _completeMessage is not null;
        }
    }

    /// <summary>Creates the streaming service of one chat session.</summary>
    public StreamingService(IChatStateService chatState, IConfiguration configuration)
    {
        _chatStateService = chatState;
        _configuration = configuration;
    }

    /// <summary>Queues a chunk of the reply, opening the streaming message and its typewriter on the reply's first chunk.</summary>
    public async Task HandleChunkAsync(string chunkText)
    {
        // Set only when a session begins here: the previous timer is disposed outside the lock.
        Timer? leftoverTimer = null;
        bool isNewSession = false;

        lock (_sessionLock)
        {
            // The previous response is complete but still being typed out: it is put whole on screen, so this chunk
            // opens a message of its own instead of extending that one.
            if (_completeMessage is not null)
                ShowCompleteMessage();

            // No response in progress means this is the opening chunk of a new one.
            if (_currentStreamingMessage is null)
            {
                // The agent is no longer "thinking", it is answering: the placeholder makes way.
                _chatStateService.RemoveTypingIndicator();

                // Starts empty and grows one tick at a time; the agent name is taken from current
                // state because the message carrying the authoritative one has not arrived yet.
                _currentStreamingMessage = new ChatMessage
                {
                    ConversationId = _chatStateService.ConversationId,
                    Text = string.Empty,
                    Type = MessageType.Assistant,
                    Timestamp = DateTime.UtcNow,
                    AgentName = _chatStateService.CurrentAgentName,
                    IsStreaming = true
                };

                // On screen from the first chunk, empty, so the message appears where the typing indicator was.
                _chatStateService.ChatMessages.Add(_currentStreamingMessage);

                // A previous session's leftovers must not leak into this response.
                _streamingBuffer = string.Empty;

                // Typewriter pace, re-read per session so a config change needs no restart.
                // Both fall back to their defaults on a missing, unparsable or non-positive value.
                int.TryParse(_configuration["Cauldron:StreamingResponse:TypewriterTickMilliseconds"], NumberStyles.Integer, CultureInfo.InvariantCulture, out _tickMilliseconds);
                if (_tickMilliseconds <= 0)
                    _tickMilliseconds = 15;
                int.TryParse(_configuration["Cauldron:StreamingResponse:TypewriterTickChars"], NumberStyles.Integer, CultureInfo.InvariantCulture, out _tickChars);
                if (_tickChars <= 0)
                    _tickChars = 1;

                // The previous session's timer, when its teardown tick has not run yet, is stopped
                // once the lock is released.
                leftoverTimer = _typewriterTimer;

                // Whoever must wait for this response to be read whole waits on this session alone.
                _revealCompletion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

                // From here the text surfaces at the typewriter's pace, whatever the network's.
                _typewriterTimer = new Timer(TypewriterTick, null, 0, _tickMilliseconds);
                isNewSession = true;
            }

            // Chunks are queued, never rendered directly: the timer decides the pace at which
            // they surface, which is what makes the text type out instead of appearing in bursts.
            _streamingBuffer += chunkText;
        }

        // Disposed outside the lock: waiting for an in-flight tick that needs the lock would deadlock.
        if (leftoverTimer is not null)
            await leftoverTimer.DisposeAsync();

        // The streaming message just appeared: the page repaints to show it.
        if (isNewSession)
            OnStateChanged?.Invoke();
    }

    /// <summary>
    /// Gives the streaming session its complete message, which the typewriter goes on revealing to its end.
    /// The server is the source of truth for the final text: Morgana's channel adapter may rewrite the message before
    /// delivery, so what is left to reveal is taken from it and no longer from the chunks.
    /// </summary>
    public void FinalizeStreaming(ChannelMessage completeMessage)
    {
        lock (_sessionLock)
        {
            // Nothing was streaming: this response arrived complete and the caller handles it.
            if (_currentStreamingMessage is null || _completeMessage is not null)
                return;

            // The agent signs its page at once, while its words are still being written.
            _completeMessage = completeMessage;
            _currentStreamingMessage.AgentName = completeMessage.AgentName;

            // As much of the final text as was already on screen stays there and the rest is queued. Putting it all up
            // here would cut the typewriter short on every reply that arrives faster than it is typed, which is most of them.
            int revealedLength = Math.Min(_currentStreamingMessage.Text.Length, completeMessage.Text.Length);
            _currentStreamingMessage.Text = completeMessage.Text[..revealedLength];
            _streamingBuffer = completeMessage.Text[revealedLength..];

            // The welcome keeps the typewriter's own pace: it opens the scene and the visitor has asked nothing yet.
            if (string.Equals(completeMessage.MessageType, ChannelMessageTypes.Presentation, StringComparison.OrdinalIgnoreCase))
                return;

            // A long remainder is typed faster, so the visitor never waits on the buttons for an answer already here.
            int remainingTicks = Math.Max(1, LongestRemainderMilliseconds / _tickMilliseconds);
            _tickChars = Math.Max(_tickChars, (int)Math.Ceiling((double)_streamingBuffer.Length / remainingTicks));
        }
    }

    /// <summary>
    /// Closes a response Morgana stopped sending.
    /// What was revealed stays in the conversation as the partial reply it is, because it is what Morgana actually said;
    /// the session is freed so the next turn does not write into a message belonging to the abandoned one.
    /// </summary>
    public void AbandonStreaming()
    {
        lock (_sessionLock)
        {
            // No response was being streamed: nothing to close.
            if (_currentStreamingMessage is null)
                return;

            // The message stays on screen as it is, no longer growing.
            _currentStreamingMessage.IsStreaming = false;
            StopStreaming();
        }
    }

    /// <summary>Reveals the next characters of the buffer, ending the session once the buffer is drained and the reply is complete.</summary>
    private void TypewriterTick(object? state)
    {
        lock (_sessionLock)
        {
            // The session was already torn down; a tick may still be in flight.
            if (_currentStreamingMessage == null)
                return;

            // Nothing left to reveal: the session either ends here or waits for more text.
            if (string.IsNullOrEmpty(_streamingBuffer))
            {
                // The typewriter is merely outrunning the network, so it keeps ticking.
                if (_completeMessage is null)
                    return;

                // Everything was read in its time: the buttons and the card may come.
                ShowCompleteMessage();
            }
            // Text is waiting: the tick reveals its share of it.
            else
            {
                // Clamped to what is actually buffered, so a fast tick rate cannot overrun the text.
                int charsToTake = Math.Min(_tickChars, _streamingBuffer.Length);
                _currentStreamingMessage.Text += _streamingBuffer[..charsToTake];
                _streamingBuffer = _streamingBuffer[charsToTake..];
            }
        }

        // Raised outside the lock: the repaint may run right here on the timer thread and incoming
        // chunks must not wait for it to finish.
        OnStateChanged?.Invoke();
    }

    /// <summary>
    /// Puts the complete message on screen whole, with its buttons and its card, then ends the session.
    /// Must be called holding _sessionLock, with a complete message at hand.
    /// </summary>
    private void ShowCompleteMessage()
    {
        // Already there when the typewriter reached the end, put up here when another response cuts in.
        _currentStreamingMessage!.Text = _completeMessage!.Text;

        // Attachments only exist on the finished message: earlier they would invite a press on a reply not read to its end.
        _currentStreamingMessage.QuickReplies = _completeMessage.QuickReplies;
        _currentStreamingMessage.RichCard = _completeMessage.RichCard;
        _currentStreamingMessage.IsStreaming = false;
        StopStreaming();
    }

    /// <summary>
    /// Tears the session down.
    /// Must be called holding _sessionLock.
    /// </summary>
    private void StopStreaming()
    {
        // No more ticks: the response is over or abandoned.
        _typewriterTimer?.Dispose();
        _typewriterTimer = null;

        // Text still queued belongs to a response that is no longer being typed.
        _streamingBuffer = string.Empty;

        // Frees the service for the next response.
        _currentStreamingMessage = null;
        _completeMessage = null;

        // The reply that waited behind this one may go on screen.
        _revealCompletion?.TrySetResult();
        _revealCompletion = null;
    }

    /// <summary>Stops the typewriter when the visitor's circuit closes.</summary>
    public async ValueTask DisposeAsync()
    {
        // Taken under the lock so a tick cannot be rearmed while the timer is being released.
        Timer? typewriterTimer;
        lock (_sessionLock)
        {
            typewriterTimer = _typewriterTimer;

            // A tick already queued finds no session and returns.
            _typewriterTimer = null;

            // Nobody is left to read the rest: whoever waits for it is let go.
            _revealCompletion?.TrySetResult();
        }

        // Waited out so no tick runs against a service that is already gone.
        if (typewriterTimer is not null)
            await typewriterTimer.DisposeAsync();
    }
}