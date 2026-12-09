using System.Globalization;
using BlaizioNw.Ui;
using NetWasm.UI;
using static NetWasm.UI.Html;

namespace Site;

/// <summary>
/// "Ask your data": a scripted analyst that answers with views (a chart over a million rows, a bar chart
/// and a table, figures, a timeline, an error card it then corrects) in the same workspace as /flow, so
/// each show_* call is also a tool on the agent's flow. The data is made in the browser.
/// </summary>
public static class DataPage
{
    public static Node Build()
    {
        SiteJs.SetTitle("Ask your data - Pawtrace");
        SiteJs.GuardKeyboardScroll();
        var setup = new DemoSetup(
            "Ask about the data",
            DataAnalyst.Suggestions,
            DataAnalyst.Scenarios,
            "A scripted analyst, no model behind it. It answers with charts, tables, figures and timelines; follow each call under Flow.")
        {
            DataSource = DemoData.Source,
            Intro = Intro,
        };
        return Main(Id("main"), Attr("data-page", "data"), Attr("data-mode", "scripted"),
            Class("flex h-[calc(100dvh-var(--site-header))] min-h-0 min-w-0 flex-col overflow-clip"),
            FlowPage.Workspace(DataAnalyst.Blueprint, DataAnalyst.Responder(SiteJs.Query("fast") == "1"), null, setup));
    }

    // Above the flow: what this is, and the datasets with their size (and, once made, how long the million
    // readings took).
    private static Node Intro() => Div(Class("flex min-w-0 flex-col gap-3"),
        P(Attr("data-slot", "demo-note"), Class("text-xs text-pretty text-muted-foreground"),
            "Ask your data: this analyst is scripted and runs in your browser, and so is its data. Each view is a tool call (",
            Code(Class("font-mono text-foreground"), "show_chart"), ", ", Code(Class("font-mono text-foreground"), "show_table"),
            ", …) checked against the dataset before it is drawn. ",
            Link("/how-it-works", Attr("id", "demo-how-it-works"), Class("font-medium text-foreground underline underline-offset-4 pointer-coarse:inline-flex pointer-coarse:min-h-11 pointer-coarse:items-center"),
                "How views work")),
        Ul(Attr("data-slot", "datasets"), Attr("aria-label", "Datasets"), Class("grid min-w-0 gap-2 sm:grid-cols-3"),
            Dataset(DemoData.Sensor, "Cold room", () => DemoData.SensorRows.ToString("N0", CultureInfo.InvariantCulture) + " readings · " +
                (DemoData.SensorMilliseconds.Value is { } ms ? "made in " + ms.ToString("N0", CultureInfo.InvariantCulture) + " ms" : "made when first asked")),
            Dataset(DemoData.Regions, "Regions", () => "5 rows · revenue, margin"),
            Dataset(DemoData.Orders, "Orders", () => "320 rows · 7 columns")));

    private static Node Dataset(string id, string name, Func<string> detail) =>
        Li(Attr("data-dataset", id), Class("flex min-w-0 flex-col gap-0.5 rounded-lg border border-border bg-card px-3 py-2"),
            Div(Class("flex min-w-0 items-baseline justify-between gap-2"),
                Span(Class("truncate text-sm font-medium"), name),
                Code(Class("shrink-0 font-mono text-[0.6875rem] text-muted-foreground"), id)),
            Span(Attr("data-slot", "dataset-detail"), Class("truncate text-xs text-muted-foreground tabular-nums"), Text(detail)));
}
