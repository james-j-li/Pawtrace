// The browser side of docs/agent-framework.md, compiled and tested here so the guide's code is real.
// A ChatResponder that talks AG-UI to an agent server (Microsoft Agent Framework's MapAGUIServer):
// it POSTs the conversation, reads the server-sent events and turns them into ChatUpdates. Hand-written
// on purpose: a ready-made adapter (Pawtrace.AgUi) is on the roadmap and will replace it. The event
// shapes follow the AG-UI docs (docs.ag-ui.com) and Agent Framework's human-in-the-loop page; check
// them against the versions you run.
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using BlaizioNw.Ui;

namespace Pawtrace.Guide;

public static class AgUiResponder
{
    /// <summary>A responder for <c>new ChatSession(...)</c> that runs the agent at <paramref name="endpoint"/>.</summary>
    public static ChatResponder Create(HttpClient http, string endpoint) =>
        (request, ct) => Run(http, endpoint, request, ct);

    private static async IAsyncEnumerable<ChatUpdate> Run(HttpClient http, string endpoint, ChatRequest request,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var threadId = "thread-" + Guid.NewGuid().ToString("N");
        var input = new AgUiInput
        {
            ThreadId = threadId,
            RunId = "run-" + Guid.NewGuid().ToString("N"),
            Messages = request.Messages
                .Where(m => m.Role is ChatRole.User or ChatRole.Assistant)
                .Select(m => new AgUiMessage { Id = m.Id, Role = m.Role == ChatRole.User ? "user" : "assistant", Content = m.Content })
                .ToList(),
        };

        // One POST per leg: the server ends a leg with an interrupt when a tool needs approval; the
        // answer goes back as a "resume" and the run goes on in a new leg.
        while (true)
        {
            AgUiInterrupt? interrupt = null;
            await foreach (var e in Post(http, endpoint, input, ct))
            {
                switch (e.Type)
                {
                    case "TEXT_MESSAGE_CONTENT":
                        yield return e.Delta ?? "";
                        break;
                    case "TOOL_CALL_START":
                        yield return ChatUpdate.ToolStarted(e.ToolCallId!, e.ToolCallName ?? "tool");
                        break;
                    case "TOOL_CALL_ARGS":
                        yield return ChatUpdate.ToolArgs(e.ToolCallId!, e.Delta ?? "");
                        break;
                    case "TOOL_CALL_RESULT":
                        yield return ChatUpdate.ToolEnded(e.ToolCallId!, e.Content);
                        break;
                    case "STEP_STARTED":
                        yield return ChatUpdate.StepStarted(e.StepName!, ChatRunStepKind.Custom, e.StepName!);
                        break;
                    case "STEP_FINISHED":
                        yield return ChatUpdate.StepEnded(e.StepName!);
                        break;
                    case "RUN_ERROR":
                        throw new InvalidOperationException(e.Message ?? "The agent failed.");
                    case "RUN_FINISHED":
                        interrupt = e.Outcome?.Interrupts?.FirstOrDefault();
                        break;
                }
            }

            if (interrupt is null)
            {
                yield break;
            }

            // The tool's name in the detail lets the flow put the approval on that tool's node.
            var tool = interrupt.Metadata?.AgentFramework?.FunctionCall?.Name;
            yield return ChatUpdate.ApprovalAsked(interrupt.Id, interrupt.Message ?? "Approve this tool call?", tool);
            var approved = await request.WaitForApprovalAsync(interrupt.Id, ct);
            input = new AgUiInput
            {
                ThreadId = threadId,
                RunId = "run-" + Guid.NewGuid().ToString("N"),
                Resume = [new AgUiResume { InterruptId = interrupt.Id, Status = "resolved", Payload = new AgUiAnswer { Accepted = approved } }],
            };
        }
    }

    // POSTs the input and yields the events of the server-sent stream ("data: {...}" lines, a blank line
    // ends an event; ": keepalive" comments are skipped).
    private static async IAsyncEnumerable<AgUiEvent> Post(HttpClient http, string endpoint, AgUiInput input,
        [EnumeratorCancellation] CancellationToken ct)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = JsonContent.Create(input, AgUiJson.Default.AgUiInput),
        };
        message.Headers.Accept.ParseAdd("text/event-stream");
        using var response = await http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();

        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(ct));
        var data = new StringBuilder();
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            if (line.StartsWith("data:", StringComparison.Ordinal))
            {
                data.Append(line.AsSpan(5).TrimStart());
            }
            else if (line.Length == 0 && data.Length > 0)
            {
                var e = JsonSerializer.Deserialize(data.ToString(), AgUiJson.Default.AgUiEvent);
                data.Clear();
                if (e is not null)
                {
                    yield return e;
                }
            }
        }
    }
}

// The AG-UI shapes this responder reads and writes (a subset), serialized by source generation: no
// reflection, as NetWasm compiles ahead of time.
public sealed class AgUiInput
{
    public string ThreadId { get; set; } = "";
    public string? RunId { get; set; }
    public List<AgUiMessage> Messages { get; set; } = [];
    public List<JsonElement> Tools { get; set; } = [];
    public List<JsonElement> Context { get; set; } = [];
    public List<AgUiResume>? Resume { get; set; }
}

public sealed class AgUiMessage
{
    public string Id { get; set; } = "";
    public string Role { get; set; } = "user";
    public string Content { get; set; } = "";
}

public sealed class AgUiResume
{
    public string InterruptId { get; set; } = "";
    public string Status { get; set; } = "resolved";
    public AgUiAnswer? Payload { get; set; }
}

public sealed class AgUiAnswer
{
    public bool Accepted { get; set; }
}

public sealed class AgUiEvent
{
    public string Type { get; set; } = "";
    public string? Delta { get; set; }
    public string? ToolCallId { get; set; }
    public string? ToolCallName { get; set; }
    public string? Content { get; set; }
    public string? StepName { get; set; }
    public string? Message { get; set; }
    public AgUiOutcome? Outcome { get; set; }
}

public sealed class AgUiOutcome
{
    public string? Type { get; set; }
    public List<AgUiInterrupt>? Interrupts { get; set; }
}

public sealed class AgUiInterrupt
{
    public string Id { get; set; } = "";
    public string? Message { get; set; }
    public string? ToolCallId { get; set; }
    public AgUiMetadata? Metadata { get; set; }
}

public sealed class AgUiMetadata
{
    [JsonPropertyName("agent_framework")]
    public AgUiFrameworkRequest? AgentFramework { get; set; }
}

public sealed class AgUiFrameworkRequest
{
    [JsonPropertyName("function_call")]
    public AgUiFunctionCall? FunctionCall { get; set; }
}

public sealed class AgUiFunctionCall
{
    public string? Name { get; set; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(AgUiInput))]
[JsonSerializable(typeof(AgUiEvent))]
public sealed partial class AgUiJson : JsonSerializerContext;
