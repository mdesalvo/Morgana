using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Morgana.AI;
using Morgana.AI.Adapters;
using Morgana.AI.Interfaces;
using Morgana.AI.Services;
using Morgana.Contracts;
using PromptHarness.Infrastructure;
using PromptHarness.Infrastructure.Engine;
using Xunit;

namespace PromptHarness.Tests;

/// <summary>
/// The fingerprint that tells a channel how each speaker sounds: how it is composed from the prompts, which voice tags are refused and how it leaves with a message.
/// The prompts are written here and the only model is a scripted one, so nothing is spent.
/// </summary>
public sealed class PersonalityFingerprintTests
{
    /// <summary>The conversation that the delivered message belongs to.</summary>
    private const string ConversationId = "fingerprint-check";

    /// <summary>The personality of the agent that most checks compose.</summary>
    private const string AgentPersonality = "You keep the accounts.";

    [Fact]
    public async Task An_agent_adds_its_tags_to_Morganas_own()
    {
        // Morgana as she ships beside an agent that declares two tags, not in the order the list of tags has them.
        IPersonalityFingerprintService fingerprintService = ShippedMorganaWith(AgentPrompt("""["Precise", "formal"]"""));

        PersonalityFingerprint morgana = await fingerprintService.GetFingerprintAsync("Morgana");
        PersonalityFingerprint agent = await fingerprintService.GetFingerprintAsync("Morgana (Billing)");

        // She comes first because the agent characterises her, then the agent's in the order its author gave them.
        Assert.Equal([PersonalityTag.Warm], morgana.Tags);
        Assert.Equal([PersonalityTag.Warm, PersonalityTag.Precise, PersonalityTag.Formal], agent.Tags);

        // A service directed in words reads both personalities, hers above the agent's.
        Assert.Equal($"{morgana.Prompt}\n{AgentPersonality}", agent.Prompt);

        // A service that takes numbers alone finds hers at zero and the agent's a small step away from it.
        Assert.Equal((0d, 0d), (morgana.Expressiveness, morgana.Pace));
        Assert.Equal((-0.25, -0.25), (agent.Expressiveness, agent.Pace));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("[]")]
    [InlineData("""["Warm"]""")]
    public async Task An_agent_that_adds_no_tag_sounds_like_Morgana(string? voiceTags)
    {
        // The property left out, left empty or saying again what Morgana is already.
        IPersonalityFingerprintService fingerprintService = ShippedMorganaWith(AgentPrompt(voiceTags));

        PersonalityFingerprint agent = await fingerprintService.GetFingerprintAsync("Morgana (Billing)");

        // Her tag appears once and nothing moves the voice from hers.
        Assert.Equal([PersonalityTag.Warm], agent.Tags);
        Assert.Equal((0d, 0d), (agent.Expressiveness, agent.Pace));
    }

    [Fact]
    public async Task A_speaker_that_no_agent_answers_to_sounds_like_Morgana()
    {
        IPersonalityFingerprintService fingerprintService = ShippedMorganaWith(AgentPrompt("""["Formal"]"""));

        // The lines of an agent uninstalled since still stand on record.
        Assert.Same(
            await fingerprintService.GetFingerprintAsync("Morgana"),
            await fingerprintService.GetFingerprintAsync("Morgana (Departed)"));
    }

    [Theory]
    [InlineData("a tag that does not exist", """["Formal", "Grumpy"]""")]
    [InlineData("two tags in one string", """["Formal, Precise"]""")]
    [InlineData("a number in place of a tag", """["3"]""")]
    [InlineData("the same tag twice", """["Formal", "formal"]""")]
    public async Task Voice_tags_that_no_service_was_taught_are_refused(string reason, string voiceTags)
    {
        IPersonalityFingerprintService fingerprintService = ShippedMorganaWith(AgentPrompt(voiceTags));

        // Morgana's own is all that the host asks for at startup, so it has to be enough to meet the fault of an agent.
        InvalidOperationException refusal = await Assert.ThrowsAsync<InvalidOperationException>(
            () => fingerprintService.GetFingerprintAsync("Morgana"));

        // Whoever wrote the prompt learns which one is wrong and what could stand there.
        Assert.True(refusal.Message.Contains("'Billing'", StringComparison.Ordinal), $"The refusal of {reason} does not name the prompt: {refusal.Message}");
        Assert.True(refusal.Message.Contains("DownToEarth", StringComparison.Ordinal), $"The refusal of {reason} does not list the tags: {refusal.Message}");
    }

    [Fact]
    public async Task Every_tag_tells_its_delivery_in_numbers_within_the_range()
    {
        // Each tag on its own, since a tag forgotten by the numbers would fail the first deployment that declares it.
        foreach (PersonalityTag tag in Enum.GetValues<PersonalityTag>())
        {
            IPersonalityFingerprintService fingerprintService = ShippedMorganaWith(AgentPrompt($"""["{tag}"]"""));
            PersonalityFingerprint agent = await fingerprintService.GetFingerprintAsync("Morgana (Billing)");

            // One tag bends Morgana's own manner and never takes the voice to the end of its range.
            Assert.InRange(agent.Expressiveness, -0.5, 0.5);
            Assert.InRange(agent.Pace, -0.5, 0.5);
        }
    }

    [Fact]
    public async Task Many_tags_leaning_the_same_way_stop_at_the_end_of_the_range()
    {
        // An author may declare as many as describe the agent, here all those that slow it down.
        IPersonalityFingerprintService fingerprintService = ShippedMorganaWith(AgentPrompt("""["Solemn", "Unhurried", "Calm", "Patient"]"""));
        PersonalityFingerprint agent = await fingerprintService.GetFingerprintAsync("Morgana (Billing)");

        // Every one of them reaches the channel while the numbers stay within what the contract promises.
        Assert.Equal([PersonalityTag.Warm, PersonalityTag.Solemn, PersonalityTag.Unhurried, PersonalityTag.Calm, PersonalityTag.Patient], agent.Tags);
        Assert.Equal((-0.5, -1d), (agent.Expressiveness, agent.Pace));
    }

    [Fact]
    public async Task A_tag_pulling_against_Morgana_leaves_the_numbers_to_her()
    {
        // A Morgana who takes her time, beside an agent that would hurry her and be livelier than she is.
        ScriptedDomain domain = new ScriptedDomain(AgentPrompt("""["Brisk", "Playful"]"""));
        IPersonalityFingerprintService fingerprintService = new ConfigurationPersonalityFingerprintService(
            new ScriptedMorgana(Prompt("Morgana", "You take your time.", """["Unhurried"]""")), domain);

        PersonalityFingerprint agent = await fingerprintService.GetFingerprintAsync("Morgana (Billing)");

        // Her pace stands while the liveliness, on which she says nothing, is the agent's to add.
        Assert.Equal((0.5, 0d), (agent.Expressiveness, agent.Pace));
    }

    [Fact]
    public async Task A_message_leaves_with_a_fingerprint_that_the_adapting_model_never_read()
    {
        // A channel that shows no buttons, so the message has to be rewritten by a model.
        ScriptedLanguageModelService languageModel = new ScriptedLanguageModelService(() => """{"text": "Your invoice is paid.", "quickReplies": null}""");
        ConfigurationPromptResolverService promptResolver = new ConfigurationPromptResolverService(new ScriptedDomain());
        ChannelMetadataStore channelMetadataStore = GuardRailServiceFactory.CreateChannelMetadataStore();
        await channelMetadataStore.RegisterChannelMetadataAsync(ConversationId, new ChannelMetadata
        {
            Coordinates = new ChannelCoordinates { ChannelName = "harness", DeliveryMode = "scripted" },
            Capabilities = new ChannelCapabilities(
                SupportsRichCards: false, SupportsQuickReplies: false, SupportsStreaming: false, SupportsMarkdown: false, SupportsForms: false)
        });

        // The whole way out of Morgana, ending on a transport that keeps what it is handed.
        RecordingChannel channel = new RecordingChannel();
        AdaptingChannelService channelService = new AdaptingChannelService(
            new ChannelServiceFactory([new ChannelServiceRegistration("scripted", channel)]),
            channelMetadataStore,
            new MorganaChannelAdapter(languageModel, promptResolver, NullLogger.Instance),
            ShippedMorganaWith(AgentPrompt("""["DownToEarth"]""")),
            new ConfigurationBuilder().Build());

        await channelService.SendMessageAsync(new ChannelMessage
        {
            ConversationId = ConversationId,
            Text = "Your invoice is paid.",
            AgentName = "Morgana (Billing)",
            QuickReplies = [new QuickReply("details", "Details", "Show me the details")]
        });

        // The model was paid to rewrite the message and not to read a personality, not even an empty one.
        Assert.Equal(1, languageModel.Calls);
        Assert.DoesNotContain("personalityFingerprint", languageModel.UserPrompt!, StringComparison.OrdinalIgnoreCase);

        // What the channel receives, spelled as a client in any language reads it.
        JsonElement fingerprint = JsonSerializer.SerializeToElement(Assert.Single(channel.Messages)).GetProperty("personalityFingerprint");
        Assert.EndsWith(AgentPersonality, fingerprint.GetProperty("prompt").GetString(), StringComparison.Ordinal);
        Assert.Equal(["Warm", "DownToEarth"], fingerprint.GetProperty("tags").EnumerateArray().Select(tag => tag.GetString()!));
        Assert.Equal(0, fingerprint.GetProperty("expressiveness").GetDouble());
        Assert.Equal(0, fingerprint.GetProperty("pace").GetDouble());
    }

    /// <summary>The service over the morgana.json that ships and the given agent.</summary>
    private static ConfigurationPersonalityFingerprintService ShippedMorganaWith(Records.Prompt agentPrompt)
    {
        // One domain for both readers, as the host has it.
        ScriptedDomain domain = new ScriptedDomain(agentPrompt);
        return new ConfigurationPersonalityFingerprintService(new ConfigurationPromptResolverService(domain), domain);
    }

    /// <summary>The prompt of a billing agent declaring <paramref name="voiceTags"/>, written as JSON; null leaves the property out.</summary>
    private static Records.Prompt AgentPrompt(string? voiceTags) => Prompt("Billing", AgentPersonality, voiceTags);

    /// <summary>A prompt with the only two parts that a fingerprint is made of, its properties read from JSON as the host reads them.</summary>
    private static Records.Prompt Prompt(string id, string personality, string? voiceTags) =>
        new Records.Prompt(id, "Target", "Instructions", "Formatting", personality, null, "en-US", "1",
            voiceTags is null ? [] : JsonSerializer.Deserialize<List<Dictionary<string, object>>>($$"""[{"VoiceTags": {{voiceTags}}}]""")!);

    /// <summary>A Morgana of the test's own in place of the shipped one.</summary>
    private sealed class ScriptedMorgana(Records.Prompt prompt) : IPromptResolverService
    {
        /// <summary>Answers with the scripted prompt, the only one that the service resolves by id.</summary>
        public Task<Records.Prompt> ResolveAsync(string promptID) => Task.FromResult(prompt);
    }

    /// <summary>A transport that keeps every message instead of carrying it anywhere.</summary>
    private sealed class RecordingChannel : IChannelService
    {
        /// <summary>The messages handed over, in order.</summary>
        public List<ChannelMessage> Messages { get; } = [];

        /// <summary>Keeps the message as the channel would have received it.</summary>
        public Task SendMessageAsync(ChannelMessage channelMessage)
        {
            Messages.Add(channelMessage);
            return Task.CompletedTask;
        }

        /// <summary>Never reached: the channel of these checks declares no streaming.</summary>
        public Task SendStreamChunkAsync(string conversationId, string chunkText)
            => throw new InvalidOperationException("A chunk was sent to a channel that takes none.");
    }
}