# AI usage

A page of tokens, cost, errors and latency across all of your agent's runs, by model, with every run in
a list you can filter, sort, search and export. One run opens in the run inspector: its waterfall and,
when you give the agent's blueprint, its flow.

Try it on the demo site's `/usage` page. It makes 100,000 runs over 90 days in your browser (about
0.6 s, in chunks, so the page keeps drawing), with a cost spike about 12 days ago and an error burst 3
days ago. The runs you make on `/flow` and `/data` in the same visit are recorded into the same store
and show at the top.

## The parts

| Package | What it holds |
| --- | --- |
| `Pawtrace` (`Pawtrace.Usage`) | `ChatRunRecord` (one run), `IChatRunStore` and `InMemoryChatRunStore`, the query and summary records, `ChatRunJson` (JSON, query strings, CSV), `PtRunRecorder` (records a `ChatSession`'s runs). |
| `Pawtrace.Views` | `PtAiUsage`, the dashboard. It depends on BlaizioNw.Plot and BlaizioNw.Grid. |
| `Pawtrace.AgUi` | `HttpChatRunStore`, an `IChatRunStore` over HTTP. |

`Pawtrace.Usage` has no UI in it, so a server can keep runs with the same types and JSON.

## Recording runs

```csharp
var store = new InMemoryChatRunStore();               // or new HttpChatRunStore(http, "/runs")
using var recording = PtRunRecorder.Attach(session, store, pricing, agentName: "Support agent");
```

`Attach` listens to `ChatSession.RunEnded` and saves one `ChatRunRecord` for each reply: start, duration,
time to the first text, the models and each one's tokens and cost (from the `ChatPricing`), the outcome,
the tool calls, the title (the user's message, cut at 140 characters) and the steps.
`PtRunRecorderOptions` can leave out the steps (`IncludeSteps`) or the prompt (`IncludePrompt`: no title,
no step input), add `Tags` (user, tenant, …) and catch a store's errors (`OnError`). `PtRunRecorder.Record`
makes the record without saving it.

The outcome is one of `done`, `error`, `stopped` (the user pressed Stop) or `blocked` (a guardrail step
ended the run). Input tokens are the ones not read from a cache; cached reads are counted apart, as in
BlaizioNw's `ChatRun`.

## The store

```csharp
public interface IChatRunStore
{
    Task SaveAsync(ChatRunRecord record, CancellationToken ct = default);
    Task<ChatRunRecord?> GetAsync(string id, CancellationToken ct = default);
    Task<ChatRunPage> QueryAsync(ChatRunQuery query, CancellationToken ct = default);
    Task<ChatUsageSummary> SummarizeAsync(ChatRunQuery query, ChatUsageBucket bucket, TimeSpan offset = default, CancellationToken ct = default);
    Task<ChatRunFacets> FacetsAsync(CancellationToken ct = default);
    event Action? Changed;
}
```

A `ChatRunQuery` filters by time (`From` inclusive, `To` exclusive), `Model` (runs that used it for any
step), `Agent`, `Outcome` and `Text` (in the title, the error, the id, the agent, the models and the tag values, any case); it sorts by
`Started`, `Duration`, `Cost`, `Tokens`, `Model`, `Agent`, `Outcome` or `ToolCalls`, and pages with `Skip`
and `Take` (at most 100,000). `Previous()` is the same query over the period just before, for the
changes the figures show.

`SummarizeAsync` sums the matching runs into hours, days or weeks (starting on Mondays) at a UTC offset,
so a day is the user's day. Every bucket in the range is there, empty or not. Each bucket has its runs,
errors, tokens, cost, p50 and p95, and a slice per model in the order of `Models`.

`InMemoryChatRunStore` keeps the runs in columns sorted by start, so a time range is a binary search,
and the first page of a sort is a top-k selection, not a full sort. With 100,000 runs (measured in the
unit tests, on the CI machine's .NET, not in the browser):

| Operation | Time |
| --- | --- |
| Add 100,000 runs | 168 ms |
| Newest 50 | 0.5 ms |
| Top 5 by cost | 2.8 ms |
| A page deep in the list | 32 ms |
| A filtered page | 3.3 ms |
| Daily summary of 90 days | 49 ms |
| Hourly summary | 42 ms |

A real app keeps its runs in its own database and implements `IChatRunStore` over it, or serves the
endpoints below and uses `HttpChatRunStore`.

## Over HTTP

`HttpChatRunStore(http, baseUrl)` calls:

| Call | Request | Answer |
| --- | --- | --- |
| `SaveAsync` | `POST {base}` with a run | any 2xx |
| `QueryAsync` | `GET {base}?{query}` | a page |
| `SummarizeAsync` | `GET {base}/summary?{query}&bucket=day&offset=60` | a summary |
| `FacetsAsync` | `GET {base}/facets` | facets |
| `GetAsync` | `GET {base}/{id}` | a run, or 404 |

`ChatRunJson.ToQueryString(query)` writes the query and `ChatRunJson.ParseQuery(name => request.Query[name])`
reads it back on the server (a bad value throws `FormatException`: answer 400). For example:

```
from=2026-12-07T09%3A30%3A00.0000000%2B00%3A00&to=2026-12-08T09%3A30%3A00.0000000%2B00%3A00&model=demo-model-small&outcome=error&sort=started&desc=true&skip=0&take=1
```

The server sample has all five: `app.MapRunEndpoints("/runs", store)` in
`samples/Pawtrace.Sample.Server/RunEndpoints.cs`. Its pages leave out each run's steps; `GET /runs/{id}`
has them.

## JSON

Camel case, enums as lower-case words, nulls left out. `ChatRunJson.Write` and `Read…` do both sides.

A run (`GET /runs/{id}`, `POST /runs`):

```json
{
  "id": "gen-007ce",
  "startedAt": "2026-12-09T08:49:26.1652516+00:00",
  "durationMs": 5381,
  "firstTextMs": 3501,
  "agent": "Support agent",
  "model": "demo-model-large",
  "models": [
    { "model": "demo-model-large", "inputTokens": 1599, "outputTokens": 298, "cachedInputTokens": 698, "cost": 0.00785 },
    { "model": "demo-model-small", "inputTokens": 1042, "outputTokens": 58, "cachedInputTokens": 0, "cost": 0.0001911 }
  ],
  "inputTokens": 2641,
  "outputTokens": 356,
  "cachedInputTokens": 698,
  "cost": 0.0080411,
  "outcome": "done",
  "toolCalls": 2,
  "stepCount": 7,
  "title": "The sofa is the wrong colour",
  "tags": { "user": "u-3256" },
  "steps": [
    { "id": "pii", "kind": "custom", "name": "PII filter", "startMs": 0, "durationMs": 215, "status": "done", "outcome": "ran",
      "input": "The sofa is the wrong colour", "output": "Nothing to mask." },
    { "id": "m1", "kind": "model", "name": "demo-model-large", "startMs": 430, "durationMs": 1030, "status": "done", "outcome": "ran",
      "input": "The sofa is the wrong colour", "output": "Call the tools that answer it.", "inputTokens": 1148, "outputTokens": 99 }
  ]
}
```

`model` is the run's main model; `models` has each model's share. `cost` is missing when no price was
known. A run that failed has `"outcome": "error"` and an `error` text. Steps have the shape of the run
inspector's steps (`kind`: `model`, `tool`, `agent`, `approval`, `custom`; `parentId` for nested ones).

A page (`GET /runs?…`): `{ "items": [ run, … ], "total": 34 }`.

Facets (`GET /runs/facets`):

```json
{ "count": 2000, "first": "2026-09-10T09:35:27+00:00", "last": "2026-12-09T09:22:28+00:00",
  "models": ["demo-model-large", "demo-model-reasoning", "demo-model-small"], "agents": ["Data analyst", "Support agent"] }
```

A summary (`GET /runs/summary?…&bucket=hour&offset=60`):

```json
{
  "from": "2026-12-08T08:00:00+01:00",
  "to": "2026-12-08T09:30:00+00:00",
  "bucket": "hour",
  "offsetMinutes": 60,
  "totals": { "runs": 2, "errors": 0, "stopped": 0, "blocked": 0, "inputTokens": 4337, "outputTokens": 361,
              "cachedInputTokens": 2837, "cost": 0.01799875, "toolCalls": 5, "p50Ms": 2403.5, "p95Ms": 2561.45, "averageMs": 2403.5 },
  "models": [ { "model": "demo-model-large", "runs": 2, "errors": 0, "inputTokens": 4337, "outputTokens": 361,
                "cachedInputTokens": 2837, "cost": 0.01799875, "averageMs": 2403.5 } ],
  "points": [
    { "start": "2026-12-08T08:00:00+01:00", "runs": 0, "errors": 0, "stopped": 0, "blocked": 0, "inputTokens": 0, "outputTokens": 0,
      "cachedInputTokens": 0, "cost": 0, "p50Ms": 0, "p95Ms": 0, "byModel": [ { "runs": 0, "tokens": 0, "cost": 0 } ] },
    { "start": "2026-12-08T09:00:00+01:00", "runs": 2, "errors": 0, "stopped": 0, "blocked": 0, "inputTokens": 4337, "outputTokens": 361,
      "cachedInputTokens": 2837, "cost": 0.01799875, "p50Ms": 2403.5, "p95Ms": 2561.45, "byModel": [ { "runs": 2, "tokens": 7535, "cost": 0.01799875 } ] }
  ]
}
```

`from` is the query's start floored to the bucket; `byModel[i]` belongs to `models[i]`, and its `tokens`
count input, output and cached input.

The CSV export (`ChatRunJson.ToCsv`) has the columns `id, started, duration_ms, agent, model, models,
input_tokens, output_tokens, cached_input_tokens, cost, outcome, tool_calls, steps, title, error`.

## The dashboard

```csharp
new PtAiUsage
{
    Store = store,
    Pricing = pricing,                          // its currency symbol
    Blueprints = agent => agent == "Support agent" ? SupportBlueprint : null,
}
```

It fills the width it is given and reads its own width (a container query), not the screen's, so it
fits a side panel too. From the top:

- **Header**: the title, the range (24 h, 7 d, 30 d, 90 d or custom dates) and the filters (model,
  agent, outcome, bucket size). On a phone the filters fold under a Filters button that counts the
  ones set.
- **Figures**: runs, error rate, input and output tokens, cost, cost per run, p50 and p95 latency, each
  with its change against the period just before. Input tokens count cached reads too. A change is
  green or red by whether it is good: more runs is green; a higher error rate, cost per run or latency
  is red; tokens and cost only show the change.
- **Charts**: tokens and cost stacked by model, runs, error rate and latency (p50 and p95). Bars up to
  45 buckets, areas past that. Buckets: hours up to 8 days, days up to 120, weeks past that, unless
  chosen. Every chart is a `PtChatView` card, so Copy data and Expand work as in a chat reply.
- **Models**: runs, tokens, cost, share of the cost and average latency per model.
- **Notable runs**: the five slowest, the five costliest and the latest failures.
- **All runs**: a grid on a desktop and cards on a phone, 25 at a time, sorted and searched by the
  store (the grid's column sort, or a Sort select on a phone), and Export, which downloads the query's
  runs as CSV (up to `ExportMaxRows`).
- **The run**: a dialog on a desktop, a full-height sheet below 640px: facts, the error, and the
  waterfall with the flow beside it when `Blueprints` knows the agent (else the waterfall alone).

It shows a skeleton while loading, an error with Try again when the store throws, "No runs" with a
way to widen the range when nothing matches, and `PendingText` while the host's `Pending` is true.
It reloads when the store raises `Changed` (at most every 400 ms). Colours are the theme's: the chart
tokens `--chart-1` to `--chart-5`, and `success` and `destructive` for changes; every control is 44px on
a touch screen.

Other parameters: `Range` (the first range), `Offset` (the UTC offset days are counted in; the
browser's by default), `Clock`, `Title`, `PageHeading` (h1 or h2), `PageSize`, `SheetBelow`, `Note` (a
slot under the heading) and `ViewOptions` (passed to the charts).

## The demo in another site

`AiUsageDemo.Render(options)` in `samples/Pawtrace.Demos` returns the demo page, with the same
`DemoOptions` as the other demos. `DemoOptions.RunStore` is the store the support and analyst demos
record into (`UsageData.Store` by default), so a host's `/flow` runs show on its `/usage`.

## Not done yet

- Pinning a chart to a dashboard of your own.
- Importing OpenTelemetry (GenAI semantic conventions) traces as runs.
- A database store. `InMemoryChatRunStore` is for a demo, a test or a single server; the HTTP
  endpoints are the way to plug in your own.
