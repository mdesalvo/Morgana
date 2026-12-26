using Morgana.AI.Interfaces;
using Morgana.Contracts;

namespace Morgana.AI.Services;

/// <summary>
/// Composes every speaker's fingerprint from the personalities and the voice tags that <c>morgana.json</c> and the plugins' <c>agents.json</c> declare.
/// No model is asked, so an agent sounds the same at every start and its fingerprint costs nothing.
/// </summary>
public class ConfigurationPersonalityFingerprintService : IPersonalityFingerprintService
{
    /// <summary>
    /// How far each tag moves the delivery from the voice as its vendor made it, for the speech services that take numbers and no words.
    /// </summary>
    private static readonly Dictionary<PersonalityTag, (double Variation, double Speed)> deliveryShifts = new()
    {
        [PersonalityTag.Brisk] = (0, 0.35),
        [PersonalityTag.Calm] = (-0.25, -0.10),
        [PersonalityTag.DownToEarth] = (-0.05, 0.05),
        [PersonalityTag.Firm] = (-0.10, 0.05),
        [PersonalityTag.Formal] = (-0.20, -0.05),
        [PersonalityTag.Gentle] = (-0.15, -0.15),
        [PersonalityTag.Lively] = (0.40, 0.15),
        [PersonalityTag.Mysterious] = (-0.10, -0.20),
        [PersonalityTag.Patient] = (-0.05, -0.20),
        [PersonalityTag.Playful] = (0.35, 0.05),
        [PersonalityTag.Precise] = (-0.05, -0.10),
        [PersonalityTag.Reassuring] = (0.05, -0.10),
        [PersonalityTag.Solemn] = (-0.35, -0.30),
        [PersonalityTag.Unhurried] = (0, -0.35),
        [PersonalityTag.Warm] = (0.10, 0)
    };

    /// <summary>
    /// The fingerprint of every speaker, by the name it signs its messages with.
    /// The prompts never change after deployment, so all of them are composed on the first request, which the host makes at startup.
    /// </summary>
    private readonly Lazy<Task<Dictionary<string, PersonalityFingerprint>>> fingerprintsByAgentName;

    /// <summary>Defers the composition until the first fingerprint is asked for.</summary>
    public ConfigurationPersonalityFingerprintService(IPromptResolverService promptResolverService, IAgentConfigurationService agentConfigurationService)
        => fingerprintsByAgentName = new Lazy<Task<Dictionary<string, PersonalityFingerprint>>>(() => ComposeFingerprintsAsync(promptResolverService, agentConfigurationService));

    /// <inheritdoc/>
    public async Task<PersonalityFingerprint> GetFingerprintAsync(string agentName)
    {
        // Composed once for the whole deployment, so a reply on its way out waits for nothing but a lookup.
        Dictionary<string, PersonalityFingerprint> fingerprints = await fingerprintsByAgentName.Value;

        // A record may still carry the lines of an agent that has since been uninstalled: they are told in Morgana's own manner.
        return fingerprints.GetValueOrDefault(agentName) ?? fingerprints[Constants.Morgana];
    }

    /// <summary>Composes the fingerprint of Morgana and of every agent of the deployment, refusing the voice tags that no speech service was taught.</summary>
    private static async Task<Dictionary<string, PersonalityFingerprint>> ComposeFingerprintsAsync(
        IPromptResolverService promptResolverService, IAgentConfigurationService agentConfigurationService)
    {
        // Hers comes first because an agent that declares no tag of its own sounds like her.
        Records.Prompt morganaPrompt = await promptResolverService.ResolveAsync(Constants.Morgana);
        List<PersonalityTag> morganaTags = ReadVoiceTags(morganaPrompt);

        // She is one speaker among the others, told in numbers on the same scale as her agents.
        Dictionary<string, PersonalityFingerprint> fingerprints = new(StringComparer.OrdinalIgnoreCase)
        {
            [Constants.Morgana] = ComposeFingerprint(morganaPrompt.Personality ?? string.Empty, morganaTags)
        };

        // Every installed agent is composed now, so a wrong tag stops the host and never a conversation.
        foreach (Records.Prompt agentPrompt in await agentConfigurationService.GetAgentPromptsAsync())
        {
            // What an agent declares is the whole of its manner: Morgana's own tags are hers alone and reach only an agent that declares none.
            List<PersonalityTag> agentTags = ReadVoiceTags(agentPrompt) is { Count: > 0 } declaredTags ? declaredTags : morganaTags;

            // Filed under the name the agent signs with, which is all that a message on its way out says of its speaker.
            fingerprints[$"Morgana ({agentPrompt.ID})"] = ComposeFingerprint(
                $"{morganaPrompt.Personality}\n{agentPrompt.Personality}".Trim(),
                agentTags);
        }

        // Every speaker that a message of this deployment can be signed by.
        return fingerprints;
    }

    /// <summary>Tells a speaker on the three levels, its numbers being the sum of what its tags do to the voice.</summary>
    private static PersonalityFingerprint ComposeFingerprint(string personality, List<PersonalityTag> voiceTags)
    {
        // Many tags leaning the same way stop at the end of the range that a speech service was promised.
        // Rounded to the two decimals that the tags are weighed in: the channel would otherwise read the noise of the sum.
        double variation = Math.Round(Math.Clamp(voiceTags.Sum(tag => deliveryShifts[tag].Variation), -1, 1), 2);
        double speed = Math.Round(Math.Clamp(voiceTags.Sum(tag => deliveryShifts[tag].Speed), -1, 1), 2);

        // A speech service picks the one level that it understands.
        return new PersonalityFingerprint(personality, voiceTags, variation, speed);
    }

    /// <summary>The voice tags that a prompt declares, none when it leaves its speaker to sound like Morgana.</summary>
    private static List<PersonalityTag> ReadVoiceTags(Records.Prompt prompt)
    {
        // Leaving the property out is a choice: the agent is heard in Morgana's own manner.
        List<string> declaredNames = prompt.GetAdditionalPropertyOrDefault<List<string>>(Constants.PromptProperties.VoiceTags, []);

        // Matched by name and kept in the author's order. Parsing would also accept a number or two names in one string,
        // turning a slip of the author into a tag nobody asked for.
        List<PersonalityTag> voiceTags =
        [
            .. declaredNames
                .SelectMany(name => Enum.GetValues<PersonalityTag>().Where(tag => string.Equals(tag.ToString(), name, StringComparison.OrdinalIgnoreCase)))
                .Distinct()
        ];

        // Left to pass, a misspelt tag would be an agent that sounds like Morgana with nobody ever told why.
        if (voiceTags.Count != declaredNames.Count)
        {
            throw new InvalidOperationException(
                $"The prompt '{prompt.ID}' declares the {Constants.PromptProperties.VoiceTags} [{string.Join(", ", declaredNames)}]. "
                + $"A prompt declares different ones among: {string.Join(", ", Enum.GetNames<PersonalityTag>())}.");
        }

        // How the author wants the speaker heard, first the tag that matters most to them.
        return voiceTags;
    }
}