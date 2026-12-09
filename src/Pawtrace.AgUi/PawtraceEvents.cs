namespace Pawtrace.AgUi;

/// <summary>
/// The two Pawtrace conventions carried as AG-UI CUSTOM events (AG-UI has no standard event for a
/// guardrail check, nor for the usage of each model call). A server that sends them gets the usage on
/// the reply and the guardrails lit in the flow view; docs/agent-framework.md has the shapes.
/// </summary>
public static class PawtraceEvents
{
    /// <summary>
    /// One model call's tokens: <c>{"model": "gpt-4o-mini", "inputTokens": 1240, "outputTokens": 96,
    /// "cachedInputTokens": 0}</c>. Becomes a finished Model step (the call is counted on the agent's
    /// node) and <c>ChatUpdate.Usage</c>. When a run sends any, the usage
    /// totals on AG-UI's RUN_FINISHED are not counted again.
    /// </summary>
    public const string Usage = "pawtrace.usage";

    /// <summary>
    /// A guardrail check, sent twice: <c>{"id": "g1", "name": "PII filter", "stage": "input", "phase":
    /// "start", "detail": "what is checked"}</c>, then <c>{"id": "g1", "name": "PII filter", "stage":
    /// "input", "phase": "end", "passed": true, "detail": "the outcome"}</c>. Becomes a Custom step named
    /// like the guardrail (an error when <c>passed</c> is false), which lights the guardrail's node.
    /// </summary>
    public const string Guardrail = "pawtrace.guardrail";
}
