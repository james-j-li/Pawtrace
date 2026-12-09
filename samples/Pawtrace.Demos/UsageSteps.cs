// The steps of a made-up run, made when it is opened: the agent's guardrails, its model calls and tools
// (named as in its blueprint, so the flow lights up), timed to fill the run's duration, ending the way
// the run ended (an error, a stop, a block). The same run always gets the same steps.
using BlaizioNw.Ui;
using Pawtrace.Usage;

namespace Pawtrace.Demos;

internal static class UsageSteps
{
    private static readonly string[] SupportTools = ["lookup_customer", "query_orders", "track_shipment", "search_help_center"];

    private static readonly string[] AnalystTools = ["describe_dataset", "show_chart", "show_table", "show_stats"];

    public static IReadOnlyList<ChatRunStepRecord> For(ChatRunRecord run)
    {
        var support = run.Agent == SupportAgent.Blueprint.Name;
        var seed = 17;
        foreach (var c in run.Id)
        {
            seed = seed * 31 + c;
        }

        var rng = new Random(seed);
        var steps = new List<ChatRunStepRecord>();
        var total = Math.Max(400, run.DurationMs);
        var at = 0.0;

        ChatRunStepRecord Step(string id, ChatRunStepKind kind, string name, double ms, string? input, string? output, long? inTok = null, long? outTok = null,
            ChatRunStepStatus status = ChatRunStepStatus.Done, FlowStepOutcome outcome = FlowStepOutcome.Ran)
        {
            var step = new ChatRunStepRecord
            {
                Id = id, Kind = kind, Name = name, StartMs = Math.Round(at), DurationMs = Math.Round(ms), Status = status, Outcome = outcome,
                Input = input, Output = output, InputTokens = inTok, OutputTokens = outTok,
            };
            at += ms;
            steps.Add(step);
            return step;
        }

        var prompt = run.Title ?? "";
        if (support)
        {
            Step("pii", ChatRunStepKind.Custom, "PII filter", total * 0.04, prompt, "Nothing to mask.");
            if (run.Outcome == RunRecordOutcome.Blocked)
            {
                Step("inject", ChatRunStepKind.Custom, "Prompt-injection check", total * 0.9, prompt,
                    "Blocked: the message asks the agent to ignore its instructions.", status: ChatRunStepStatus.Error);
                return steps;
            }

            Step("inject", ChatRunStepKind.Custom, "Prompt-injection check", total * 0.04, prompt, "No instructions found in the message.");
        }

        // The model calls share the run's tokens; the tools sit between them.
        var main = run.Models.Count > 0 ? run.Models[0] : new ChatModelUsage { Model = run.Model ?? "model" };
        var tools = support ? SupportTools : AnalystTools;
        var left = total - at - (support ? total * 0.05 : 0);
        var toolMs = left * 0.45 / Math.Max(1, run.ToolCalls);
        var modelMs = left * 0.55 / 2;
        var failAt = run.Outcome is RunRecordOutcome.Error or RunRecordOutcome.Stopped ? Math.Max(0, run.ToolCalls - 1) : -1;
        var input = main.InputTokens + main.CachedInputTokens;

        Step("m1", ChatRunStepKind.Model, main.Model, modelMs * 0.8, prompt, "Call the tools that answer it.", input / 2, main.OutputTokens / 3);
        for (var i = 0; i < run.ToolCalls; i++)
        {
            var name = tools[rng.Next(tools.Length)];
            var id = "c" + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (i == failAt && run.Outcome == RunRecordOutcome.Stopped)
            {
                Step(id, ChatRunStepKind.Tool, name, total - at, "{}", null, status: ChatRunStepStatus.Error, outcome: FlowStepOutcome.Stopped);
                return steps;
            }

            if (i == failAt && run.Error is { } error && !error.StartsWith("The model", StringComparison.Ordinal) && !error.StartsWith("Rate", StringComparison.Ordinal))
            {
                Step(id, ChatRunStepKind.Tool, name, total - at, "{}", error, status: ChatRunStepStatus.Error);
                return steps;
            }

            Step(id, ChatRunStepKind.Tool, name, toolMs * (0.6 + 0.8 * rng.NextDouble()), "{\"query\": \"" + prompt.Replace("\"", "'") + "\"}", "{\"ok\": true}");
        }

        // A billing hand-off on the small model.
        if (run.Models.Count > 1)
        {
            var sub = run.Models[1];
            var start = at;
            Step("a1", ChatRunStepKind.Agent, "Billing specialist", 0, prompt, null);
            Step("s1", ChatRunStepKind.Model, sub.Model, modelMs * 0.4, prompt, "Refund the full amount.", sub.InputTokens, sub.OutputTokens);
            steps[steps.Count - 2] = steps[steps.Count - 2] with { DurationMs = Math.Round(at - start), Output = "Refund the full amount." };
            steps[steps.Count - 1] = steps[steps.Count - 1] with { ParentId = "a1" };
        }

        if (run.Outcome == RunRecordOutcome.Error)
        {
            Step("m2", ChatRunStepKind.Model, main.Model, Math.Max(10, total - at), "Tool results.", run.Error, input - input / 2, main.OutputTokens - main.OutputTokens / 3, ChatRunStepStatus.Error);
            return steps;
        }

        Step("m2", ChatRunStepKind.Model, main.Model, modelMs, "Tool results.", "The answer.", input - input / 2, main.OutputTokens - main.OutputTokens / 3);
        if (support)
        {
            Step("policy", ChatRunStepKind.Custom, "Policy and tone check", Math.Max(10, total - at), "The answer.", "Passed.");
        }

        return steps;
    }
}
