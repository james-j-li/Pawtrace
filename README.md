# Pawtrace

See what your AI agent is doing. Pawtrace is a UI kit for agent-powered apps written in C# and
compiled to WebAssembly with [NetWasm](https://github.com/matengo/NetWasm.UI). It builds on the
[BlaizioNw](https://github.com/james-j-li/blaizio-netwasm) components and follows their theme.

> **Status: early preview.** The agent flow view (`PtAgentFlow`, live state and replay), the run
> inspector (`PtRunInspector`) and the debugger that holds both (`PtAgentDebugger`) work, with a demo
> site. Pawtrace itself is not on NuGet yet. It builds on the BlaizioNw 0.1.0 packages. APIs will change.

## What it will contain

| Part | What it does |
| --- | --- |
| Views in chat | A reply can show a chart, a data grid or stat cards. The model picks a view kind and columns; the rows come from your app, so a reply can chart millions of points the model never sees. |
| Agent flow view | A live graph of a run: where the agent is now, what each step returned, how steps nest. Replay a finished run with a scrubber. |
| Run inspector | A waterfall of the steps in one reply, with tokens, input and output per step. |
| AI usage page | Tokens, cost and latency across all runs, by model, with a filterable list of every run. |
| AG-UI adapter | Connects the chat to any agent that speaks the AG-UI protocol. |

The library holds no model SDK, key or endpoint. Your server talks to the model.

## How it fits with BlaizioNw

The conversation model lives in `BlaizioNw.Ui`: a reply is an ordered list of parts (text, tool
calls, approvals, views) plus one run record. Pawtrace reads that model and adds the screens that
need the big-data chart and the grid.

| Package | Repository | Holds |
| --- | --- | --- |
| `BlaizioNw.Ui` | blaizio-netwasm | Chat, reply parts, tool-call card, approvals, run record, view registry |
| `Pawtrace` | this one | Built-in views, agent flow view, run inspector, AI usage page |
| `Pawtrace.AgUi` | this one | AG-UI adapter |

## With your agent

Your agent runs on your server; Pawtrace runs in the browser and only receives a stream of events.
[Using Pawtrace with Microsoft Agent Framework](docs/agent-framework.md) shows an agent on Azure AI
Foundry served over AG-UI, the browser code that turns the stream into the chat and the flow, and how
Agent Framework's tools, approvals and steps map onto Pawtrace. The demo site's
`/how-it-works` page gives the short version.

## Run it locally

You need the .NET SDK 10.0.303 or later; `global.json` pins it and NetWasm.Sdk.

```sh
git clone --recurse-submodules https://github.com/james-j-li/pawtrace
cd pawtrace
dotnet build Pawtrace.slnx
dotnet test tests/Pawtrace.Tests
dotnet publish site -c Release -o artifacts/site
cp artifacts/site/index.html artifacts/site/404.html
npx serve -s artifacts/site   # any static server with a fallback to index.html; open /flow
```

The demo's scripted agent waits between steps so the live view is watchable; `/flow?fast=1` skips
the waits. More in [CONTRIBUTING.md](CONTRIBUTING.md).

## Roadmap

1. **Views**: data source, chart, table and stat views, an "Ask your data" demo.
2. **Flow and usage**: run inspector, agent flow view with replay, AI usage page.
3. **Live agent**: AG-UI adapter, a server sample with a real model, first preview on NuGet.

The tasks are tracked in this repository's issues.

## Licence

MIT. See [LICENSE](LICENSE).
