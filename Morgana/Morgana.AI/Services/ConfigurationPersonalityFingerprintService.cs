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
    /// How far each tag moves the delivery from Morgana's own, for the speech services that take numbers and no words.
    /// The steps are small because it is always she who speaks: a wide one would make her sound like somebody else.
    /// </summary>
    private static readonly Dictionary<PersonalityTag, (double Expressiveness, double Pace)> deliveryShifts = new()
    {
        // Morgana's own manner, which the others are measured from.
        [PersonalityTag.Warm] = (0, 0),
        [PersonalityTag.Gentle] = (-0.25, 0),
        [PersonalityTag.Patient] = (0, -0.25),
        [PersonalityTag.Reassuring] = (0, -0.25),
        [PersonalityTag.Calm] = (-0.25, -0.25),
        [PersonalityTag.Unhurried] = (0, -0.5),
        [PersonalityTag.Brisk] = (0, 0.5),
        [PersonalityTag.Lively] = (0.5, 0.25),
        [PersonalityTag.Playful] = (0.5, 0),
        [PersonalityTag.Firm] = (-0.25, 0),
        [PersonalityTag.Formal] = (-0.25, 0),
        [PersonalityTag.Precise] = (0, -0.25),
        [PersonalityTag.Solemn] = (-0.25, -0.5),
        // Heard in the words more than in the delivery: a plain speaker is neither slower nor flatter and a step down would make it Formal.
        [PersonalityTag.DownToEarth] = (0, 0)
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
        // Hers comes first because every agent's is built on it.
        Records.Prompt morganaPrompt = await promptResolverService.ResolveAsync(Constants.Morgana);
        List<PersonalityTag> morganaTags = ReadVoiceTags(morganaPrompt);

        // Her own delivery is the zero that every agent's numbers are told from.
        Dictionary<string, PersonalityFingerprint> fingerprints = new(StringComparer.OrdinalIgnoreCase)
        {
            [Constants.Morgana] = new PersonalityFingerprint(morganaPrompt.Personality ?? string.Empty, morganaTags, 0, 0)
        };

        // The way she already leans, which no agent may pull back.
        double morganaExpressiveness = morganaTags.Sum(tag => deliveryShifts[tag].Expressiveness);
        double morganaPace = morganaTags.Sum(tag => deliveryShifts[tag].Pace);

        // Every installed agent is composed now, so a wrong tag stops the host and never a conversation.
        foreach (Records.Prompt agentPrompt in await agentConfigurationService.GetAgentPromptsAsync())
        {
            // An agent characterises Morgana and never replaces her, so only what it adds to her is weighed.
            List<PersonalityTag> addedTags = [.. ReadVoiceTags(agentPrompt).Except(morganaTags)];

            // A tag pulling against her is left out of the numbers: where the two disagree, Morgana's prevails.
            // Many tags leaning the same way stop at the end of the range that a speech service was promised.
            double expressiveness = Math.Clamp(addedTags.Select(tag => deliveryShifts[tag].Expressiveness).Where(shift => shift * morganaExpressiveness >= 0).Sum(), -1, 1);
            double pace = Math.Clamp(addedTags.Select(tag => deliveryShifts[tag].Pace).Where(shift => shift * morganaPace >= 0).Sum(), -1, 1);

            // Filed under the name the agent signs with, which is all that a message on its way out says of its speaker.
            fingerprints[$"Morgana ({agentPrompt.ID})"] = new PersonalityFingerprint(
                $"{morganaPrompt.Personality}\n{agentPrompt.Personality}".Trim(),
                [.. morganaTags, .. addedTags],
                expressiveness,
                pace);
        }

        // Every speaker that a message of this deployment can be signed by.
        return fingerprints;
    }

    /// <summary>The voice tags that a prompt declares, none when it leaves its speaker to sound like Morgana.</summary>
    private static List<PersonalityTag> ReadVoiceTags(Records.Prompt prompt)
    {
        // Leaving the property out is a choice: the agent is heard in Morgana's manner alone.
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

        // What the author added to the speaker, first the tag that matters most to them.
        return voiceTags;
    }
}