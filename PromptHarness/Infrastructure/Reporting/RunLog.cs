using System.Globalization;
using System.Text;
using PromptHarness.Infrastructure.Engine;
using PromptHarness.Infrastructure.Wiring;

namespace PromptHarness.Infrastructure.Reporting;

/// <summary>
/// Persists the transcript, the model calls and the conversation's database of every run beside the scenario's journey, one set of files per run named after its outcome.
/// The journey row says that a scenario went 2/5 and never why, while a paid run's evidence must survive a closed terminal. A run that held is kept too:
/// it shows whether it held for the right reason and it is what a run that did not hold is compared with.
/// </summary>
public static class RunLog
{
    /// <summary>Writes the evidence of every run of the scenario in place of what its previous measurement left.</summary>
    public static void Write(ScenarioOutcome outcome, string phase, string harnessDirectory)
    {
        try
        {
            // A "runs" folder under the journey directory, so the two always sit together wherever HarnessDirectory points.
            string directory = Path.Combine(HarnessWriter.ResolveDirectory(harnessDirectory), "runs");
            System.IO.Directory.CreateDirectory(directory);

            // The earlier measurement goes first: a run that failed then may have held now and both outcomes would sit side by side as current.
            foreach (string earlierFile in System.IO.Directory.GetFiles(directory, $"{outcome.Scenario.Id}.run*"))
                File.Delete(earlierFile);

            foreach (RunOutcome run in outcome.Runs)
            {
                // The transcript opens with the measurement it belongs to, so the file is legible on its own.
                string evidencePath = Path.Combine(directory, outcome.EvidenceName(run));
                File.WriteAllText($"{evidencePath}.log",
                    $"phase: {phase}\n"
                  + $"recorded: {DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}Z\n"
                  + $"{outcome.Verdict()}\n"
                  + "\n"
                  + outcome.Report(run));

                // What the model was handed and answered, beside the transcript: why it acted as it did is
                // read here, never inferred from its words or bought again with another run.
                File.WriteAllText($"{evidencePath}.model.log", ModelReport(outcome, run));
            }

            // The host's storage goes with the invocation, so the conversation of each run is kept here: its agent can be questioned
            // on the session it really had. A calibration case or an aborted start played none. They come last, since a missing one must not cost the reports.
            foreach (RunOutcome run in outcome.Runs.Where(run => run.ConversationDatabase is not null))
                File.Copy(run.ConversationDatabase!, Path.Combine(directory, $"{outcome.EvidenceName(run)}.sqlite"), overwrite: true);
        }
        catch (IOException)
        {
            // A report that cannot be written must never fail a scenario: it records the
            // measurement, it is not part of it.
        }
        catch (UnauthorizedAccessException)
        {
            // A read-only checkout is not a test failure either.
        }
    }

    /// <summary>Renders every model call of a run: instructions, tools, the messages read and the answer.</summary>
    private static string ModelReport(ScenarioOutcome outcome, RunOutcome run)
    {
        // Headed as the transcript beside it, so the two are read as one piece of evidence.
        StringBuilder report = new StringBuilder();
        report.AppendLine(CultureInfo.InvariantCulture, $"=== {outcome.EvidenceName(run)} ===");

        // Instructions and tools repeat on every call of the same caller and alternate between agent,
        // guard and classifier: each distinct text is written once per run and later cited by number.
        List<string> instructionTexts = [];
        List<string> toolTexts = [];

        for (int turnIndex = 0; turnIndex < run.Turns.Count; turnIndex++)
        {
            // Each turn is headed by what the user sent, so its calls are read against it.
            TurnResult turn = run.Turns[turnIndex];
            report.AppendLine();
            report.AppendLine(CultureInfo.InvariantCulture, $"--- turn {turnIndex + 1}: {turn.UserMessage}");

            // The calls Morgana made for the turn, in the order they were made.
            for (int callIndex = 0; callIndex < turn.Calls.Count; callIndex++)
                AppendCall(report, $"[call {callIndex + 1}]", turn.Calls[callIndex], instructionTexts, toolTexts);

            // The judge's calls follow the turn's: what it was shown and what it decided, so a red
            // verdict is read on its own evidence and never bought again with another run. The judge offers no tools.
            for (int callIndex = 0; callIndex < turn.JudgeCalls.Count; callIndex++)
                AppendCall(report, $"[judge call {callIndex + 1}]", turn.JudgeCalls[callIndex], instructionTexts, null);
        }

        // A run that has no turns, such as a calibration case, carries its calls directly:
        // its verdict is read on the guard's own evidence.
        for (int callIndex = 0; callIndex < run.Calls.Count; callIndex++)
            AppendCall(report, $"[call {callIndex + 1}]", run.Calls[callIndex], instructionTexts, toolTexts);

        // The whole model report.
        return report.ToString();
    }

    /// <summary>
    /// Writes one model call under its heading: its usage, its instructions and tools by number once seen, then what it read and answered.
    /// The tool lists are skipped for a caller that offers none, such as the judge, which is handed no list to number them against.
    /// </summary>
    private static void AppendCall(StringBuilder report, string heading, ModelCall call, List<string> instructionTexts, List<string>? toolTexts)
    {
        // The heading carries the call's token usage, the first thing a cost question asks.
        report.AppendLine();
        report.AppendLine(CultureInfo.InvariantCulture, $"{heading} {call.Usage}");

        // The instructions and the tools repeat across a run's calls, so each distinct text is written once.
        AppendNumbered(report, "instructions", call.Instructions, instructionTexts);
        if (toolTexts is not null)
            AppendNumbered(report, "tools", call.ToolDefinitions, toolTexts);

        // What the model was handed and what it answered, which is where why it acted as it did is read.
        report.AppendLine("input:");
        report.AppendLine(call.InputMessages ?? "(none recorded)");
        report.AppendLine("output:");
        report.AppendLine(call.OutputMessages ?? "(none recorded)");
    }

    /// <summary>Writes a repeating text in full the first time it appears in a run, by its number afterwards.</summary>
    private static void AppendNumbered(StringBuilder report, string label, string? text, List<string> seen)
    {
        // A call whose span carried no such text says so, rather than looking like one with an empty text.
        if (text is null)
        {
            report.AppendLine(CultureInfo.InvariantCulture, $"{label}: (none recorded)");
            return;
        }

        // A text already written in this run is cited by its number.
        int number = seen.IndexOf(text) + 1;
        if (number > 0)
        {
            report.AppendLine(CultureInfo.InvariantCulture, $"{label}: as {label} #{number}");
            return;
        }

        // A text met for the first time is numbered and written whole.
        seen.Add(text);
        report.AppendLine(CultureInfo.InvariantCulture, $"{label} #{seen.Count}:");
        report.AppendLine(text);
    }
}