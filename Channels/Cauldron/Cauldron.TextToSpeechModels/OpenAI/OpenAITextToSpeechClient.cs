using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using Cauldron.Services.Abstractions;
using Microsoft.Extensions.AI;
using RealtimeOutputModality = OpenAI.Realtime.RealtimeOutputModality;

namespace Cauldron.TextToSpeechModels.OpenAI;

/// <summary>Speaks with OpenAI's realtime voices, asking a model made for conversation to read each reply word for word.</summary>
public class OpenAITextToSpeechClient : ITextToSpeechClient
{
    /// <summary>The one format that Cauldron plays, as OpenAI is asked for it.</summary>
    private static readonly RealtimeAudioFormat audioFormat = new RealtimeAudioFormat(MorganaTextToSpeechModel.AudioMediaType, MorganaTextToSpeechModel.SampleRate);

    /// <summary>Opens the sessions with OpenAI, bound to the key, the address and the model of this installation.</summary>
    private readonly IRealtimeClient realtimeClient;

    /// <summary>Who speaks and with which model, as the traces of each reply tell it.</summary>
    private readonly TextToSpeechClientMetadata ttsClientMetadata;

    /// <summary>How many times a refused reply is asked for again.</summary>
    private readonly int maxRetries;

    /// <summary>Binds the client to the sessions that it speaks through and to the retries that the installation allows.</summary>
    public OpenAITextToSpeechClient(IRealtimeClient realtimeClient, int maxRetries)
    {
        this.realtimeClient = realtimeClient;
        this.maxRetries = maxRetries;

        // The sessions know already who answers them and with which model, so the traces of the voice repeat what they say.
        ChatClientMetadata? chatClientMetadata = (ChatClientMetadata?)realtimeClient.GetService(typeof(ChatClientMetadata));
        ttsClientMetadata = new TextToSpeechClientMetadata(chatClientMetadata?.ProviderName, chatClientMetadata?.ProviderUri, chatClientMetadata?.DefaultModelId);
    }

    /// <inheritdoc />
    public Task<TextToSpeechResponse> GetAudioAsync(string text, TextToSpeechOptions? options = null, CancellationToken cancellationToken = default)
        // OpenAI charges the same either way, so the whole reply is the streamed one gathered up.
        => GetStreamingAudioAsync(text, options, cancellationToken).ToTextToSpeechResponseAsync(cancellationToken);

    /// <inheritdoc />
    public async IAsyncEnumerable<TextToSpeechResponseUpdate> GetStreamingAudioAsync(string text, TextToSpeechOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        // Morgana speaks: each piece of her voice leaves for the page while OpenAI is still making the next.
        await using IAsyncEnumerator<TextToSpeechResponseUpdate> replyAudio = await RequestReplyAudioAsync();
        do
        {
            yield return replyAudio.Current;
        } while (await replyAudio.MoveNextAsync());

        #region Utilities
        // Hands over the sound of the reply once OpenAI has agreed to speak.
        async Task<IAsyncEnumerator<TextToSpeechResponseUpdate>> RequestReplyAudioAsync()
        {
            // Why OpenAI did not speak, for whoever runs Cauldron to read in the log.
            Exception? refusal = null;

            // The SDK retries its HTTP calls alone and never a web socket, so the retries of the installation are counted here.
            for (int ttsAttempt = 0; ttsAttempt <= maxRetries; ttsAttempt++)
            {
                // Morgana stays silent while she waits, so only a vendor that has just refused is given time.
                if (ttsAttempt > 0)
                    await Task.Delay(TimeSpan.FromMilliseconds(200 * ttsAttempt), cancellationToken);

                try
                {
                    // A model made for conversation may call the reply done without a word, which is as good as a refusal.
                    IAsyncEnumerator<TextToSpeechResponseUpdate> ttsResponseUpdate = SpeakAsync(text, options, cancellationToken).GetAsyncEnumerator(cancellationToken);
                    if (await ttsResponseUpdate.MoveNextAsync())
                        return ttsResponseUpdate;
                }
                catch (Exception ex) when (ex is WebSocketException or HttpRequestException)
                {
                    // A vendor under load may well agree a moment later, so its refusal counts only once the attempts are over.
                    refusal = ex;
                }
            }

            // The reply stays in writing alone, which only whoever runs Cauldron needs to know.
            throw new HttpRequestException("OpenAI did not speak.", refusal);
        }
        #endregion
    }

    /// <inheritdoc />
    public object? GetService(Type serviceType, object? serviceKey = null)
        // The traces of each reply ask here whose voice it is.
        => serviceKey is null && serviceType == typeof(TextToSpeechClientMetadata) ? ttsClientMetadata : null;

    /// <inheritdoc />
    public void Dispose()
    {
        // The sessions were opened for this voice alone, so whoever opens them goes with it.
        realtimeClient.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>Has one reply read from its first word to its last, failing on whatever keeps it from getting there.</summary>
    private async IAsyncEnumerable<TextToSpeechResponseUpdate> SpeakAsync(string text, TextToSpeechOptions? ttsOptions, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // Morgana speaks with the voice chosen for this installation, in the only format that the page can play.
        RealtimeSessionOptions realtimeSessionOptions = new RealtimeSessionOptions
        {
            Voice = ttsOptions?.VoiceId,
            OutputAudioFormat = audioFormat,
            OutputModalities = [RealtimeOutputModality.Audio.ToString()]
        };

        // Every reply has a session of its own: a voice cannot change within one and a shared one would remember other conversations.
        // Whoever stops listening closes it, which is what stops OpenAI from speaking on.
        await using IRealtimeClientSession realtimeClientSession = await realtimeClient.CreateSessionAsync(realtimeSessionOptions, cancellationToken);

        // A model made for conversation would answer the reply instead of reading it, so it is given this one order and nothing beside it.
        // The manner of whoever wrote the reply stays out too: every further word is a reason for the model to speak its own mind.
        await realtimeClientSession.SendAsync(new CreateResponseRealtimeClientMessage
        {
            Instructions = $"Do nothing but read the following message aloud, in the exact form and language in which it is written: {text}"
        }, cancellationToken);

        // The answer is read while it is being made: waiting for it whole would add seconds of silence before the first word.
        await foreach (RealtimeServerMessage realtimeServerMessage in realtimeClientSession.GetStreamingResponseAsync(cancellationToken))
        {
            switch (realtimeServerMessage)
            {
                // Only this message carries sound: the others tell the progress of the session and the transcript, which is on the page already.
                case OutputTextAudioRealtimeServerMessage { Audio: { } audioData } when realtimeServerMessage.Type == RealtimeServerMessageType.OutputAudioDelta:
                    yield return new TextToSpeechResponseUpdate([new DataContent(Convert.FromBase64String(audioData), MorganaTextToSpeechModel.AudioMediaType)])
                    {
                        Kind = TextToSpeechResponseUpdateKind.AudioUpdating
                    };
                    break;

                // OpenAI opens a session to anybody: a wrong key, like a voice that it does not know, is refused only here.
                case ErrorRealtimeServerMessage refusal:
                    throw new HttpRequestException($"OpenAI refused to speak: {refusal.Error?.ErrorCode} {refusal.Error?.Message}");

                // The reply was read to its end: the session would stay open waiting for a visitor who never talks to it.
                case ResponseCreatedRealtimeServerMessage response when realtimeServerMessage.Type == RealtimeServerMessageType.ResponseDone && response.Status == RealtimeResponseStatus.Completed:
                    yield break;

                // Without this a reply cut by a limit or by a filter would pass for a whole one, which the welcome would then repeat to every visitor.
                case ResponseCreatedRealtimeServerMessage response when realtimeServerMessage.Type == RealtimeServerMessageType.ResponseDone:
                    throw new HttpRequestException($"OpenAI stopped speaking before the end of the reply: {response.Status} {response.Error?.ErrorCode} {response.Error?.Message}");
            }
        }

        // A connection that closes on its own ends the messages without a word, which must not pass for the end of the reply.
        throw new HttpRequestException("OpenAI closed the connection before the end of the reply.");
    }
}