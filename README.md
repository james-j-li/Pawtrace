# Pawtrace

See what your AI agent is doing. Pawtrace is a UI kit for agent-powered apps written in C# and
compiled to WebAssembly with [NetWasm](https://github.com/matengo/NetWasm.UI). It builds on the
[BlaizioNw](https://github.com/james-j-li/blaizio-netwasm) components and follows their theme.

> **Status: early preview.** The agent flow view (`PtAgentFlow`, live state and replay), the run
> inspector (`PtRunInspector`), the debugger that holds both (`PtAgentDebugger`) and views in chat
> (charts, tables, figures, timelines) and the AI usage page (`PtAiUsage`) work, with a demo site. `Pawtrace.AgUi` connects them to a real agent over AG-UI, and a server sample on Microsoft
> Agent Framework shows it end to end. Nothing is on NuGet yet. It builds on the BlaizioNw 0.1.0
> packages. APIs will change.

## What it will contain

| Part | What it does |
| --- | --- |
| Views in chat (`Pawtrace.Views`, works) | A reply can show a chart, a table, figures or a timeline. The model picks a view kind and columns with a tool call; the rows come from your app, so a reply can chart millions of points the model never sees. |
| Agent flow view | A live graph of a run: where the agent is now, what each step returned, how steps nest. Replay a finished run with a scrubber. |
| Run inspector | A waterfall of the steps in one reply, with tokens, input and output per step. |
| AI usage page (`PtAiUsage`, works) | Tokens, cost, errors and latency across all runs, by model, with a filterable, searchable list of every run and CSV export. One run opens in the run inspector. |
| AG-UI adapter (`Pawtrace.AgUi`, works) | Connects the chat and the flow to any agent that speaks the AG-UI protocol, approvals included, and loads the agent's blueprint from the server. |

The library holds no model SDK, key or endpoint. Your server talks to the model.

## How it fits with BlaizioNw

The conversation model lives in `BlaizioNw.Ui`: a reply is an ordered list of parts (text, tool
calls, approvals, views) plus one run record. Pawtrace reads that model and adds the screens that
need the big-data chart and the grid.

| Package | Repository | Holds |
| --- | --- | --- |
| `BlaizioNw.Ui` | blaizio-netwasm | Chat, reply parts, tool-call card, approvals, run record, view registry |
| `Pawtrace` | this one | Datasets, view specs, their checks and tools; agent flow view, run inspector; run records and the run store |
| `Pawtrace.Views` | this one | Chart, table, stats and timeline views, the AI usage page (BlaizioNw.Plot, BlaizioNw.Grid) |
| `Pawtrace.AgUi` | this one | AG-UI adapter, HTTP data source and run store |

## Views in chat

Give the agent the tools `show_chart`, `show_table`, `show_stats` and `show_timeline`
(`PawtraceViewTools`). The model names a dataset and its columns. Pawtrace checks the call against the
data, then draws one of these in the reply:

- a chart, which switches to WebGL past 2,000 points;
- a sortable, virtualised table;
- up to four figures;
- a vertical timeline.

Every card has Copy data (CSV) and Expand (a dialog, or a bottom sheet on a phone). A call that does
not fit the data shows an error card, and the same text goes back to the model so it can correct
itself.

```csharp
var source = new InMemoryChatDataSource().Add(orders);              // or HttpChatDataSource
var views = PawtraceViews.Register(new ChatViews(), source);
new BzChat { Session = session, Views = views };
var result = await PawtraceViewTools.Default.RunAsync("show_chart", argumentsJson, source);
// result.View goes into the reply; result.Result goes back to the model
```

The demo's `/data` page, "Ask your data", charts 1,000,000 rows made in the browser.
[docs/views.md](docs/views.md) covers the spec JSON, the checks, the AG-UI options and the server side.

## AI usage

Record every reply of a chat session into a run store, then show the store on a page:

```csharp
var store = new InMemoryChatRunStore();                  // or HttpChatRunStore, or your own IChatRunStore
using var recording = PtRunRecorder.Attach(session, store, pricing, agentName: "Support agent");
new PtAiUsage { Store = store, Pricing = pricing, Blueprints = name => blueprint };
```

The page has eight figures with their change against the period before (runs, error rate, tokens in and
out, cost, cost per run, p50 and p95 latency), tokens and cost stacked by model, runs, error rate and
latency over time, the models, the slowest, costliest and failed runs, and every run in a list the store
pages, sorts and searches, with CSV export. A run opens in the run inspector, with its flow when the
agent's blueprint is known. On a phone it is one column and a run opens in a full-height sheet.

The demo's `/usage` page makes 100,000 runs over 90 days in your browser, and the runs you make on
`/flow` and `/data` show there too. [docs/usage.md](docs/usage.md) covers the store, its HTTP endpoints
and JSON, and the page's parameters.

## With your agent

Your agent runs on your server; Pawtrace runs in the browser and only receives a stream of events.

```sh
dotnet run --project samples/Pawtrace.Sample.Server   # the support agent on Agent Framework, no key needed
```

Then open the demo's `/flow?agent=http://localhost:5179`, or press **Connect to your agent** above the
flow. [The server sample](samples/Pawtrace.Sample.Server/README.md) also runs on Azure AI Foundry,
Azure OpenAI or OpenAI. [Using Pawtrace with Microsoft Agent Framework](docs/agent-framework.md) covers:

- Pawtrace.AgUi's API;
- the blueprint JSON and the two custom events (`pawtrace.usage`, `pawtrace.guardrail`);
- how the events map;
- what Agent Framework really sends, which differs from its docs in places;
- what is verified and what is not.

The demo site's `/how-it-works` page gives the short version.

## Run it locally

You need the .NET SDK 10.0.303 or later; `global.json` pins it and NetWasm.Sdk.

```sh
git clone --recurse-submodules https://github.com/james-j-li/pawtrace
cd pawtrace
dotnet build Pawtrace.slnx
dotnet test tests/Pawtrace.Tests
dotnet test tests/Pawtrace.AgUi.Tests    # the adapter, also against the server sample
dotnet publish site -c Release -o artifacts/site
cp artifacts/site/index.html artifacts/site/404.html
npx serve -s artifacts/site   # any static server with a fallback to index.html; open /flow, /data or /usage
```

The demo's scripted agent waits between steps so the live view is watchable; `/flow?fast=1` skips
the waits. The demos themselves are a small library, `samples/Pawtrace.Demos`, so another site can show
them too: [BlaizioNw's website](https://james-j-li.github.io/blaizio-netwasm/) does. More in
[CONTRIBUTING.md](CONTRIBUTING.md).

## Roadmap

1. **Views**: data source, chart, table, stats and timeline views, an "Ask your data" demo (done).
2. **Flow and usage**: run inspector, agent flow view with replay, AI usage page with a run store
   (done). Next: pinning charts to a dashboard, importing OpenTelemetry traces.
3. **Live agent**: AG-UI adapter and a server sample on Agent Framework (done, tested with a scripted
   model); trying it with real models; first preview on NuGet.

The tasks are tracked in this repository's issues.

## Licence

MIT. See [LICENSE](LICENSE).
