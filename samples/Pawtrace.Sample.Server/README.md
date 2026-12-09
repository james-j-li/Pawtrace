# Pawtrace server sample: the support agent on Microsoft Agent Framework

The demo's "Support agent" for real: an ASP.NET Core app with a
[Microsoft Agent Framework](https://learn.microsoft.com/agent-framework/) agent, served over
[AG-UI](https://docs.ag-ui.com), that the Pawtrace site (or any AG-UI client) can talk to.

| Endpoint | What it does |
| --- | --- |
| `POST /agent` | The agent over AG-UI (`MapAGUIServer`): send a `RunAgentInput`, get server-sent events back. |
| `GET /blueprint` | The agent's blueprint as JSON (`AgentBlueprint.ToJson()`), built from the same tools, guardrails and sub-agent as the agent, so the names always match. |
| `GET /datasets` | The ids of the datasets the view tools can draw from (`revenue`, `orders`). |
| `GET /datasets/{id}` | One dataset as typed-column JSON (`ChatDatasetJson`); 404 when unknown. `HttpChatDataSource` in Pawtrace.AgUi reads it. |
| `GET /health` | `{"status": "ok", "agent": ..., "provider": ..., "model": ...}` |

What the agent has:

- **Tools** made with `AIFunctionFactory.Create`: `lookup_customer`, `query_orders`, `track_shipment`
  (always fails, to show an error), `search_help_center`, and `issue_refund`, wrapped in
  `ApprovalRequiredAIFunction` so the person approves it first. They return canned data.
- **A sub-agent**, the Billing specialist (its own tools `get_invoice` and `calculate_refund`), called
  as the tool `billing_specialist` (`AIAgent.AsAIFunction`).
- **View tools** (`ViewTools.cs`): `show_chart`, `show_table`, `show_stats` and `show_timeline` from
  `PawtraceViewTools`, offered as `AIFunction`s with their JSON Schemas. On the server each call is
  checked against the datasets (`SampleData.cs`) and returns either "Shown to the person: ..." or the
  problems, so a model can correct itself. The client draws the view from the same arguments
  (`AgUiOptions.ViewTools` and `DataSource = new HttpChatDataSource(http, baseUrl + "/datasets")`);
  see [docs/views.md](../../docs/views.md).
- **Guardrails** as Agent Framework run middleware (`Guardrails.cs`): a PII filter and a
  prompt-injection check on the person's message, a policy check on the reply. Each check streams a
  `pawtrace.guardrail` CUSTOM event at its start and end; the middleware also forwards every model
  call's token usage as `pawtrace.usage`. The shapes are in [docs/agent-framework.md](../../docs/agent-framework.md).

## Run it

You need the .NET SDK 10. From the repository root:

```sh
dotnet run --project samples/Pawtrace.Sample.Server
# Support agent on Scripted model (no model behind it) (scripted-model) ... listening on http://localhost:5179
curl http://localhost:5179/health
```

With no configuration it runs the **scripted model**: a deterministic `IChatClient`
(`ScriptedChatClient.cs`) that reads the conversation and answers with the tool calls and text of the
demo's scenarios (revenue by region as a chart and a table, a refund with an approval, a parcel whose carrier API fails, a help-centre search;
an injection attempt is blocked by the guardrail before any model). No key, no network: this is what
the tests and CI run. Everything else is real Agent Framework: it invokes the tools, asks for the
approval, runs the sub-agent and streams AG-UI. `Scripted:DelayMs` (default 120) sets its pause per
step.

## Open the Pawtrace site against it

Publish and serve the site (see the repository's README), then open `/flow?agent=http://localhost:5179`.
Or open the published demo, <https://james-j-li.github.io/Pawtrace/flow>, and use **Connect to your
agent**. The badge above the flow says `live: localhost:5179`.

The server allows the published demo's origin and any `localhost` origin (CORS). Add your own site's
origin with `Cors:Origins` (a list). A page served from the internet that calls a server on your
machine may make the browser ask for permission to reach local devices: allow it.

## Point it at a real model

Keys and credentials stay on the server: in `appsettings.Development.json`, user secrets
(`dotnet user-secrets`) or environment variables (`:` becomes `__`). `Model:Provider` picks one;
without it, the first one configured below wins.

| Provider | Settings |
| --- | --- |
| Azure AI Foundry | `Foundry:ProjectEndpoint` (`https://<resource>.services.ai.azure.com/api/projects/<project>`), `Foundry:Model` (a deployment, e.g. `gpt-4o-mini`). Signs in with `DefaultAzureCredential` (`az login` locally, a managed identity in Azure). |
| Azure OpenAI | `AzureOpenAI:Endpoint`, `AzureOpenAI:Deployment`, and `AzureOpenAI:ApiKey` or else `DefaultAzureCredential`. |
| OpenAI | `OpenAI:ApiKey`, `OpenAI:Model` (default `gpt-4o-mini`). |

```sh
export Foundry__ProjectEndpoint=https://my-resource.services.ai.azure.com/api/projects/my-project
export Foundry__Model=gpt-4o-mini
az login
dotnet run --project samples/Pawtrace.Sample.Server
```

**Not verified:** the real-model paths compile, but they were not run in CI or by the authors of this
sample (CI has no keys). A real model may phrase things differently, call the tools in another order,
or skip the Billing specialist; the flow view shows whatever it does.

## Notes from building it (Agent Framework 1.29, prerelease)

- `MapAGUIServer` keeps no conversation between requests unless a session store is registered, so the
  client sends the whole conversation each time (Pawtrace.AgUi does).
- An approval ends the run with an interrupt (`RUN_FINISHED`, `outcome.type: "interrupt"`, id
  `ficc_<toolCallId>`). The client resumes with `resume: [{interruptId, status: "resolved", payload:
  {approved, toolCall: {callId, name, arguments}}}]`. Without a session, Agent Framework's
  approval-response binding fails the run, so the agent sets `DisableApprovalResponseBinding = true`.
- `MapAGUIServer` reads `AGUIStreamOptions` from the endpoint's metadata (or `IOptions<AGUIStreamOptions>`);
  the sample adds `.WithMetadata(...)` to write its own `AIContent` as CUSTOM events, and registers that
  content type with the HTTP JSON options (`AIJsonUtilities.AddAIContentType`), because every event also
  carries the update it came from as `rawEvent`.
