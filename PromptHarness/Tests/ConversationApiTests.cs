using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Morgana.AI.Interfaces;
using Morgana.AI.Services;
using Morgana.Contracts;
using Morgana.Web.Filters;
using PromptHarness.Infrastructure.Wiring;
using Xunit;

namespace PromptHarness.Tests;

/// <summary>
/// Checks the REST API a channel talks to, as status codes and shapes: who it lets in, what a start must announce, how it answers for an unknown conversation and which commands it admits.
/// Every test works on a conversation id of its own, seeded straight on the run's storage where it needs one on record, so no turn runs and no test reads another's state.
/// Every path, status and field is spelled out literally, so the API changing shape is noticed.
/// </summary>
public sealed class ConversationApiTests
{
    /// <summary>The live host, shared with every other test class in the assembly.</summary>
    private readonly MorganaHostFixture fixture;

    /// <summary>The API as a channel calls it, on that host.</summary>
    private readonly ChannelApiClient api;

    /// <summary>Receives the assembly's one live host and calls its API as the harness channel.</summary>
    public ConversationApiTests(MorganaHostFixture fixture)
    {
        this.fixture = fixture;
        api = new ChannelApiClient(fixture);
    }

    /// <summary>Every endpoint a channel calls, so the refusals below are asserted on the whole surface rather than on the one endpoint somebody remembered.</summary>
    public static TheoryData<string, string> ChannelEndpoints => new()
    {
        { "POST", "/api/morgana/conversation/start" },
        { "POST", "/api/morgana/conversation/{id}/message" },
        { "POST", "/api/morgana/conversation/{id}/resume" },
        { "GET", "/api/morgana/conversation/{id}/history" },
        { "POST", "/api/morgana/conversation/{id}/end" },
        { "GET", "/api/morgana/commands" },
        { "POST", "/api/morgana/conversation/{id}/command" }
    };

    [Theory]
    [MemberData(nameof(ChannelEndpoints))]
    public async Task Endpoint_refuses_a_call_without_credentials(string method, string path)
    {
        // No Authorization header at all: the gate is fail-closed on every endpoint but the health probe.
        HttpResponseMessage response = await api.SendAsync(method, path, ChannelApiClient.NewConversationId(), token: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(ChannelEndpoints))]
    public async Task Endpoint_refuses_a_token_signed_with_another_key(string method, string path)
    {
        // The harness issuer, the right audience, a current token: only the key is wrong. A channel's
        // name is not its credential, so claiming it proves nothing without the key it was filed under.
        string forgedKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

        // The token is proven against the key the issuer was declared with, never against the one it was signed with.
        HttpResponseMessage response = await api.SendAsync(method, path, ChannelApiClient.NewConversationId(), api.MintToken(HarnessChannel.IssuerName, forgedKey));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(ChannelEndpoints))]
    public async Task Endpoint_refuses_a_partners_own_credentials(string method, string path)
    {
        // The mirror of AgentCardTests' channel refused at the A2A door: a partner's token is valid and
        // still not a channel's. A partner carries agent work, never people, so it opens no conversation.
        HttpResponseMessage response = await api.SendAsync(
            method, path, ChannelApiClient.NewConversationId(), api.MintToken(MorganaHostFixture.ScopedPartnerName, fixture.ScopedPartnerKey));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    /// <summary>
    /// Handshakes the start gate must refuse, each missing a fact without which no reply could be delivered or adapted.
    /// The conversation is never opened rather than failing on its first send.
    /// </summary>
    public static TheoryData<string, string> RefusedHandshakes => new()
    {
        { "no channel metadata", """{"conversationId":"{id}"}""" },
        { "no channel name", """{"conversationId":"{id}","channelMetadata":{"coordinates":{"channelName":"","deliveryMode":"webhook","callbackUrl":"http://127.0.0.1:1/hook"},"capabilities":{"supportsRichCards":true,"supportsQuickReplies":true,"supportsStreaming":true,"supportsMarkdown":true}}}""" },
        { "a delivery mode nothing serves", """{"conversationId":"{id}","channelMetadata":{"coordinates":{"channelName":"harness","deliveryMode":"carrier-pigeon"},"capabilities":{"supportsRichCards":true,"supportsQuickReplies":true,"supportsStreaming":true,"supportsMarkdown":true}}}""" },
        { "a webhook with no callback", """{"conversationId":"{id}","channelMetadata":{"coordinates":{"channelName":"harness","deliveryMode":"webhook"},"capabilities":{"supportsRichCards":true,"supportsQuickReplies":true,"supportsStreaming":true,"supportsMarkdown":true}}}""" },
        { "a webhook with a relative callback", """{"conversationId":"{id}","channelMetadata":{"coordinates":{"channelName":"harness","deliveryMode":"webhook","callbackUrl":"/hook"},"capabilities":{"supportsRichCards":true,"supportsQuickReplies":true,"supportsStreaming":true,"supportsMarkdown":true}}}""" },
        { "no capabilities", """{"conversationId":"{id}","channelMetadata":{"coordinates":{"channelName":"harness","deliveryMode":"webhook","callbackUrl":"http://127.0.0.1:1/hook"}}}""" }
    };

    [Theory]
    [MemberData(nameof(RefusedHandshakes))]
    public async Task Start_refuses_an_incomplete_handshake(string missing, string body)
    {
        string conversationId = ChannelApiClient.NewConversationId();

        // The handshake as written, under a fresh id so the record can be checked afterwards.
        HttpResponseMessage response = await api.PostJsonAsync("/api/morgana/conversation/start", body.Replace("{id}", conversationId), TestContext.Current.CancellationToken);

        // Refused with nothing left on record that a later call could mistake for an open conversation.
        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"A start with {missing} was answered {(int)response.StatusCode}, not 400.");
        Assert.False(api.ConversationIsOnRecord(conversationId), $"A start refused for {missing} left a conversation on record.");
    }

    /// <summary>
    /// Endpoints that serve a conversation already started, never one they are the first to hear of.
    /// </summary>
    public static TheoryData<string, string> ConversationEndpoints => new()
    {
        { "POST", "/api/morgana/conversation/{id}/message" },
        { "POST", "/api/morgana/conversation/{id}/resume" },
        { "GET", "/api/morgana/conversation/{id}/history" },
        { "POST", "/api/morgana/conversation/{id}/end" },
        { "POST", "/api/morgana/conversation/{id}/command" }
    };

    [Theory]
    [MemberData(nameof(ConversationEndpoints))]
    public async Task Endpoint_answers_404_for_a_conversation_never_started(string method, string path)
    {
        string conversationId = ChannelApiClient.NewConversationId();

        // A valid channel token on an id nobody started.
        HttpResponseMessage response = await api.SendAsync(method, path, conversationId, api.HarnessToken());

        // Answered as unknown and left unknown: a request that brought a conversation's database into
        // being would make the next one find a conversation with no channel to reply on.
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.False(api.ConversationIsOnRecord(conversationId), $"{method} {path} left a record behind for a conversation never started.");
    }

    [Fact]
    public async Task Start_answers_once_the_conversation_is_on_record()
    {
        string conversationId = ChannelApiClient.NewConversationId();

        // The one real start of the group, whose welcome the presenter caches for the whole process.
        HttpResponseMessage start = await api.StartAsync(conversationId);
        Assert.Equal(HttpStatusCode.Accepted, start.StatusCode);

        // Asked the instant start returns, with nothing awaited in between: a channel may send its
        // first message just as fast and it must find a conversation there, not a 404.
        HttpResponseMessage resume = await api.SendAsync("POST", "/api/morgana/conversation/{id}/resume", conversationId,
            api.HarnessToken());

        Assert.Equal(HttpStatusCode.Accepted, resume.StatusCode);
        Assert.True(api.ConversationIsOnRecord(conversationId), "Start answered before the conversation was on record.");
    }

    [Fact]
    public async Task Start_refuses_an_id_already_on_record()
    {
        string conversationId = ChannelApiClient.NewConversationId();
        await api.SeedConversationOnRecordAsync(conversationId, activeAgent: "billing", callbackUrl: "http://127.0.0.1:1/owner");

        // A second start naming the owner's id, with the harness's own handshake.
        HttpResponseMessage response = await api.StartAsync(conversationId);

        // Whoever names a conversation someone else opened is refused and its handshake stays the owner's:
        // accepted, the start would have redirected every later reply to the caller's own callback
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("http://127.0.0.1:1/owner", await api.QueryRecordAsync(conversationId, "SELECT callback_url FROM channel_metadata;"));
        Assert.Equal("billing", await api.HostPersistenceService().GetMostRecentActiveAgentAsync(conversationId));
    }

    /// <summary>
    /// Callbacks the harness channel never declared, each off the declared origins in one fact: the host, the port, the scheme or the channel.
    /// </summary>
    public static TheoryData<string, string> UndeclaredCallbacks => new()
    {
        { "an address inside the host's network", "http://169.254.169.254/latest/meta-data/" },
        { "the declared host on another port", "http://127.0.0.1:2/hook" },
        { "the declared host and port on another scheme", "https://127.0.0.1:1/hook" },
        { "another channel's origin", "https://localhost:5004/morgana-hook" }
    };

    [Theory]
    [MemberData(nameof(UndeclaredCallbacks))]
    public async Task Start_refuses_a_webhook_callback_its_channel_never_declared(string reason, string callbackUrl)
    {
        string conversationId = ChannelApiClient.NewConversationId();

        // The harness's own handshake with the callback replaced, under the harness channel's token.
        HttpResponseMessage response = await api.PostJsonAsync(
            "/api/morgana/conversation/start",
            """{"conversationId":"{id}","channelMetadata":{"coordinates":{"channelName":"harness","deliveryMode":"webhook","callbackUrl":"{callback}"},"capabilities":{"supportsRichCards":true,"supportsQuickReplies":true,"supportsStreaming":true,"supportsMarkdown":true}}}"""
                .Replace("{id}", conversationId).Replace("{callback}", callbackUrl),
            TestContext.Current.CancellationToken);

        // Refused on the wire: a stolen channel key must not aim Morgana at an address its operator never declared.
        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"A start with a callback at {reason} was answered {(int)response.StatusCode}, not 400.");
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal(
            "deliveryMode=webhook requires a callbackUrl at an origin declared for this channel under Morgana:Authentication:Issuers:CallbackOrigins.",
            body.GetProperty("error").GetString());

        // Nothing was opened, so the refused id is unknown to the history endpoint.
        HttpResponseMessage historyResponse = await api.SendAsync("GET", "/api/morgana/conversation/{id}/history", conversationId, api.HarnessToken());
        Assert.Equal(HttpStatusCode.NotFound, historyResponse.StatusCode);
    }

    [Fact]
    public async Task Start_refuses_a_webhook_from_a_channel_declaring_no_callback_origin()
    {
        string conversationId = ChannelApiClient.NewConversationId();

        // Cauldron is admitted as a channel yet declares no callback origin, since it is reached over SignalR alone.
        string cauldronKey = fixture.Configuration.GetSection("Morgana:Authentication:Issuers").GetChildren()
            .First(issuer => issuer["Name"] == "cauldron")["SymmetricKey"]
            ?? throw new InvalidOperationException("The host configuration carries no SymmetricKey for the cauldron issuer, which this case signs as.");

        // A webhook handshake at an address the harness channel does declare, signed as cauldron: the declaration is the token's own.
        HttpResponseMessage response = await api.PostJsonAsync(
            "/api/morgana/conversation/start",
            """{"conversationId":"{id}","channelMetadata":{"coordinates":{"channelName":"harness","deliveryMode":"webhook","callbackUrl":"http://127.0.0.1:1/hook"},"capabilities":{"supportsRichCards":true,"supportsQuickReplies":true,"supportsStreaming":true,"supportsMarkdown":true}}}"""
                .Replace("{id}", conversationId),
            TestContext.Current.CancellationToken,
            api.MintToken("cauldron", cauldronKey));

        // A channel declaring no origin is never delivered to by webhook, whatever address it names.
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal(
            "deliveryMode=webhook requires a callbackUrl at an origin declared for this channel under Morgana:Authentication:Issuers:CallbackOrigins.",
            body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Start_admits_a_webhook_callback_at_a_declared_origin_on_any_path()
    {
        string conversationId = ChannelApiClient.NewConversationId();

        // The declared origin with a path of the channel's own: only scheme, host and port are compared.
        HttpResponseMessage response = await api.PostJsonAsync(
            "/api/morgana/conversation/start",
            """{"conversationId":"{id}","channelMetadata":{"coordinates":{"channelName":"harness","deliveryMode":"webhook","callbackUrl":"http://127.0.0.1:1/any/path/of/its/own"},"capabilities":{"supportsRichCards":true,"supportsQuickReplies":true,"supportsStreaming":true,"supportsMarkdown":true}}}"""
                .Replace("{id}", conversationId),
            TestContext.Current.CancellationToken);

        // Admitted: the path belongs to the channel, so declaring an origin never pins one.
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }

    [Fact]
    public async Task Start_refuses_a_webhook_channel_naming_itself_other_than_its_issuer()
    {
        string conversationId = ChannelApiClient.NewConversationId();

        // The harness channel's token at a declared origin, announcing itself as another channel.
        HttpResponseMessage response = await api.PostJsonAsync(
            "/api/morgana/conversation/start",
            """{"conversationId":"{id}","channelMetadata":{"coordinates":{"channelName":"grimoire","deliveryMode":"webhook","callbackUrl":"http://127.0.0.1:1/hook"},"capabilities":{"supportsRichCards":true,"supportsQuickReplies":true,"supportsStreaming":true,"supportsMarkdown":true}}}"""
                .Replace("{id}", conversationId),
            TestContext.Current.CancellationToken);

        // Morgana signs a delivery with the key of the channel the record names, so a name other than the token's would sign with grimoire's key.
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal(
            "deliveryMode=webhook requires the channelName to be the issuer its token names, whose key signs every delivery.",
            body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Webhook_delivery_carries_a_token_vouching_for_its_body()
    {
        string conversationId = ChannelApiClient.NewConversationId();

        // A receiver of the test's own, so the delivery is read exactly as it came off the wire.
        (WebApplication receiver, string receiverAddress, ConcurrentQueue<(string? Authorization, byte[] Body)> deliveries) =
            await StartRecordingReceiverAsync(redirectLocation: null);
        try
        {
            // The record is seeded rather than started: this case reads what a delivery carries, not how a start is admitted.
            await api.SeedConversationOnRecordAsync(conversationId, activeAgent: "billing", callbackUrl: $"{receiverAddress}/hook");

            // A command whose outcome Morgana tells the user over the webhook, with no model reached.
            HttpResponseMessage commandResponse = await api.SendCommandAsync(
                conversationId, """{"name":"compact","invocationId":"signed-1"}""", TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.Accepted, commandResponse.StatusCode);

            // The first delivery the command produced.
            (string? Authorization, byte[] Body) delivery = await ReceiveFirstDeliveryAsync(deliveries);

            // The token rides as a bearer, as a channel's own token does toward Morgana.
            Assert.NotNull(delivery.Authorization);
            Assert.StartsWith("Bearer ", delivery.Authorization, StringComparison.Ordinal);

            // Morgana's token, addressed to the harness channel and signed with the harness key: the one a forger lacks.
            TokenValidationResult validationResult = await new JsonWebTokenHandler().ValidateTokenAsync(
                delivery.Authorization["Bearer ".Length..],
                new TokenValidationParameters
                {
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(fixture.IssuerKey)),
                    ValidIssuer = "morgana",
                    ValidAudience = "harness",
                    ValidateLifetime = true
                });
            Assert.True(validationResult.IsValid, $"The delivery token did not validate: {validationResult.Exception?.Message}");

            // The token vouches for these exact bytes, so a captured one opens no other body.
            Assert.Equal(
                Base64UrlEncoder.Encode(SHA256.HashData(delivery.Body)),
                validationResult.Claims["body_sha256"] as string);

            // Five minutes at most, the life a channel's own tokens have.
            Assert.True(
                validationResult.SecurityToken.ValidTo <= DateTime.UtcNow.AddMinutes(5),
                $"The delivery token lives until {validationResult.SecurityToken.ValidTo:O}, past five minutes from now.");
        }
        finally
        {
            // The receiver goes however the case ended, so no port or thread outlives it.
            await receiver.StopAsync(TestContext.Current.CancellationToken);
            await receiver.DisposeAsync();
        }
    }

    [Fact]
    public async Task Webhook_delivery_never_follows_a_redirect()
    {
        string conversationId = ChannelApiClient.NewConversationId();

        // The sink is where a redirect would carry the message if Morgana followed it.
        (WebApplication sink, string sinkAddress, ConcurrentQueue<(string? Authorization, byte[] Body)> sinkDeliveries) =
            await StartRecordingReceiverAsync(redirectLocation: null);
        (WebApplication redirector, string redirectorAddress, ConcurrentQueue<(string? Authorization, byte[] Body)> redirectorDeliveries) =
            await StartRecordingReceiverAsync($"{sinkAddress}/hook");
        try
        {
            // The record is seeded rather than started, which bypasses the start gate on purpose: this case tests delivery, not admission.
            await api.SeedConversationOnRecordAsync(conversationId, activeAgent: "billing", callbackUrl: $"{redirectorAddress}/hook");

            // A command whose outcome Morgana tells the user over the webhook, with no model reached.
            HttpResponseMessage commandResponse = await api.SendCommandAsync(
                conversationId, """{"name":"compact","invocationId":"redirect-1"}""", TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.Accepted, commandResponse.StatusCode);

            // Morgana reached the redirector, which proves the delivery was attempted at all.
            await ReceiveFirstDeliveryAsync(redirectorDeliveries);

            // A redirect that was going to be followed would already have landed: the extra wait covers a retry.
            await Task.Delay(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);

            // The sink is an address nobody declared, so no delivery may ever reach it.
            Assert.Empty(sinkDeliveries);
        }
        finally
        {
            // Both receivers go however the case ended, so no port or thread outlives it.
            await redirector.StopAsync(TestContext.Current.CancellationToken);
            await redirector.DisposeAsync();
            await sink.StopAsync(TestContext.Current.CancellationToken);
            await sink.DisposeAsync();
        }
    }

    /// <summary>Starts a receiver on a port of its own that records every webhook POST as it came off the wire, then redirects it or takes it.</summary>
    private static async Task<(WebApplication Application, string Address, ConcurrentQueue<(string? Authorization, byte[] Body)> Deliveries)> StartRecordingReceiverAsync(string? redirectLocation)
    {
        // The log would only crowd the output the suite reads.
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        WebApplication application = builder.Build();

        // What every POST carried, shared between the request threads and the test thread.
        ConcurrentQueue<(string? Authorization, byte[] Body)> deliveries = new ConcurrentQueue<(string? Authorization, byte[] Body)>();

        // Message and chunk deliveries are recorded alike, since either may be the first Morgana makes.
        foreach (string path in new[] { "/hook", "/hook/chunk" })
        {
            application.MapPost(path, async (HttpContext context) =>
            {
                // The exact bytes received, which a delivery token must have hashed.
                using MemoryStream bodyStream = new MemoryStream();
                await context.Request.Body.CopyToAsync(bodyStream, context.RequestAborted);
                deliveries.Enqueue((context.Request.Headers.Authorization.FirstOrDefault(), bodyStream.ToArray()));

                // The redirector sends the delivery on to the sink and the sink takes it.
                return redirectLocation is null
                    ? Results.Ok()
                    : Results.Redirect(redirectLocation, permanent: false, preserveMethod: true);
            });
        }

        await application.StartAsync();

        // The address the system bound, which the seeded callback and the redirect name.
        string address = application.Services.GetRequiredService<IServer>()
                                    .Features.Get<IServerAddressesFeature>()!
                                    .Addresses.First()
                                    .TrimEnd('/');
        return (application, address, deliveries);
    }

    /// <summary>Waits up to fifteen seconds for the first POST a recording receiver takes, failing the case when none arrives.</summary>
    private static async Task<(string? Authorization, byte[] Body)> ReceiveFirstDeliveryAsync(ConcurrentQueue<(string? Authorization, byte[] Body)> deliveries)
    {
        // A command's outcome reaches the webhook within moments, so fifteen seconds of silence means it was never sent.
        DateTime deadline = DateTime.UtcNow.AddSeconds(15);
        (string? Authorization, byte[] Body) firstDelivery;
        while (!deliveries.TryPeek(out firstDelivery) && DateTime.UtcNow < deadline)
            await Task.Delay(100, TestContext.Current.CancellationToken);

        // The silence fails the case with what was expected, rather than as a missing value further down.
        Assert.True(deliveries.TryPeek(out firstDelivery), "Morgana never delivered to the callback within 15 seconds.");
        return firstDelivery;
    }

    [Fact]
    public async Task Record_takes_a_departed_agent_off_active_duty_and_keeps_its_session()
    {
        string conversationId = ChannelApiClient.NewConversationId();
        await api.SeedConversationOnRecordAsync(conversationId, activeAgent: "billing");

        // The agent's session as it was written, to compare byte for byte afterwards.
        object? sessionBefore = await api.QueryRecordAsync(conversationId, "SELECT hex(agent_session) FROM morgana WHERE agent_name = 'billing';");

        // The agent hands the conversation back, which takes it off active duty.
        await api.HostPersistenceService().DeactivateAgentAsync(conversationId, "billing");

        // A second call finds the row already off duty and leaves it as it is
        await api.HostPersistenceService().DeactivateAgentAsync(conversationId, "billing");

        // The record names no agent any more while the session the agent wrote stays byte for byte as it was
        Assert.Null(await api.HostPersistenceService().GetMostRecentActiveAgentAsync(conversationId));
        Assert.Equal(sessionBefore, await api.QueryRecordAsync(conversationId, "SELECT hex(agent_session) FROM morgana WHERE agent_name = 'billing';"));
    }

    [Fact]
    public async Task Resume_reports_the_state_to_redraw()
    {
        string conversationId = ChannelApiClient.NewConversationId();
        await api.SeedConversationOnRecordAsync(conversationId, activeAgent: "billing");

        // A client coming back to a conversation billing was carrying.
        HttpResponseMessage response = await api.SendAsync("POST", "/api/morgana/conversation/{id}/resume", conversationId,
            api.HarnessToken());
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);

        // What a returning client redraws from: the id it resumed, the agent the conversation was left
        // talking to and the conversation as every push describes it, whose dust gauge is absent because
        // the harness runs with dust limiting off.
        Assert.Equal(conversationId, body.GetProperty("conversationId").GetString());
        Assert.True(body.GetProperty("resumed").GetBoolean());
        Assert.Equal("billing", body.GetProperty("activeAgent").GetString());
        JsonElement conversationMetadata = body.GetProperty("conversationMetadata");
        Assert.Equal(JsonValueKind.Null, conversationMetadata.GetProperty("dustLevel").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("dustExhaustedMessage").ValueKind);

        // A resumed client may send before any push reaches it, so the wait it owes a turn travels here too
        Assert.True(conversationMetadata.GetProperty("replyTimeoutSeconds").GetInt32() > 0);
    }

    [Fact]
    public async Task Record_left_by_1_0_0_is_brought_up_to_date_and_served()
    {
        string conversationId = ChannelApiClient.NewConversationId();
        await api.SeedConversationOnRecordAsync(conversationId, activeAgent: "billing");

        // The record as Morgana 1.0.0 left it, whose handshake knew nothing of forms.
        await api.QueryRecordAsync(conversationId, "ALTER TABLE channel_metadata DROP COLUMN supports_forms; PRAGMA user_version = 6;");
        Assert.Equal(6L, await api.QueryRecordAsync(conversationId, "PRAGMA user_version;"));

        // Opened by many callers at once, as a resumed conversation is: one that found the work half done would fail.
        await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Task.Run(() => api.HostPersistenceService().EnsureDatabaseInitializedAsync(conversationId))));
        Assert.Equal(7L, await api.QueryRecordAsync(conversationId, "PRAGMA user_version;"));

        // The handshake keeps all that its channel declared and gains no form that it never asked for.
        ChannelMetadata? channelMetadata = await api.HostPersistenceService().LoadChannelMetadataAsync(conversationId);
        Assert.Equal("harness", channelMetadata!.Coordinates.ChannelName);
        Assert.True(channelMetadata.Capabilities.SupportsRichCards);
        Assert.False(channelMetadata.Capabilities.SupportsForms);

        // The conversation goes on with the agent that was carrying it.
        HttpResponseMessage response = await api.SendAsync("POST", "/api/morgana/conversation/{id}/resume", conversationId, api.HarnessToken());
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal("billing", body.GetProperty("activeAgent").GetString());
    }

    [Fact]
    public async Task History_of_a_started_conversation_nobody_spoke_in_is_empty_not_missing()
    {
        string conversationId = ChannelApiClient.NewConversationId();
        await api.SeedConversationOnRecordAsync(conversationId, activeAgent: null);

        // The transcript of a conversation started and never spoken in.
        HttpResponseMessage response = await api.SendAsync("GET", "/api/morgana/conversation/{id}/history", conversationId, api.HarnessToken());

        // Started and silent is a conversation with an empty transcript: only one never started is a 404.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        ConversationHistoryResponse? history = await response.Content.ReadFromJsonAsync<ConversationHistoryResponse>(TestContext.Current.CancellationToken);
        Assert.NotNull(history);
        Assert.Empty(history.Messages);
    }

    [Fact]
    public async Task History_tells_how_Morgana_sounds_and_says_nothing_of_the_user()
    {
        string conversationId = ChannelApiClient.NewConversationId();
        await api.SeedConversationOnRecordAsync(conversationId, activeAgent: null);

        // A question that no agent was holding and Morgana's own answer, both kept on her side of the record.
        await api.HostPersistenceService().AppendOrchestratorMessagesAsync(conversationId,
        [
            new ChatMessage(ChatRole.User, "Good morning") { CreatedAt = DateTimeOffset.UtcNow.AddSeconds(-1) },
            new ChatMessage(ChatRole.Assistant, "Welcome back") { CreatedAt = DateTimeOffset.UtcNow }
        ]);

        // The transcript as a client catching up on a reply it missed reads it.
        HttpResponseMessage response = await api.SendAsync("GET", "/api/morgana/conversation/{id}/history", conversationId, api.HarnessToken());
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal(["Good morning", "Welcome back"], body.GetProperty("messages").EnumerateArray().Select(message => message.GetProperty("text").GetString()!));

        // One entry for the one speaker who can be heard, under the very name that signs her messages: the user's own words are nobody's to speak.
        JsonProperty fingerprint = Assert.Single(body.GetProperty("personalityFingerprints").EnumerateObject());
        Assert.Equal("Morgana", fingerprint.Name);
        Assert.Equal(["Warm", "Gentle", "Mysterious"], fingerprint.Value.GetProperty("tags").EnumerateArray().Select(tag => tag.GetString()!));
    }

    [Fact]
    public async Task End_can_be_called_twice()
    {
        string conversationId = ChannelApiClient.NewConversationId();
        await api.SeedConversationOnRecordAsync(conversationId, activeAgent: null);

        // One token for both calls, as a channel holds one for its whole session.
        string token = api.HarnessToken();

        // A channel ends a conversation on its way out, often more than once (a page closing, a
        // process stopping): the second call finds nothing to tear down and says so without failing.
        Assert.Equal(HttpStatusCode.OK, (await api.SendAsync("POST", "/api/morgana/conversation/{id}/end", conversationId, token)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await api.SendAsync("POST", "/api/morgana/conversation/{id}/end", conversationId, token)).StatusCode);

        // Ending frees the actors and keeps the record: the conversation can still be resumed.
        Assert.True(api.ConversationIsOnRecord(conversationId), "Ending a conversation deleted its record.");
    }

    [Fact]
    public async Task Health_answers_without_credentials()
    {
        // The liveness probe is asked by infrastructure holding no channel key
        HttpResponseMessage response = await api.SendAsync("GET", "/api/morgana/health", ChannelApiClient.NewConversationId(), token: null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Command_catalogue_publishes_compact()
    {
        // The catalogue as a channel reads it to fill its palette.
        HttpResponseMessage response = await api.SendAsync("GET", "/api/morgana/commands", ChannelApiClient.NewConversationId(), api.HarnessToken());
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);

        // The one command the framework itself publishes, as a channel's palette reads it
        JsonElement compact = body.GetProperty("commands").EnumerateArray()
            .Single(command => command.GetProperty("name").GetString() == "compact");
        Assert.True(compact.GetProperty("requiresActiveAgent").GetBoolean());
        Assert.False(compact.GetProperty("requiresConfirmation").GetBoolean());
    }

    /// <summary>
    /// Command requests the channel got wrong, each on a conversation that exists, refused before the command runs.
    /// The name is echoed back so the channel can tell which of its calls it was.
    /// </summary>
    public static TheoryData<string, string, string?> RefusedCommandRequests => new()
    {
        { "an unknown name", """{"name":"transmogrify"}""", "billing" },
        { "no agent carrying the conversation", """{"name":"compact"}""", null },
        { "an option the command does not declare", """{"name":"compact","options":{"depth":"3"}}""", "billing" }
    };

    [Theory]
    [MemberData(nameof(RefusedCommandRequests))]
    public async Task Command_refuses_a_request_it_could_not_run(string reason, string body, string? activeAgent)
    {
        string conversationId = ChannelApiClient.NewConversationId();
        await api.SeedConversationOnRecordAsync(conversationId, activeAgent);

        // The request as the channel wrote it.
        HttpResponseMessage response = await api.SendCommandAsync(conversationId, body.Replace("{id}", conversationId), TestContext.Current.CancellationToken);

        // A 400 that names the command, whatever the request got wrong.
        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"A command with {reason} was answered {(int)response.StatusCode}, not 400.");
        JsonElement refusal = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.True(refusal.TryGetProperty("name", out _), $"The refusal of a command with {reason} does not name the command.");
    }

    [Fact]
    public async Task Command_runs_on_the_agent_carrying_the_conversation()
    {
        string conversationId = ChannelApiClient.NewConversationId();
        await api.SeedConversationOnRecordAsync(conversationId, activeAgent: "billing");

        // /compact on an agent with no history, which answers without reaching a model.
        HttpResponseMessage response = await api.SendCommandAsync(conversationId, """{"name":"compact"}""", TestContext.Current.CancellationToken);

        // The command runs once it is admitted and the acknowledgement names it
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal(conversationId, body.GetProperty("conversationId").GetString());
        Assert.Equal("compact", body.GetProperty("command").GetString());
    }

    /// <summary>
    /// The run a channel names on its request is the run every frame of it hands back, the outcome included.
    /// That is what lets a channel tell this run's outcome from a late one of an earlier run of the same command.
    /// </summary>
    [Fact]
    public async Task Command_outcome_names_the_run_the_channel_asked_for()
    {
        string conversationId = ChannelApiClient.NewConversationId();
        await api.SeedConversationOnRecordAsync(conversationId, activeAgent: "billing", fixture.Channel.CallbackUrl);

        // A run the channel names, delivered to the harness channel where its frames are read.
        HttpResponseMessage response = await api.SendCommandAsync(conversationId, """{"name":"compact","invocationId":"run-7"}""", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);

        // Every frame the run sent is on the channel by the time the call returns
        List<ChannelMessage> frames = [];
        while (frames.LastOrDefault()?.Progress is not { Finished: true })
            frames.Add(await fixture.Channel.ReceiveAsync(conversationId, TimeSpan.FromSeconds(15)));
        Assert.All(frames, frame => Assert.Equal("run-7", frame.Progress?.InvocationId));
    }

    /// <summary>
    /// A command declaring that it cannot be taken back is refused with 400 when the request carries no Yes.
    /// No command Morgana ships asks for one, so the gate is judged alone on a registry holding such a command.
    /// </summary>
    [Fact]
    public async Task Command_needing_a_yes_is_refused_without_one()
    {
        // The request without the confirmation its command declares it needs.
        (ActionExecutingContext context, bool ran) = await AdmitAsync(new ExecuteCommandRequest("wipe"));

        // The gate stopped it with the 400 a channel reads, naming the command and the missing Yes.
        Assert.False(ran);
        BadRequestObjectResult refusal = Assert.IsType<BadRequestObjectResult>(context.Result);
        Assert.Equal(400, refusal.StatusCode);
        JsonElement body = JsonSerializer.SerializeToElement(refusal.Value);
        Assert.Equal("Command requires confirmation", body.GetProperty("error").GetString());
        Assert.Equal("wipe", body.GetProperty("name").GetString());
    }

    /// <summary>The same command carrying the Yes its channel obtained passes the gate untouched.</summary>
    [Fact]
    public async Task Command_needing_a_yes_is_admitted_with_one()
    {
        (ActionExecutingContext context, bool ran) = await AdmitAsync(new ExecuteCommandRequest("wipe", Confirmed: true));

        // The gate let it go on and left no result of its own.
        Assert.True(ran);
        Assert.Null(context.Result);
    }

    /// <summary>
    /// Puts <paramref name="request"/> through the admission gate as the command route would, on a registry holding only <see cref="IrreversibleCommand"/>.
    /// It answers the context the gate left and whether the gate let the request go on.
    /// </summary>
    private async Task<(ActionExecutingContext Context, bool Ran)> AdmitAsync(ExecuteCommandRequest request)
    {
        // The real gate, over a registry whose one command needs a Yes and over the host's record.
        CommandAdmissionFilter gate = new CommandAdmissionFilter(
            new CommandRegistryService([new IrreversibleCommand()]), api.HostPersistenceService(), NullLogger.Instance);

        // The context MVC would build for the command route, the request bound as its action argument.
        RouteData route = new RouteData();
        route.Values["conversationId"] = ChannelApiClient.NewConversationId();
        ActionExecutingContext context = new ActionExecutingContext(
            new ActionContext(new DefaultHttpContext(), route, new ActionDescriptor()),
            [],
            new Dictionary<string, object?> { ["request"] = request },
            controller: new object());

        // The next step only records that the gate reached it, since the command must never run.
        bool ran = false;
        await gate.OnActionExecutionAsync(context, () =>
        {
            ran = true;
            return Task.FromResult(new ActionExecutedContext(context, [], context.Controller));
        });

        // The result the gate set, if any, with whether it let the request through.
        return (context, ran);
    }

    /// <summary>A command that cannot be taken back, which is all the gate reads of it: it is never run.</summary>
    private sealed class IrreversibleCommand : ICommand
    {
        /// <inheritdoc />
        public CommandDescriptor Descriptor { get; } = new("wipe", "Forget this conversation", RequiresConfirmation: true);

        /// <inheritdoc />
        public Task ExecuteAsync(string conversationId, string? invocationId, IReadOnlyDictionary<string, string> options, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The admission gate never runs a command.");
    }
}