# Using Pawtrace with Microsoft Agent Framework

Pawtrace shows what an agent does: the flow it follows, the tools it calls, the guardrails that pass
or block, and the approvals it asks for. It does not run the agent. This guide connects a Pawtrace
front end to an agent built with [Microsoft Agent Framework](https://learn.microsoft.com/agent-framework/)
(MAF) and served over [AG-UI](https://docs.ag-ui.com). It covers:

- `Pawtrace.AgUi`, the adapter in this repository;
- the server sample, [`samples/Pawtrace.Sample.Server`](../samples/Pawtrace.Sample.Server);
- what Agent Framework really sends.

> **Status.** Pawtrace and Pawtrace.AgUi are an early preview, not on NuGet yet. The Agent Framework
> packages are **prerelease**. Everything below was checked against
> `Microsoft.Agents.AI.Hosting.AGUI.AspNetCore` **1.29.0-preview.261207.1** (AG-UI 1.0, `AGUI.Server`
> 1.0.1). Other versions may differ.

## The picture

Your agent runs on the **server**. The browser runs Pawtrace (C# compiled to WebAssembly with
NetWasm) and only receives a stream of events. Model keys, credentials and tool code stay on the
server.

```mermaid
flowchart LR
    subgraph Server["Your server (ASP.NET Core)"]
        A["AIAgent<br/>instructions, tools, approvals"] --> M["Model<br/>Azure AI Foundry or any IChatClient"]
        A --> T["Your tools"]
        H["MapAGUIServer('/agent')"] --- A
        B["GET /blueprint"] -.- A
    end
    subgraph Browser["Browser (NetWasm, C# in WebAssembly)"]
        R["AgUiResponder<br/>(Pawtrace.AgUi)"] --> S["ChatSession"]
        S --> C["BzChat<br/>the conversation"]
        S --> P["PtAgentDebugger<br/>flow, waterfall, replay"]
    end
    R -- "POST: the conversation" --> H
    H -- "server-sent events" --> R
    P -. "AgUiBlueprint.LoadAsync" .-> B
```

The browser POSTs the conversation and the server answers with server-sent events. Agent Framework
speaks AG-UI out of the box. In the browser, a BlaizioNw `ChatSession` drives the chat through a
`ChatResponder`. `Pawtrace.AgUi` provides that responder: it turns the AG-UI stream into `ChatUpdate`s.
The session records them in the reply's run record (`ChatRun`), and Pawtrace draws that record
against the agent's **blueprint**, which the server describes at `/blueprint`.

## Quick start: the sample, no key needed

```sh
dotnet run --project samples/Pawtrace.Sample.Server     # listens on http://localhost:5179
```

Then open the demo site's flow page with the agent's address, `/flow?agent=http://localhost:5179`. You
can also press **Connect to your agent** above the flow. The badge reads `Live: localhost:5179`.

With no configuration the sample runs a **scripted model**, a deterministic `IChatClient`. Everything
else is real Agent Framework: tool invocation, approvals, the sub-agent, middleware and the AG-UI
stream. To use Azure AI Foundry, Azure OpenAI or OpenAI instead, see the
[sample's README](../samples/Pawtrace.Sample.Server/README.md).

## The browser: Pawtrace.AgUi

```csharp
using Pawtrace.AgUi;

var http = new HttpClient();
AgentBlueprint blueprint = await AgUiBlueprint.LoadAsync(http, "https://your-agent.example/blueprint");
var session = new ChatSession(AgUiResponder.Create(http, "https://your-agent.example/agent",
    new AgUiOptions { Blueprint = blueprint }));

new PtAgentWorkspace
{
    Blueprint = blueprint,
    Session = session,
    Chat = new Slot(() => new BzChat { Session = session, UsageDetail = ChatUsageDetail.Full }.Render()),
    Debugger = new Slot(() => new PtAgentDebugger { Blueprint = blueprint, Session = session }.Render()),
}
```

The public API:

| Member | What it does |
| --- | --- |
| `AgUiResponder.Create(HttpClient http, string endpoint, AgUiOptions? options = null)` | A `ChatResponder` for a `ChatSession`. |
| `AgUiBlueprint.LoadAsync(HttpClient http, string url, CancellationToken ct = default)` | Loads an `AgentBlueprint` from its JSON. |
| `AgUiOptions.ThreadId` | A fixed thread id. Without one, a new id is made per conversation, and again after **New chat**. |
| `AgUiOptions.Headers`, `AgUiOptions.AccessToken` | Extra request headers. The token, when set, is sent as `Authorization: Bearer`. |
| `AgUiOptions.State`, `AgUiOptions.ForwardedProps` | Sent as `RunAgentInput.state` and `forwardedProps`. |
| `AgUiOptions.SendHistory` (default `true`) | Sends the whole conversation, tool calls and results included. Needed by `MapAGUIServer` without a session store (see below). |
| `AgUiOptions.Blueprint` | Tools marked `RequiresApproval` are shown only once their approval is answered. |
| `AgUiOptions.IsToolError` (default: starts with `Error:`) | Decides when a tool result is an error. |
| `AgUiOptions.CustomEvent` | Your own CUSTOM events, as `ChatUpdate`s. |
| `PawtraceEvents.Usage`, `PawtraceEvents.Guardrail` | The two custom event names (below). |
| `AgUiConnectionException` | The agent can't be reached (`Endpoint`), or answered an HTTP error (`StatusCode`). The message says what to check, including CORS. |
| `AgUiRunException` | The agent sent `RUN_ERROR` (`Message`, `Code`). |

Pawtrace.AgUi uses its own small AG-UI reader. JSON goes through a source-generated `System.Text.Json`
context, with no reflection. Microsoft's `AGUI.Client` package does not compile under NetWasm; see
[agui-client-spike.md](agui-client-spike.md). The browser's `HttpClient` under NetWasm streams the
response, so the reply arrives live.

## The server

The sample's `SampleServer.cs` is the reference. In short:

```csharp
builder.Services.AddAGUIServer();
// Every AG-UI event also carries the update it came from (rawEvent): a custom AIContent must be known
// to the HTTP JSON options, or the run ends with RUN_ERROR "StreamingError".
builder.Services.ConfigureHttpJsonOptions(o =>
    AIJsonUtilities.AddAIContentType(o.SerializerOptions, typeof(PawtraceEventContent), "pawtraceEvent"));
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins("https://your-pawtrace-site.example").AllowAnyHeader().WithMethods("GET", "POST")));

AIAgent agent = chatClient.AsAIAgent(new ChatClientAgentOptions
{
    Name = "Support agent",                 // required by MapAGUIServer
    ChatOptions = new() { Instructions = "...", Tools = [lookupCustomer, new ApprovalRequiredAIFunction(issueRefund), billing.AsAIFunction(...)] },
    DisableApprovalResponseBinding = true,  // needed for stateless resumes, see below
});

app.UseCors();
app.MapGet("/blueprint", () => Results.Text(blueprint.ToJson(), "application/json"));
// MapAGUIServer reads AGUIStreamOptions from the endpoint's metadata (or IOptions<AGUIStreamOptions>),
// not from a DI singleton: this is how the custom contents become CUSTOM events.
app.MapAGUIServer("/agent", agent).WithMetadata(PawtraceEventContent.Register(new AGUIStreamOptions()));
```

Guardrails are Agent Framework **run middleware** (`agent.AsBuilder().Use(...)`); see the sample's
`Guardrails.cs`. They check the person's message before the model sees it. They also hold the reply's
text back until the output check passes. Each check is reported as a `pawtrace.guardrail` event. The
same middleware forwards each model call's `UsageContent` as `pawtrace.usage`.

## The blueprint as JSON

`AgentBlueprint.ToJson()` and `AgentBlueprint.FromJson(json)` live in the `Pawtrace` package. Serve the
blueprint from the server, built from the same `AIFunction`s as the agent, so the names never drift.
The sample's `Blueprints.cs` builds it this way, taking `RequiresApproval` and the parameter schema
from the functions.

```json
{
  "format": "pawtrace.blueprint",
  "version": 1,
  "agent": {
    "name": "Support agent",
    "description": "Answers customers about orders, deliveries and refunds.",
    "model": "gpt-4o-mini",
    "instructions": "You are the support agent of ...",
    "tools": [
      { "name": "lookup_customer", "description": "Finds the customer.",
        "parameters": { "type": "object", "properties": { "account_id": { "type": "string" } }, "required": ["account_id"] } },
      { "name": "issue_refund", "description": "Refunds an order.", "requiresApproval": true }
    ],
    "guardrails": [
      { "name": "PII filter", "stage": "input", "description": "Masks card numbers before the model sees them." },
      { "name": "Policy and tone check", "stage": "output", "description": "Checks the reply." }
    ],
    "subAgents": [
      { "name": "Billing specialist", "toolName": "billing_specialist", "description": "Invoices and refund amounts.",
        "tools": [ { "name": "get_invoice", "description": "Finds an order's invoice." } ] }
    ],
    "dataSources": [ { "name": "Orders", "description": "The shop's orders." } ]
  }
}
```

- `format` must be `pawtrace.blueprint`. A `version` above 1 is refused. `agent.name` is required.
- `stage` is `input`, `output` or `tool`.
- `parameters` is a JSON Schema object.
- Unknown fields are ignored, and empty or null fields are left out.
- `toolName` is the name the parent agent calls a sub-agent by (`AIAgent.AsAIFunction`). A tool step
  with that name lights the sub-agent's node.

## The two Pawtrace custom events

AG-UI has no standard event for a guardrail check, nor for the usage of each model call. Pawtrace
reads two `CUSTOM` events:

```jsonc
// One model call's tokens. Becomes a finished Model step (it counts the call on the agent's node)
// and ChatUpdate.Usage. When a run sends any, RUN_FINISHED's usage is not counted again.
{"type": "CUSTOM", "name": "pawtrace.usage",
 "value": {"model": "gpt-4o-mini", "inputTokens": 1240, "outputTokens": 96, "cachedInputTokens": 0}}

// A guardrail check, sent at its start and its end. Becomes a Custom step named like the guardrail,
// which lights its node. "passed": false makes it an error (the node says "blocked").
{"type": "CUSTOM", "name": "pawtrace.guardrail",
 "value": {"id": "g1", "name": "PII filter", "stage": "input", "phase": "start", "detail": "the checked text"}}
{"type": "CUSTOM", "name": "pawtrace.guardrail",
 "value": {"id": "g1", "name": "PII filter", "stage": "input", "phase": "end", "passed": true, "detail": "Nothing to mask."}}
```

Numbers may also arrive as strings. Values that can't be read are skipped. Other `CUSTOM` events go
to `AgUiOptions.CustomEvent`.

## How the events map

| AG-UI event (from Agent Framework) | In Pawtrace |
| --- | --- |
| `TEXT_MESSAGE_START` / `CONTENT` / `END`, `TEXT_MESSAGE_CHUNK` | The reply's text. |
| `TOOL_CALL_START`, `TOOL_CALL_ARGS`, `TOOL_CALL_END`, `TOOL_CALL_CHUNK` | A tool call (`ToolStarted`, `ToolArgs`), on the node of that name. |
| `TOOL_CALL_RESULT` | The call ends (`ToolEnded`). A result starting with `Error:` is an error. |
| `RUN_FINISHED` with `outcome.type: "interrupt"` | One approval per interrupt (`ApprovalAsked`). The answer resumes the run. |
| `RUN_FINISHED.usage` | Token usage, unless `pawtrace.usage` was sent. |
| `RUN_ERROR` | `AgUiRunException`: the reply shows the error, and the flow says "Failed". |
| `STEP_STARTED` / `STEP_FINISHED` | A Custom step: a guardrail's node when the name matches, otherwise "Other steps". |
| `SUBAGENT_STARTED` / `FINISHED` / `ERROR` | An Agent step. Steps carrying its `subagentRunId` nest inside it. |
| `REASONING_*` (and the older `THINKING_*`) content | `ChatUpdate.Thinking`. |
| `CUSTOM` `pawtrace.usage` / `pawtrace.guardrail` | Above. |
| Stop pressed | The request is cancelled, and the flow says "Stopped". |

Steps map onto the blueprint by kind and name. **Use the same names on both sides**; serving the
blueprint from the server does that for you. Anything that matches nothing goes to an "Other steps"
node, so nothing is hidden.

## What Agent Framework really sends

These come from running the sample against Pawtrace.AgUi (the integration tests in
`tests/Pawtrace.AgUi.Tests/SampleServerTests.cs`). Several of them differ from what the AG-UI docs, the
Agent Framework docs and this guide's earlier version showed.

1. **No server memory by default.** Without a session store, `MapAGUIServer` keeps nothing between
   requests. The client must send the whole conversation: the person's messages, the assistant's
   `toolCalls`, and the `tool` results. Pawtrace.AgUi does this (`SendHistory`). A keyed `AgentSessionStore`
   registered under the agent's name changes this; Pawtrace.AgUi was not tested with one.
2. **The interrupt.** An approval ends the run with `RUN_FINISHED`:
   `outcome: {type: "interrupt", interrupts: [{id: "ficc_<toolCallId>", reason: "tool_call", message:
   "Approval required for tool call: issue_refund", toolCallId, responseSchema: {approved: boolean}}]}`.
   The `metadata.agent_framework` object shown in earlier examples is **not** sent; the tool's name
   and arguments come from the tool call events before it.
3. **The resume payload.** `{"accepted": true}` (the AG-UI docs' example), or `{"approved": true}` on
   its own, is not understood: the model is just asked again. The .NET host needs
   `resume: [{interruptId, status: "resolved", payload: {approved, toolCall: {callId, name, arguments}}}]`,
   with `arguments` as a JSON object. Pawtrace.AgUi sends `approved` and `accepted` both, plus
   `toolCall`.
4. **Stateless resumes fail without one setting.** Without a session, the resumed run fails with
   "ToolApprovalRequestContent found ... no matching ToolApprovalResponseContent" unless the agent sets
   `ChatClientAgentOptions.DisableApprovalResponseBinding = true`.
5. **Tool results are JSON-encoded once more.** `TOOL_CALL_RESULT.content` is the tool's returned
   string as a JSON string (`"\"{...}\""`). Pawtrace.AgUi unwraps it.
   - A failing tool gives the plain result `Error: Function failed.`, with no error flag.
   - A rejected call gives `Tool call invocation rejected.`, and its `TOOL_CALL_START` is sent again.
   - An approved call's `START`/`ARGS`/`END` are sent again in the resumed run.
6. **Usage.** `RUN_FINISHED` carries the standard `usage` array (totals per model). Per-call usage is
   not an AG-UI event, hence `pawtrace.usage`. MAF does not say when a model call *starts*, so live
   Model steps have no duration.
7. **`rawEvent`.** Every mapped event carries the serialized `ChatResponseUpdate` it came from. That
   is why a custom `AIContent` must be registered with the HTTP JSON options.
8. **Stream options.** `AGUIStreamOptions` are read from the endpoint's metadata
   (`.WithMetadata(...)`) or `IOptions<AGUIStreamOptions>`. A DI singleton or keyed service is
   ignored.
9. **The agent needs a `Name`.** Text messages carry it as `name`.
10. **A sub-agent called as a tool** (`AsAIFunction`) sends no `SUBAGENT_*` events and none of its
    inner steps. It shows up as one tool call, which the blueprint's `toolName` puts on the sub-agent's
    node.
11. The stream includes SSE keep-alive comments (`: keepalive`). Pawtrace.AgUi skips them.

## Verified, and not

**Verified on every build** (`dotnet test tests/Pawtrace.AgUi.Tests`, and in CI), against the sample
on real Agent Framework 1.29 with the scripted model:

- the blueprint endpoint;
- a refund approved and a refund rejected, across the interrupt and the resume;
- a failing tool;
- an injection blocked by the input guardrail;
- two turns on one thread;
- Stop mid-run.

`tests/e2e/live.mjs` drives the site's live mode against the same server in Chromium, at 1440 and
390 px, light and dark, and checks the connection error screen.

**Not verified:**

- a real model (Azure AI Foundry, Azure OpenAI, OpenAI). Those paths compile, but no key was used.
  A real model may call tools in another order, or not at all;
- a server with a session store;
- `SUBAGENT_*`, `STEP_*` and reasoning events from a real server. They are mapped and unit-tested
  with hand-written streams, but Agent Framework's .NET host did not send them in these runs;
- other AG-UI servers (Python Agent Framework, LangGraph, CopilotKit). Their resume payload may
  differ; Pawtrace.AgUi sends `accepted` for them too;
- browsers other than Chromium.

## Links

- [The server sample](../samples/Pawtrace.Sample.Server/README.md)
- [Why Pawtrace.AgUi doesn't use AGUI.Client](agui-client-spike.md)
- [AG-UI integration: getting started](https://learn.microsoft.com/en-us/agent-framework/integrations/by-component/ui/ag-ui/getting-started)
- [Tool approval](https://learn.microsoft.com/agent-framework/agents/tools/tool-approval)
- [Human in the loop over AG-UI](https://learn.microsoft.com/en-us/agent-framework/integrations/by-component/ui/ag-ui/human-in-the-loop)
- [The AG-UI protocol](https://docs.ag-ui.com)
