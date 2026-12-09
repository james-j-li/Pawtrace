// "Ask your data", ready to place: the scripted analyst (DataAnalyst) in the shared workspace, answering
// with views (a chart over a million rows, a bar chart and a table, figures, a timeline, an error card
// it then corrects), so each show_* call is also a tool on the agent's flow. The data is made in the
// browser (DemoData).
using System.Globalization;
using NetWasm.UI;
using static NetWasm.UI.Html;

namespace Pawtrace.Demos;

/// <summary>
/// The "Ask your data" demo: a scripted analyst whose replies are views (chart, table, stats,
/// timeline) drawn from datasets made in the browser, beside the agent debugger.
/// </summary>
public static class DataAnalystDemo
{
    /// <summary>The demo's screen; place it in a box with a definite height.</summary>
    public static Node Render(DemoOptions? options = null)
    {
        options ??= new DemoOptions();
        return DemoWorkspace.Render(DataAnalyst.Blueprint, DataAnalyst.Responder(options.Fast), Setup(options), options);
    }

    /// <summary>What the demo puts around the workspace: its prompts, its datasets and its intro.</summary>
    public static DemoSetup Setup(DemoOptions options) => new(
        "Ask about the data",
        DataAnalyst.Suggestions,
        DataAnalyst.Scenarios,
        "A scripted analyst, no model behind it. It answers with charts, tables, figures and timelines; follow each call under Flow.")
    {
        DataSource = DemoData.Source,
        Intro = () => Intro(options),
    };

    // Above the flow: what this is, and the datasets with their size (and, once made, how long the million
    // readings took).
    private static Node Intro(DemoOptions options) => Div(Class("flex min-w-0 flex-col gap-3"),
        options.Toolbar is { } toolbar ? toolbar() : Spread(),
        P(Attr("data-slot", "demo-note"), Class("text-xs text-pretty text-muted-foreground"),
            "Ask your data: this analyst is scripted and runs in your browser, and so is its data. Each view is a tool call (",
            Code(Class("font-mono text-foreground"), "show_chart"), ", ", Code(Class("font-mono text-foreground"), "show_table"),
            ", …) checked against the dataset before it is drawn. ",
            DemoWorkspace.HowItWorks(options.HowItWorksHref, "How views work")),
        Datasets());

    /// <summary>The three datasets as cards: name, id, size (and how long the million readings took to make).</summary>
    public static Node Datasets() =>
        Ul(Attr("data-slot", "datasets"), Attr("aria-label", "Datasets"), Class("grid min-w-0 gap-2 sm:grid-cols-3"),
            Dataset(DemoData.Sensor, "Cold room", () => DemoData.SensorRows.ToString("N0", CultureInfo.InvariantCulture) + " readings · " +
                (DemoData.SensorMilliseconds.Value is { } ms ? "made in " + ms.ToString("N0", CultureInfo.InvariantCulture) + " ms" : "made when first asked")),
            Dataset(DemoData.Regions, "Regions", () => "5 rows · revenue, margin"),
            Dataset(DemoData.Orders, "Orders", () => "320 rows · 7 columns"));

    private static Node Dataset(string id, string name, Func<string> detail) =>
        Li(Attr("data-dataset", id), Class("flex min-w-0 flex-col gap-0.5 rounded-lg border border-border bg-card px-3 py-2"),
            Div(Class("flex min-w-0 items-baseline justify-between gap-2"),
                Span(Class("truncate text-sm font-medium"), name),
                Code(Class("shrink-0 font-mono text-[0.6875rem] text-muted-foreground"), id)),
            Span(Attr("data-slot", "dataset-detail"), Class("truncate text-xs text-muted-foreground tabular-nums"), Text(detail)));
}
