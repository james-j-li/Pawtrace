// The two Pawtrace conventions carried as AG-UI CUSTOM events (AG-UI has a standard place for neither
// a guardrail check nor per-model-call usage):
//
//   pawtrace.usage      {"model": "gpt-4o-mini", "inputTokens": 1240, "outputTokens": 96, "cachedInputTokens": 0}
//   pawtrace.guardrail  {"id": "g1", "name": "PII filter", "stage": "input", "phase": "start", "detail": "the checked text"}
//                       {"id": "g1", "name": "PII filter", "stage": "input", "phase": "end", "passed": true, "detail": "Nothing to mask."}
//
// Inside the agent they travel as PawtraceEventContent, an AIContent that the AG-UI stream options
// turn into a CUSTOM event. docs/agent-framework.md documents the shapes; Pawtrace.AgUi reads them.
using System.Text.Json;
using System.Text.Json.Nodes;
using AGUI.Abstractions;
using AGUI.Server;
using Microsoft.Extensions.AI;

namespace Pawtrace.Sample.Server;

/// <summary>A Pawtrace custom event inside the agent's stream: its name and its JSON value.</summary>
public sealed class PawtraceEventContent(string name, JsonObject value) : AIContent
{
    public const string Usage = "pawtrace.usage";
    public const string Guardrail = "pawtrace.guardrail";

    public string Name { get; } = name;

    public JsonObject Value { get; } = value;

    public static PawtraceEventContent ForUsage(string? model, long? inputTokens, long? outputTokens, long? cachedInputTokens) =>
        new(Usage, new JsonObject
        {
            ["model"] = model,
            ["inputTokens"] = inputTokens,
            ["outputTokens"] = outputTokens,
            ["cachedInputTokens"] = cachedInputTokens,
        });

    public static PawtraceEventContent GuardrailStarted(string id, string name, string stage, string? detail) =>
        new(Guardrail, new JsonObject { ["id"] = id, ["name"] = name, ["stage"] = stage, ["phase"] = "start", ["detail"] = detail });

    public static PawtraceEventContent GuardrailEnded(string id, string name, string stage, bool passed, string? detail) =>
        new(Guardrail, new JsonObject { ["id"] = id, ["name"] = name, ["stage"] = stage, ["phase"] = "end", ["passed"] = passed, ["detail"] = detail });

    /// <summary>Teaches the AG-UI stream to write these contents as CUSTOM events.</summary>
    public static AGUIStreamOptions Register(AGUIStreamOptions options) =>
        options.MapContent(content => content is PawtraceEventContent e
            ? [new CustomEvent { Name = e.Name, Value = JsonSerializer.SerializeToElement(e.Value) }]
            : []);
}
