using BlaizioNw.Ui;

namespace Pawtrace.Tests;

/// <summary>A support agent like the demo's, and a way to write runs as offsets from a start.</summary>
internal static class Samples
{
    public static readonly DateTimeOffset T0 = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    public static DateTimeOffset At(double seconds) => T0.AddSeconds(seconds);

    public static AgentBlueprint Support() => new("Support agent")
    {
        Description = "Answers order and billing questions.",
        Model = "demo-model",
        Instructions = "You are a support agent.\nBe brief.",
        Tools =
        [
            new AgentTool("lookup_customer", "Finds the customer."),
            new AgentTool("query_orders", "Lists orders.") { ParametersJson = "{\"type\":\"object\"}" },
            new AgentTool("track_shipment", "Tracks a parcel."),
            new AgentTool("search_kb", "Searches the help centre."),
            new AgentTool("issue_refund", "Refunds an order.") { RequiresApproval = true },
        ],
        Guardrails =
        [
            new AgentGuardrail("PII filter", GuardrailStage.Input, "Masks card numbers."),
            new AgentGuardrail("Prompt-injection check", GuardrailStage.Input, "Blocks instructions hidden in the message."),
            new AgentGuardrail("Policy and tone check", GuardrailStage.Output, "Checks the reply."),
        ],
        SubAgents =
        [
            new AgentBlueprint("Billing specialist")
            {
                Description = "Invoices and refunds.",
                Tools = [new AgentTool("get_invoice", "Fetches an invoice."), new AgentTool("calculate_refund", "Works out the refund.")],
            },
        ],
        DataSources = [new AgentDataSource("Help centre", "Articles.")],
    };

    public static FlowStep Step(string id, ChatRunStepKind kind, string name, double start, double? end = null,
        ChatRunStepStatus? status = null, string? parent = null, string? input = null, string? output = null, long? inTokens = null, long? outTokens = null) =>
        new(id, parent, kind, name, At(start), end is { } e ? At(e) : null,
            status ?? (end is null ? ChatRunStepStatus.Running : ChatRunStepStatus.Done), input, output, inTokens, outTokens);

    /// <summary>The demo's run (a): checks, model, tools, an approval, a hand-off, the output check.</summary>
    public static FlowRun FullRun(bool ended = true) => new(T0,
    [
        Step("g1", ChatRunStepKind.Custom, "PII filter", 0.0, 0.3, output: "No personal data"),
        Step("g2", ChatRunStepKind.Custom, "Prompt-injection check", 0.3, 0.6),
        Step("m1", ChatRunStepKind.Model, "demo-model", 0.6, 1.2, inTokens: 900, outTokens: 60),
        Step("t1", ChatRunStepKind.Tool, "lookup_customer", 1.2, 1.6, output: "{\"id\": 42}"),
        Step("t2", ChatRunStepKind.Tool, "query_orders", 1.6, 2.2, output: "2 orders\nmore"),
        Step("a1", ChatRunStepKind.Agent, "Billing specialist", 2.2, 3.4),
        Step("s1", ChatRunStepKind.Tool, "get_invoice", 2.3, 2.7, parent: "a1"),
        Step("s2", ChatRunStepKind.Model, "demo-model", 2.7, 3.0, parent: "a1", inTokens: 300, outTokens: 40),
        Step("s3", ChatRunStepKind.Tool, "calculate_refund", 3.0, 3.3, parent: "a1"),
        Step("ap", ChatRunStepKind.Approval, "Refund $42.00 to the card ending 4242?", 3.4, 4.4, output: "Approved"),
        Step("t3", ChatRunStepKind.Tool, "issue_refund", 4.4, 4.8, output: "Refunded"),
        Step("m2", ChatRunStepKind.Model, "demo-model", 4.8, 5.2, inTokens: 1200, outTokens: 140),
        Step("g3", ChatRunStepKind.Custom, "Policy and tone check", 5.2, 5.4),
    ], ended ? At(5.6) : null, FirstTextAt: At(5.0));
}
