using PromptHarness.Infrastructure.Engine;
using PromptHarness.Infrastructure.Wiring;
using Xunit;

namespace PromptHarness.Tests;

/// <summary>
/// The presentation of an agent with more tools than are shown as buttons, which is told in words. The agents of the shipped domain, all within the limit, present themselves in <see cref="BehaviourTests"/>.
/// It needs Harness__ManyToolsAgent=true in an invocation of its own, since the agent it loads would weigh on the classifier of every other group.
/// </summary>
public sealed class PresentationTests
{
    /// <summary>The live host, shared with every other test class in the assembly.</summary>
    private readonly MorganaHostFixture fixture;

    /// <summary>Receives the assembly's one live host, read for its knob and driven through its runner.</summary>
    public PresentationTests(MorganaHostFixture fixture) => this.fixture = fixture;

    [Theory]
    [InlineData("presentation-many-tools-told-in-words")]
    public async Task Presentation_scenario_holds(string scenarioId)
    {
        // Without the knob no welcome button leads to the agent of many tools and there is nothing to measure.
        Assert.SkipWhen(!fixture.Options.ManyToolsAgent,
            "This group needs the agent of many tools: Harness__ManyToolsAgent=true.");

        // The scenario's own runs and minPasses decide the threshold, 5/4 as for every visible behaviour.
        ScenarioOutcome outcome = await fixture.Runner.RunAsync(scenarioId);

        // The full per-run transcript is the assertion message when the threshold was missed.
        Assert.True(outcome.Passed, outcome.Report());
    }
}