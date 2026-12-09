# Views in chat

A reply can show a **chart**, a **table**, a set of **figures** (stats) or a **timeline**. The model
asks for one with a tool call (`show_chart`, `show_table`, `show_stats`, `show_timeline`). It names a
dataset and its columns, and Pawtrace checks the call before it draws anything. The rows come from
your app, never from the model, so a chart can draw a million points the model has never seen.

A call that does not fit the data (an unknown column, a text column on a chart's y axis, five figures
where four fit) shows an **error card** in the reply. The same text goes back to the model as the
tool's result, so the model can fix its arguments and call the tool again.

Try it on the demo site's `/data` page, "Ask your data". A scripted analyst runs in your browser
there. It draws a line chart over 1,000,000 rows, a bar chart with a table, figures and a timeline,
and one bad call that it then corrects.

## The parts

| Package | What it holds |
| --- | --- |
| `Pawtrace` (`Pawtrace.Data`) | `ChatDataset` and `ChatColumn` (typed columns), `IChatDataSource`, `InMemoryChatDataSource`, `ChatCsv`, `ChatDatasetJson`, `ChatData.ResolveAsync`. |
| `Pawtrace` (`Pawtrace.Views`) | The specs (`ChartSpec`, `TableSpec`, `StatSpec`, `TimelineSpec`, `ViewErrorSpec`), their JSON (`ViewSpecJson`), the checks (`ViewSpecValidator`), the tools (`PawtraceViewTools`) and `ViewSummary`. |
| `Pawtrace.Views` | The renderers: `PawtraceViews.Register(chatViews, source, options)` and `PtChatView`. They depend on BlaizioNw.Plot and BlaizioNw.Grid. |
| `Pawtrace.AgUi` | `AgUiOptions.ViewTools`, `DataSource` and `DeclareViewTools`, and `HttpChatDataSource`. |

`Pawtrace` has no UI dependency beyond BlaizioNw.Ui, so a server can use the same tools, schemas and
checks.

## Data

A dataset is a set of named, typed columns of equal length. Each column keeps a single array:

- `double[]` for numbers and dates (dates as Unix milliseconds; `NaN` means missing);
- `string?[]` for text;
- `bool?[]` for booleans.

```csharp
var orders = new ChatDataset("orders",
[
    ChatColumn.Date("date", dates, "Date", "d MMM yyyy"),
    ChatColumn.Text("region", regions, "Region"),
    ChatColumn.Number("total", totals, "Total", unit: "€", format: "N2"),
], title: "Orders, 2026");

var source = new InMemoryChatDataSource()
    .Add(orders)
    .Add("readings", ct => LoadReadingsAsync(ct));   // made on first use, once; a failure is retried
```

Data reaches a view in one of two ways:

- **By id.** A view's `dataset` names a dataset in the `IChatDataSource`. Use this for anything big.
- **Inline.** A view's `data` carries the rows itself, as typed-column JSON. Inline data is capped at
  `ChatDataset.MaxInlineRows` (500) rows; a longer one gets the problem "Store the rows as a dataset
  and give its id instead."

`ChatCsv.Write(dataset, columns, rows, maxRows)` writes RFC 4180 CSV. "Copy data" uses it, capped at
`PawtraceViewOptions.CopyMaxRows` (10,000).

`ChatDatasetJson` writes and reads the typed-column JSON. `HttpChatDataSource` uses it, and so does
the server sample's `GET /datasets/{id}`:

```json
{ "id": "orders", "title": "Orders, 2026", "rowCount": 2,
  "columns": [
    { "name": "date", "type": "date", "label": "Date", "values": ["2026-01-02T00:00:00.000Z", "2026-01-03T00:00:00.000Z"] },
    { "name": "total", "type": "number", "label": "Total", "unit": "€", "format": "N2", "values": [42.5, null] }
  ] }
```

## The specs (tool arguments)

The properties are camelCase. Enum values are matched case-insensitively, and `_` and `-` are
ignored. Comments and trailing commas are allowed. Each data view takes either `dataset` or `data`,
not both.

```jsonc
// show_chart
{ "title": "Revenue by region", "dataset": "regions", "x": "region", "y": ["revenue"],   // y: one name or a list (at most 5)
  "kind": "bar",            // line (default), area, bar, scatter
  "unit": "€", "stacked": false }                                                       // stacked: area and bar only

// show_table
{ "title": "Largest orders", "dataset": "orders", "columns": ["id", "date", "total"],
  "sort": { "column": "total", "descending": true },
  "filter": [{ "column": "status", "op": "equals", "value": "Delivered" }],  // equals, notEquals, contains, greater, greaterOrEqual, less, lessOrEqual
  "pageSize": 50 }                                                             // 1 to 500

// show_stats (1 to 4 figures; delta is a fraction: 0.042 shows +4.2%)
{ "title": "This month", "stats": [
  { "label": "Revenue", "value": 182400, "unit": "€", "format": "N0", "delta": 0.042, "deltaLabel": "vs last month", "tone": "positive" } ] }

// show_timeline (at most 50 items; dates in ISO 8601; drawn oldest first)
{ "title": "Cold room, 2026", "items": [
  { "date": "2026-07-14", "title": "Defrost cycle failed", "detail": "Peaked at 9.5 °C.", "tone": "negative" } ] }
```

`tone` is one of `neutral`, `positive`, `negative`, `warning` or `info`.

`ViewSpecJson.Read(kind, json)` parses these shapes, and `ViewSpecJson.Write(spec)` writes them. The
JSON uses source-generated System.Text.Json, so it works ahead-of-time compiled with no reflection.

### The checks

`ViewSpecValidator.CheckAsync(spec, source)` resolves the data and returns a `ViewCheck` (`Ok`,
`Problems`, `Message(noun)`). It checks that:

- every named column exists. The problem lists the dataset's columns, for example: `Unknown column "profit" in dataset "regions". Its columns: region (text), orders (number), ...`;
- a chart's y columns are numbers, and a scatter chart's x is a number or a date;
- a chart's text x axis has at most 200 categories;
- a table filter's value suits its column type and operator;
- the stats, timeline items and page size are within their limits.

## Tools for the agent

```csharp
var tools = PawtraceViewTools.Default;           // show_chart, show_table, show_stats, show_timeline
tools.ToAgentTools();                            // for the blueprint, so the flow has a node for each
var result = await tools.RunAsync("show_chart", argumentsJson, source, ct);
result.View;     // ChatUpdate.View(...) of the spec, or of the error card when the check failed
result.Result;   // the text for the model: "Shown to the person: a bar chart titled ..." or the problems
```

Each `ViewToolDefinition` has `Name`, `Description` and `ParametersSchema` (a JSON Schema) to hand to
a model. `Add(...)` registers your own view kinds.

### Over AG-UI

```csharp
var options = new AgUiOptions
{
    Blueprint = blueprint,
    ViewTools = PawtraceViewTools.Default,
    DataSource = new HttpChatDataSource(http, baseUrl + "/datasets"),
    DeclareViewTools = false,   // true: send the tools in RunAgentInput.tools as frontend tools
};
```

A call to a view tool does not show up as a tool-call card. It becomes a view in the reply and a tool
step in the run record, which the flow shows on that tool's blueprint node. The step's input is the
arguments, and its output is the summary.

There are two ways to run the tools:

- **On the server.** The tool returns a result (the sample does this, `ViewToolFunction`). The
  client draws the view from the same arguments and keeps the server's result.
- **Frontend.** The server leaves the call to the client. The client then answers it in a new run,
  with the result text, at most 4 rounds per reply.

### Drawing them

```csharp
var views = PawtraceViews.Register(new ChatViews(), source, new PawtraceViewOptions { PlotThreshold = 2_000 });
new BzChat { Session = session, Views = views };
```

The site needs `.AddBlaizioPlot().AddBlaizioGrid()` on its services.

Each card has a title bar:

- an icon and the title;
- a summary line, such as "Line chart · 1,000,000 rows · Cold room";
- **Copy data**, which copies CSV and then reads "Copied";
- **Expand**, which opens a dialog on a wide screen and a bottom sheet below 640px.

What each view draws:

- **Chart.** Below 2,000 points it draws an SVG chart, sized to its box so the ticks stay readable on
  a phone. From 2,000 points, and always when expanded, it uses BzPlot (WebGL), which can zoom and
  pan. Series colours come from the theme's `--chart-1` to `--chart-5`. On a touch screen a vertical
  swipe over an inline chart scrolls the chat.
- **Table.** BzDataGrid, virtualised, compact inline. It can be sorted by any column. When expanded it
  has its toolbar, with filters.
- **Stats.** Up to four figures, two by two in a narrow card. A change shows an arrow and its sign,
  not only its colour.
- **Timeline.** Vertical, oldest first. The tone shows as an icon, with a label for screen readers.

Touch targets are 44px on coarse pointers. A card never makes the page scroll sideways, down to
360px wide.

## Server side

The server sample (`samples/Pawtrace.Sample.Server`) shows the whole loop:

- `ViewToolFunction` wraps each `ViewToolDefinition` as an Agent Framework `AIFunction` with its JSON
  Schema;
- `GET /datasets` and `GET /datasets/{id}` serve the data;
- the scripted model answers "Show me revenue by region" with `show_chart` and `show_table`.

`tests/Pawtrace.AgUi.Tests` runs this end to end.
