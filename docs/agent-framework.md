# Using Pawtrace with Microsoft Agent Framework

Pawtrace shows what an agent does: the flow it follows, the tools it calls, the guardrails that
pass or block, and the approvals it asks for. It does not run the agent. This guide shows how a
Pawtrace front end connects to an agent built with
[Microsoft Agent Framework](https://learn.microsoft.com/agent-framework/) (MAF), on Azure AI Foundry
or any other model, and is honest about which parts exist today.

> **Status.** Pawtrace is an early preview, not on NuGet yet. The Agent Framework packages used below
> are **prerelease**. The browser code in this guide is hand-written; a ready-made adapter package,
> `Pawtrace.AgUi`, is on the roadmap and will replace it.

## The picture

Your agent runs on the **server**. The browser runs Pawtrace, C# compiled to WebAssembly with
NetWasm, and only receives a stream of events. Model keys, credentials and tool code stay on the
server. The browser never sees them.

```mermaid
flowchart LR
    subgraph Server["Your server (ASP.NET Core)"]
        A["AIAgent<br/>instructions, tools, approvals"] --> M["Model<br/>Azure AI Foundry or any IChatClient"]
        A --> T["Your tools<br/>lookup_customer, issue_refund"]
        H["MapAGUIServer('/agent')"] --- A
    end
    subgraph Browser["Browser (NetWasm, C# in WebAssembly)"]
        R["ChatResponder<br/>(AG-UI client)"] --> S["ChatSession"]
        S --> C["BzChat<br/>the conversation"]
        S --> P["PtAgentDebugger<br/>flow, waterfall, replay"]
    end
    R -- "HTTP POST: the messages" --> H
    H -- "server-sent events: text, tool calls, approvals" --> R
```

The wire between them is [AG-UI](https://docs.ag-ui.com): the browser sends an HTTP POST with the
conversation, and the server answers with a stream of server-sent events (text deltas, tool call
start, arguments and result, steps, the end of the run). Agent Framework speaks AG-UI out of the box.

In the browser, a BlaizioNw `ChatSession` drives the chat. You give it a `ChatResponder`: a function
that returns the reply as an `IAsyncEnumerable<ChatUpdate>`. The session records every update in the
reply's run record (`ChatRun`), and Pawtrace draws that record against the agent's blueprint.

## How the concepts map

| Agent Framework / AG-UI | Pawtrace / BlaizioNw |
| --- | --- |
| The agent: its name, model and `instructions` | `AgentBlueprint` (`Name`, `Model`, `Instructions`, `Description`) |
| A tool: an `AIFunction` from `AIFunctionFactory.Create(...)` | `AgentTool(name, description)`, with the same name |
| A tool wrapped in `ApprovalRequiredAIFunction` | `AgentTool { RequiresApproval = true }` |
| Middleware and guardrails (input or output checks) | `AgentGuardrail(name, GuardrailStage.Input / Output / Tool, description)` |
| Sub-agents, agents used as tools | `AgentBlueprint.SubAgents` |
| Streaming text: `TEXT_MESSAGE_CONTENT` (`delta`) | `ChatUpdate.Text` (a responder can `yield return "text";`) |
| A tool call: `FunctionCallContent`; `TOOL_CALL_START`, `TOOL_CALL_ARGS` | `ChatUpdate.ToolStarted(callId, name, arguments, parentId)`, `ChatUpdate.ToolArgs(callId, delta)` |
| A tool result: `FunctionResultContent`; `TOOL_CALL_RESULT` | `ChatUpdate.ToolEnded(callId, result, isError)` |
| An approval: `ToolApprovalRequestContent`; over AG-UI an interrupt at the end of the run | `ChatUpdate.ApprovalAsked(approvalId, title, detail)`, then `await request.WaitForApprovalAsync(approvalId, ct)` |
| The answer: `requestContent.CreateResponse(true)` or `(false)`; over AG-UI a `resume` | `true` (Approve) or `false` (Reject) from `WaitForApprovalAsync` |
| Token usage: `UsageContent` | `ChatUpdate.Usage(model, inputTokens, outputTokens, cachedInputTokens)` |
| Steps, sub-agent runs, workflow executors: `STEP_STARTED` / `STEP_FINISHED` | `ChatUpdate.StepStarted(id, kind, name, input, parentId)` / `ChatUpdate.StepEnded(id, output, isError, inputTokens, outputTokens)` |
| Run failed: `RUN_ERROR` | Throw from the responder: the reply shows the error, the flow says "Failed" |
| The person pressed Stop | The responder's `CancellationToken` is cancelled; the flow says "Stopped" |

Steps map onto the blueprint by kind and name. A Tool step called `issue_refund` lights up the
`issue_refund` node. A Custom step named like a guardrail lights up that guardrail (Done is "passed",
Error is "blocked"). A Model step lights up the agent. An Agent step lights up the sub-agent of that
name, and the steps under it (by `parentId`) light up inside it. **Use the same names on both sides.**
Anything that matches nothing goes to an "Other steps" node, so nothing is hidden.

AG-UI has no standard event for token usage or for guardrail checks. If your server reports them, for
example as `CUSTOM` events, turn them into `ChatUpdate.Usage` and `ChatUpdate.StepStarted` with
`ChatRunStepKind.Custom` in the responder.

## The server: an agent on Azure AI Foundry, served over AG-UI

Add the AG-UI hosting package (prerelease) to an ASP.NET Core app:

```sh
dotnet add package Microsoft.Agents.AI.Hosting.AGUI.AspNetCore --prerelease
dotnet add package Azure.AI.Projects --prerelease
dotnet add package Azure.Identity
```

```csharp
using Azure.AI.Projects;
using Azure.Identity;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Hosting.AGUI.AspNetCore;
using Microsoft.Extensions.AI;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.Services.AddAGUIServer();

// The Pawtrace site is served from another origin: allow it to call the agent.
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins("https://your-pawtrace-site.example")
    .AllowAnyHeader()
    .WithMethods("POST")));

// The tools. Their names are the names the blueprint in the browser uses.
AIFunction lookupCustomer = AIFunctionFactory.Create(
    (string accountId) => $"{{\"customer_id\": \"cus_3318\", \"account\": \"{accountId}\"}}",
    name: "lookup_customer",
    description: "Finds the customer by the signed-in account.");

AIFunction issueRefund = AIFunctionFactory.Create(
    (string orderId, decimal amount) => $"{{\"refund_id\": \"re_5512\", \"order\": \"{orderId}\", \"amount\": {amount}}}",
    name: "issue_refund",
    description: "Refunds an order to the original payment method.");

// The agent, on Azure AI Foundry. The key never leaves the server: DefaultAzureCredential signs in
// with the server's identity. issue_refund asks the person first.
AIAgent agent = new AIProjectClient(new Uri("<your-foundry-project-endpoint>"), new DefaultAzureCredential())
    .AsAIAgent(
        model: "gpt-4o-mini",
        instructions: "You are the support agent of an online shop. Look the customer up before you discuss an order. Never refund without the customer's approval.",
        tools: [lookupCustomer, new ApprovalRequiredAIFunction(issueRefund)]);

WebApplication app = builder.Build();
app.UseCors();
app.MapAGUIServer("/agent", agent);
await app.RunAsync();
```

Any `IChatClient` works instead of Foundry (`chatClient.AsAIAgent(...)`); see the
[AG-UI getting started page](https://learn.microsoft.com/en-us/agent-framework/integrations/by-component/ui/ag-ui/getting-started).
When the model calls `issue_refund`, the AG-UI adapter does not run it: it ends the run with an
**interrupt** that carries the approval request, and the client resumes the run with the answer
([tool approval](https://learn.microsoft.com/agent-framework/agents/tools/tool-approval),
[human in the loop over AG-UI](https://learn.microsoft.com/en-us/agent-framework/integrations/by-component/ui/ag-ui/human-in-the-loop)).

## The browser: a ChatResponder that speaks AG-UI

This responder POSTs the conversation to the endpoint, reads the server-sent events and yields
`ChatUpdate`s. JSON goes through a source-generated `System.Text.Json` context, so there is no
reflection (NetWasm compiles ahead of time). The full file, with the event classes, is
[`tests/Pawtrace.Tests/Guide/AgUiResponder.cs`](../tests/Pawtrace.Tests/Guide/AgUiResponder.cs); it is
compiled and tested against a fake AG-UI server on every build.

> **Check the wire shapes.** The event names and fields below follow the AG-UI documentation
> ([docs.ag-ui.com](https://docs.ag-ui.com)) and Agent Framework's human-in-the-loop page. Both are
> young and prerelease: check them against the versions you run. `Pawtrace.AgUi`, on the roadmap, will
> replace this hand-written code. Microsoft's `AGUI.Client` package is untested inside NetWasm.

```csharp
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
                case "TEXT_MESSAGE_CONTENT": yield return e.Delta ?? ""; break;
                case "TOOL_CALL_START": yield return ChatUpdate.ToolStarted(e.ToolCallId!, e.ToolCallName ?? "tool"); break;
                case "TOOL_CALL_ARGS": yield return ChatUpdate.ToolArgs(e.ToolCallId!, e.Delta ?? ""); break;
                case "TOOL_CALL_RESULT": yield return ChatUpdate.ToolEnded(e.ToolCallId!, e.Content); break;
                case "STEP_STARTED": yield return ChatUpdate.StepStarted(e.StepName!, ChatRunStepKind.Custom, e.StepName!); break;
                case "STEP_FINISHED": yield return ChatUpdate.StepEnded(e.StepName!); break;
                case "RUN_ERROR": throw new InvalidOperationException(e.Message ?? "The agent failed.");
                case "RUN_FINISHED": interrupt = e.Outcome?.Interrupts?.FirstOrDefault(); break;
            }
        }

        if (interrupt is null)
        {
            yield break;
        }

        // Ask the person in the chat. The tool's name in the detail puts the approval on its node.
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
```

`Post` sends the input with `JsonContent.Create(input, AgUiJson.Default.AgUiInput)` and
`Accept: text/event-stream`, then reads the response line by line: `data:` lines make up an event, a
blank line ends it, `: keepalive` comments are skipped, and each event is read with
`JsonSerializer.Deserialize(json, AgUiJson.Default.AgUiEvent)`. The context is declared once:

```csharp
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(AgUiInput))]
[JsonSerializable(typeof(AgUiEvent))]
public sealed partial class AgUiJson : JsonSerializerContext;
```

Whether the browser's `HttpClient` hands you the response as it streams, rather than when it ends,
depends on the host's fetch support: check it in your NetWasm version. If it buffers, the reply still
arrives whole, just not live.

## Building the blueprint

Today you write the blueprint by hand, with the same names the server uses, so the steps land on the
right nodes:

```csharp
AgentBlueprint blueprint = new("Support agent")
{
    Model = "gpt-4o-mini",
    Instructions = "You are the support agent of an online shop. ...",
    Tools =
    [
        new AgentTool("lookup_customer", "Finds the customer by the signed-in account."),
        new AgentTool("issue_refund", "Refunds an order to the original payment method.") { RequiresApproval = true },
    ],
    Guardrails =
    [
        new AgentGuardrail("PII filter", GuardrailStage.Input, "Masks card numbers before the model sees them."),
    ],
};

var session = new ChatSession(AgUiResponder.Create(new HttpClient(), "https://your-agent.example/agent"));
```

Then show it, for example in a workspace with the chat beside the debugger:

```csharp
new PtAgentWorkspace
{
    Blueprint = blueprint,
    Session = session,
    Chat = new Slot(() => new BzChat { Session = session, UsageDetail = ChatUsageDetail.Full }.Render()),
    Debugger = new Slot(() => new PtAgentDebugger { Blueprint = blueprint, Session = session }.Render()),
}
```

**Roadmap:** export the blueprint from the server (the agent's tools, approvals and middleware are
known there), so it never drifts from the agent.

## Other backends

Anything that streams works: the responder is just a function from the conversation to a stream of
`ChatUpdate`s. Semantic Kernel, a plain `IChatClient` behind your own endpoint, or an OpenAI-compatible
streaming API all fit the same way. Reading traces from OpenTelemetry GenAI spans, so a finished run
can be inspected without a live stream, is on the roadmap.

## Links

- [AG-UI integration: getting started](https://learn.microsoft.com/en-us/agent-framework/integrations/by-component/ui/ag-ui/getting-started)
- [Tool approval](https://learn.microsoft.com/agent-framework/agents/tools/tool-approval)
- [Human in the loop over AG-UI](https://learn.microsoft.com/en-us/agent-framework/integrations/by-component/ui/ag-ui/human-in-the-loop)
- [The AG-UI protocol](https://docs.ag-ui.com)
- The demo at `/flow` is scripted: it runs entirely in the browser, with no model behind it.
