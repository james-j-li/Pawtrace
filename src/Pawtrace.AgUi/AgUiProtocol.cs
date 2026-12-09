// The AG-UI shapes Pawtrace.AgUi reads and writes: a subset of the protocol (docs.ag-ui.com, version
// 1.0), checked against what Microsoft Agent Framework's MapAGUIServer really sends (the integration
// tests in tests/Pawtrace.AgUi.Tests). One flat event class holds the fields of every event type it
// reads; unknown event types and fields are ignored. Serialized by source generation: no reflection.
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pawtrace.AgUi;

/// <summary>The event type names (the "type" field) that Pawtrace.AgUi acts on.</summary>
public static class AgUiEventTypes
{
    public const string RunStarted = "RUN_STARTED";
    public const string RunFinished = "RUN_FINISHED";
    public const string RunError = "RUN_ERROR";
    public const string StepStarted = "STEP_STARTED";
    public const string StepFinished = "STEP_FINISHED";
    public const string TextMessageStart = "TEXT_MESSAGE_START";
    public const string TextMessageContent = "TEXT_MESSAGE_CONTENT";
    public const string TextMessageEnd = "TEXT_MESSAGE_END";
    public const string TextMessageChunk = "TEXT_MESSAGE_CHUNK";
    public const string ToolCallStart = "TOOL_CALL_START";
    public const string ToolCallArgs = "TOOL_CALL_ARGS";
    public const string ToolCallEnd = "TOOL_CALL_END";
    public const string ToolCallChunk = "TOOL_CALL_CHUNK";
    public const string ToolCallResult = "TOOL_CALL_RESULT";
    public const string ReasoningMessageContent = "REASONING_MESSAGE_CONTENT";
    public const string ReasoningMessageChunk = "REASONING_MESSAGE_CHUNK";
    public const string SubagentStarted = "SUBAGENT_STARTED";
    public const string SubagentFinished = "SUBAGENT_FINISHED";
    public const string SubagentError = "SUBAGENT_ERROR";
    public const string Custom = "CUSTOM";

    /// <summary>Before AG-UI 1.0: the model's reasoning. Read as <see cref="ReasoningMessageContent"/>.</summary>
    public const string ThinkingTextMessageContent = "THINKING_TEXT_MESSAGE_CONTENT";
}

/// <summary>One AG-UI event, as read from the stream: every field Pawtrace.AgUi uses, null when absent.</summary>
public sealed class AgUiEvent
{
    public string Type { get; set; } = "";

    public string? ThreadId { get; set; }

    public string? RunId { get; set; }

    public string? MessageId { get; set; }

    public string? Role { get; set; }

    public string? Delta { get; set; }

    public string? ToolCallId { get; set; }

    public string? ToolCallName { get; set; }

    /// <summary>A tool result: a string, or (rarely) structured content.</summary>
    public JsonElement? Content { get; set; }

    public string? StepName { get; set; }

    public string? Message { get; set; }

    public string? Code { get; set; }

    /// <summary>A CUSTOM event's name, or a sub-agent's.</summary>
    public string? Name { get; set; }

    /// <summary>A CUSTOM event's value.</summary>
    public JsonElement? Value { get; set; }

    public string? SubagentRunId { get; set; }

    public string? ParentToolCallId { get; set; }

    public AgUiOutcome? Outcome { get; set; }

    /// <summary>Token usage on RUN_FINISHED and RUN_ERROR (AG-UI 1.0), one entry per model.</summary>
    public List<AgUiTokenUsage>? Usage { get; set; }
}

public sealed class AgUiOutcome
{
    /// <summary>"success", "interrupt" or "cancelled".</summary>
    public string? Type { get; set; }

    public List<AgUiInterrupt>? Interrupts { get; set; }
}

/// <summary>A run ended waiting for the person: a tool call to approve, or input to give.</summary>
public sealed class AgUiInterrupt
{
    public string Id { get; set; } = "";

    /// <summary>"tool_call", "input_required" or "confirmation".</summary>
    public string? Reason { get; set; }

    public string? Message { get; set; }

    public string? ToolCallId { get; set; }

    public JsonElement? Metadata { get; set; }
}

public sealed class AgUiTokenUsage
{
    public string? Model { get; set; }

    public long? InputTokens { get; set; }

    public long? OutputTokens { get; set; }

    public long? CachedInputTokens { get; set; }
}

// What the client sends: RunAgentInput.
internal sealed class AgUiInput
{
    public string ThreadId { get; set; } = "";

    public string RunId { get; set; } = "";

    public string? ParentRunId { get; set; }

    public JsonElement? State { get; set; }

    public List<AgUiMessage> Messages { get; set; } = new();

    public List<JsonElement> Tools { get; set; } = new();

    public List<JsonElement> Context { get; set; } = new();

    public JsonElement? ForwardedProps { get; set; }

    public List<AgUiResume>? Resume { get; set; }
}

internal sealed class AgUiMessage
{
    public string Id { get; set; } = "";

    public string Role { get; set; } = "user";

    public string? Content { get; set; }

    public List<AgUiToolCall>? ToolCalls { get; set; }

    public string? ToolCallId { get; set; }
}

internal sealed class AgUiToolCall
{
    public string Id { get; set; } = "";

    public string Type { get; set; } = "function";

    public AgUiFunctionCall Function { get; set; } = new();
}

internal sealed class AgUiFunctionCall
{
    public string Name { get; set; } = "";

    public string Arguments { get; set; } = "";
}

internal sealed class AgUiResume
{
    public string InterruptId { get; set; } = "";

    /// <summary>"resolved", or "cancelled" (no payload).</summary>
    public string Status { get; set; } = "resolved";

    public AgUiApprovalPayload? Payload { get; set; }
}

// The answer to an approval. Agent Framework (.NET) reads "approved" and the tool call it answers;
// its Python host and the AG-UI docs' example read "accepted": both are sent.
internal sealed class AgUiApprovalPayload
{
    public bool Approved { get; set; }

    public bool Accepted { get; set; }

    public AgUiApprovedCall? ToolCall { get; set; }
}

internal sealed class AgUiApprovedCall
{
    public string CallId { get; set; } = "";

    public string Name { get; set; } = "";

    public JsonElement? Arguments { get; set; }
}

// The two Pawtrace conventions carried as CUSTOM events (see PawtraceEvents).
internal sealed class PawtraceUsageValue
{
    public string? Model { get; set; }

    public long? InputTokens { get; set; }

    public long? OutputTokens { get; set; }

    public long? CachedInputTokens { get; set; }
}

internal sealed class PawtraceGuardrailValue
{
    public string? Id { get; set; }

    public string? Name { get; set; }

    public string? Stage { get; set; }

    public string? Phase { get; set; }

    public bool? Passed { get; set; }

    public string? Detail { get; set; }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    NumberHandling = JsonNumberHandling.AllowReadingFromString)]
[JsonSerializable(typeof(AgUiEvent))]
[JsonSerializable(typeof(AgUiInput))]
[JsonSerializable(typeof(PawtraceUsageValue))]
[JsonSerializable(typeof(PawtraceGuardrailValue))]
[JsonSerializable(typeof(string))]
internal sealed partial class AgUiJson : JsonSerializerContext;
