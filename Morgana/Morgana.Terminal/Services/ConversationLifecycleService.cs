using Microsoft.Extensions.Configuration;
using Morgana.Terminal.Interfaces;
using Spectre.Console;

namespace Morgana.Terminal.Services;

/// <summary>
/// Drives a TTY channel process from its first conversation to its exit.
/// It opens the conversation with Morgana, waits for the presentation, hands the terminal to the live UI and ends whichever
/// conversation is on screen when the UI returns, since /new may have replaced the first one meanwhile.
/// </summary>
public sealed class ConversationLifecycleService
{
    /// <summary>The fallback for the channel's <c>StartupTimeoutSeconds</c> when it is absent or not positive.</summary>
    private const int DefaultStartupTimeoutSeconds = 30;

    /// <summary>Ends the conversation on Morgana's REST endpoints.</summary>
    private readonly MorganaClientService morganaClientService;

    /// <summary>Opens the conversation and names the one on screen.</summary>
    private readonly TerminalSessionService session;

    /// <summary>Joins Morgana's published commands to the palette once the conversation is open.</summary>
    private readonly TerminalCommandRegistryService commandRegistry;

    /// <summary>Paces the attempts to open the conversation while Morgana is unreachable.</summary>
    private readonly MorganaStartRetryPolicy startRetryPolicy;

    /// <summary>Where Morgana's deliveries land, routed from here to the UI.</summary>
    private readonly WebhookReceiverService webhookReceiverService;

    /// <summary>The live terminal UI the conversation is handed to once Morgana has spoken.</summary>
    private readonly ITerminalUi terminalUi;

    /// <summary>Supplies the line shown while the handshake is under way.</summary>
    private readonly LandingMessageService landingMessageService;

    /// <summary>How long to wait for Morgana's presentation before entering the UI anyway, longer on providers with cold starts.</summary>
    private readonly TimeSpan startupTimeout;

    /// <summary>Builds the lifecycle on its collaborators and reads the startup timeout from configuration.</summary>
    public ConversationLifecycleService(
        MorganaClientService morganaClientService,
        TerminalSessionService session,
        TerminalCommandRegistryService commandRegistry,
        MorganaStartRetryPolicy startRetryPolicy,
        WebhookReceiverService webhookReceiverService,
        ITerminalUi terminalUi,
        LandingMessageService landingMessageService,
        IConfiguration configuration,
        ChannelProfile profile)
    {
        // The collaborators the conversation is driven through
        this.morganaClientService = morganaClientService;
        this.session = session;
        this.commandRegistry = commandRegistry;
        this.startRetryPolicy = startRetryPolicy;
        this.webhookReceiverService = webhookReceiverService;
        this.terminalUi = terminalUi;
        this.landingMessageService = landingMessageService;

        // The wait for the presentation is the channel's own setting; one that is not positive falls back to the default,
        // since a zero wait would show an empty conversation every time
        int startupTimeoutSeconds = configuration.GetValue<int?>(profile.SectionKey("StartupTimeoutSeconds")) ?? DefaultStartupTimeoutSeconds;
        startupTimeout = TimeSpan.FromSeconds(startupTimeoutSeconds > 0 ? startupTimeoutSeconds : DefaultStartupTimeoutSeconds);
    }

    /// <summary>
    /// Runs the conversation from handshake to end, returning when the user quits, <paramref name="stopping"/> fires or the conversation cannot be opened.
    /// The webhook listener must already be accepting Morgana's deliveries.
    /// </summary>
    public async Task RunAsync(CancellationToken stopping)
    {
        // Something alive on screen while the handshake and the presentation are on their way
        AnsiConsole.MarkupLine($"[italic grey70]{Markup.Escape(landingMessageService.GetLandingMessage())}[/]");

        // The first delivery is awaited from here on, before the handshake can possibly have been answered
        Task presentationArrived = RouteWebhookToUi();

        // A conversation that cannot be opened leaves nothing to run
        if (!await OpenConversationAsync(stopping))
            return;

        try
        {
            // Morgana's commands join the palette whenever the catalogue answers: a slow one must not hold the UI back
            _ = commandRegistry.LoadMorganaCatalogAsync(stopping);

            // The handover waits for Morgana's first words, within the startup timeout.
            await WaitForPresentationAsync(presentationArrived);

            // The conversation lives on the terminal's second screen, so the user finds the shell as it was on leaving.
            // The host's stopping token tears the UI down on SIGTERM, SIGINT and SIGHUP, so the process
            // can exit and docker's --rm reclaims the container
            await AnsiConsole.AlternateScreenAsync(() => terminalUi.RunAsync(session, stopping));
        }
        finally
        {
            // Whichever conversation is on screen by now: /new may have replaced the one opened above
            await morganaClientService.EndConversationAsync(session.ConversationId);
        }
    }

    /// <summary>
    /// Sends every delivery from Morgana to the UI queue, returning a task that completes on the first one.
    /// The first message gates the handover: entering the live display as soon as the handshake returns would show an empty
    /// panel while the presentation is still in flight.
    /// </summary>
    private Task RouteWebhookToUi()
    {
        // Completed by the first delivery, whichever thread of Kestrel's brings it.
        TaskCompletionSource firstMessageArrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        webhookReceiverService.OnMessage = message =>
        {
            // The first delivery opens the gate of the handover to the live UI
            firstMessageArrived.TrySetResult();
            terminalUi.EnqueueIncoming(message);
        };

        // A channel that renders no chunks leaves the sink unset: the receiver then turns them away
        webhookReceiverService.OnChunk = terminalUi.ChunkSink;

        // The gate of the handover.
        return firstMessageArrived.Task;
    }

    /// <summary>
    /// Opens the first conversation, returning whether it could be.
    /// A Morgana not up yet or being redeployed is waited for at the retry policy's pace until the user quits; only a refusal
    /// that would repeat forever, such as a rejected key, is reported at once.
    /// </summary>
    private async Task<bool> OpenConversationAsync(CancellationToken stopping)
    {
        // Attempts go on until one succeeds, the user quits or Morgana refuses for good.
        for (int failedAttempts = 0; ; failedAttempts++)
        {
            try
            {
                // One attempt opens the conversation and makes it the one on screen
                await session.OpenConversationAsync(stopping);
                return true;
            }
            catch (OperationCanceledException) when (stopping.IsCancellationRequested)
            {
                // The user quit while waiting: there is no conversation to run
                return false;
            }
            catch (Exception ex) when (MorganaStartRetryPolicy.IsWorthRetrying(ex))
            {
                // The pace of the retry grows with the attempts that failed
                TimeSpan retryDelay = startRetryPolicy.NextRetryDelay(failedAttempts);
                AnsiConsole.MarkupLine($"[grey70]Morgana is not answering ({Markup.Escape(ex.Message)}): trying again in {retryDelay.TotalSeconds:0}s, Ctrl+C to quit[/]");
                try
                {
                    // The wait ends early when the user quits
                    await Task.Delay(retryDelay, stopping);
                }
                catch (OperationCanceledException)
                {
                    // The user quit while waiting: there is no conversation to run
                    return false;
                }
            }
            catch (Exception ex)
            {
                // A refusal that would repeat forever is told at once
                AnsiConsole.MarkupLine($"[red]Failed to open conversation with Morgana:[/] {Markup.Escape(ex.Message)}");
                return false;
            }
        }
    }

    /// <summary>
    /// Waits for the presentation within <see cref="startupTimeout"/>, past which the UI is entered anyway.
    /// An empty conversation is a better place to be than a terminal stuck on the landing line.
    /// </summary>
    private async Task WaitForPresentationAsync(Task presentationArrived)
    {
        try
        {
            // The wait is bounded by the startup timeout
            await presentationArrived.WaitAsync(startupTimeout);
        }
        catch (TimeoutException)
        {
            // Morgana is late: the presentation will land in the UI whenever it arrives
        }
    }
}