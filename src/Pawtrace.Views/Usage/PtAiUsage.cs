// The AI usage dashboard: tokens, cost, runs, errors and latency over many runs, from an IChatRunStore.
// A header with the time range and filters; a row of figures, each against the period before; charts
// stacked by model (BlaizioNw's SVG chart, or BzPlot past PlotThreshold points, as the chart view
// does); the models side by side; the slowest, costliest and failed runs; every run in a data grid
// (a page at a time from the store, sorted and searched there, never all rows in the DOM; cards on a
// phone) with a CSV export of the query. A run opens in the run inspector (and the flow, when a
// blueprint is known): a dialog on a desktop, a full-height sheet on a phone.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BlaizioNw;
using BlaizioNw.Grid;
using BlaizioNw.Ui;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using Pawtrace.Data;
using Pawtrace.Usage;
using static NetWasm.UI.Html;

namespace Pawtrace.Views;

/// <summary>
/// A dashboard of AI usage over the runs in <see cref="Store"/>: figures, charts by model, the models,
/// notable runs and every run, filtered by time, model, agent and outcome. Fills the width it is given;
/// one column on a phone.
/// </summary>
public sealed partial class PtAiUsage : Component
{
    /// <summary>Where the runs are. Required.</summary>
    public IChatRunStore? Store { get; set; }

    /// <summary>The price list the costs were made with: its currency symbol is shown ("$" without it).</summary>
    public ChatPricing? Pricing { get; set; }

    /// <summary>The agent's blueprint by agent name, for the flow beside a run's waterfall; null shows the waterfall alone.</summary>
    public Func<string?, AgentBlueprint?>? Blueprints { get; set; }

    /// <summary>The time range at first. The last 7 days by default.</summary>
    public UsageRange Range { get; set; } = UsageRange.Last7Days;

    /// <summary>The UTC offset days and hours are counted in. The browser's by default.</summary>
    public TimeSpan? Offset { get; set; }

    /// <summary>Now (the end of the "last ..." ranges). The system clock by default.</summary>
    public Func<DateTimeOffset>? Clock { get; set; }

    /// <summary>The heading. "AI usage" by default.</summary>
    public string Title { get; set; } = "AI usage";

    /// <summary>The heading is the page's <c>h1</c> (true, the default) or an <c>h2</c> under the host's.</summary>
    public bool PageHeading { get; set; } = true;

    /// <summary>Runs per page of the run list. 25 by default.</summary>
    public int PageSize { get; set; } = 25;

    /// <summary>Below this viewport width (CSS pixels) a run opens in a full-height sheet rather than a dialog. 640 by default.</summary>
    public double SheetBelow { get; set; } = 640;

    /// <summary>The most runs a CSV export holds. 100,000 by default.</summary>
    public int ExportMaxRows { get; set; } = 100_000;

    /// <summary>While true, the dashboard shows <see cref="PendingText"/> instead of loading (the host is still filling the store).</summary>
    public Prop<bool> Pending { get; set; }

    /// <summary>What shows while <see cref="Pending"/>.</summary>
    public Prop<string?> PendingText { get; set; }

    /// <summary>Under the heading, after the range: a note of the host's (how the data was made).</summary>
    public Slot? Note { get; set; }

    /// <summary>The charts' options (the point count from which BzPlot draws).</summary>
    public PawtraceViewOptions? ViewOptions { get; set; }

    internal const string CardClasses = "flex min-w-0 flex-col overflow-hidden rounded-xl border border-border bg-card text-card-foreground shadow-xs";

    // 44px targets on a touch screen.
    internal const string TouchClasses = "pointer-coarse:min-h-11";

    protected override Node Build()
    {
        var store = Store ?? throw new InvalidOperationException("PtAiUsage needs a Store.");
        var s = new UsageState(this, store);
        OnCleanup(s.Dispose);

        return Div(
            Attr("data-slot", "ai-usage"),
            Attr("data-state", () => s.Pending() ? "pending" : s.State.Value),
            Splat(Attributes, "pt-ai-usage @container/usage flex w-full min-w-0 flex-col gap-4 sm:gap-6"),
            Header(s),
            Swap(s.BodyKey, key => key switch
            {
                "pending" => PendingBody(s),
                "loading" => LoadingBody(),
                "error" => ErrorBody(s),
                _ => Div(Class("flex min-w-0 flex-col gap-4 sm:gap-6"),
                    When(() => s.State.Value == "error", () => ErrorBanner(s)),
                    Swap(() => s.Summary.Value is { Totals.Runs: 0 } ? "empty" : "data", k => k == "empty"
                        ? EmptyBody(s)
                        : Div(Class("flex min-w-0 flex-col gap-4 sm:gap-6"),
                            Kpis(s),
                            Charts(s),
                            Notable(s),
                            AllRuns(s))),
                    ExportGrid(s)),
            }),
            Inspector(s));
    }

    // ---- the header: title, range, filters ----------------------------------------------------------

    private static readonly Segment[] RangeSegments = UsageText.Ranges.Select(r => new Segment(r.Key, r.Short) { AriaLabel = r.Long }).ToArray();

    private Node Header(UsageState s) => Div(
        Attr("data-slot", "usage-header"),
        Class("flex min-w-0 flex-col gap-3"),
        Div(Class("flex min-w-0 flex-wrap items-end justify-between gap-x-4 gap-y-3"),
            Div(Class("flex min-w-0 flex-col gap-1"),
                PageHeading
                    ? H1(Attr("data-slot", "usage-title"), Class("text-2xl font-semibold tracking-tight"), Title)
                    : H2(Attr("data-slot", "usage-title"), Class("text-xl font-semibold tracking-tight"), Title),
                P(Attr("data-slot", "usage-subtitle"), Class("text-sm text-muted-foreground"),
                    Span(Class("tabular-nums"), Text(s.Subtitle)),
                    When(() => s.State.Value == "loading" && s.Summary.Value is not null, () => Span(Attr("data-slot", "usage-updating"), Class("ms-2 inline-flex items-center gap-1.5 align-middle text-xs"),
                        new BzSpinner { Attributes = [Class("size-3")] }, "Updating"))),
                Note is { } note ? P(Class("text-xs text-pretty text-muted-foreground"), note) : Spread()),
            Div(Class("flex w-full min-w-0 items-center gap-2 @3xl/usage:w-auto"),
                new BzSegmentedControl
                {
                    Options = RangeSegments,
                    Value = s.RangeKey,
                    Label = "Time range",
                    Attributes = [Attr("data-slot", "usage-range"), Class("min-w-0 flex-1 [&_button]:flex-auto [&_button]:px-2 [&_button]:whitespace-nowrap @3xl/usage:flex-none @3xl/usage:[&_button]:px-3 pointer-coarse:h-12 pointer-coarse:[&_button]:h-11 pointer-coarse:[&_button]:min-w-11")],
                },
                new BzButton
                {
                    Variant = ButtonVariant.Outline,
                    Size = ButtonSize.Sm,
                    OnClick = () => s.FiltersOpen.Value = !s.FiltersOpen.Peek(),
                    Attributes =
                    [
                        Attr("data-slot", "usage-filters-toggle"),
                        Attr("aria-expanded", () => s.FiltersOpen.Value ? "true" : "false"),
                        Attr("aria-controls", "usage-filters"),
                        Class("shrink-0 gap-1.5 @3xl/usage:hidden pointer-coarse:h-11 pointer-coarse:min-w-11 pointer-coarse:px-3"),
                    ],
                    ChildContent = new Slot(() => new Content[]
                    {
                        new BzIcon { Icon = BzGlyphs.Adjustments, Attributes = [Class("size-4")] },
                        // Under ~22rem the range and this button share one row: the word goes (screen readers keep it).
                        Span(Class("@max-[22rem]/usage:sr-only"), "Filters"),
                        When(() => s.FilterCount() > 0, () => Span(Attr("data-slot", "usage-filter-count"),
                            Class("inline-flex size-5 items-center justify-center rounded-full bg-primary text-[11px] font-medium text-primary-foreground tabular-nums"),
                            Text(() => s.FilterCount().ToString(CultureInfo.InvariantCulture)))),
                    }),
                })),
        When(() => s.RangeKey.Value == "custom", () => CustomRange(s)),
        Filters(s));

    private static Node CustomRange(UsageState s) => Div(
        Attr("data-slot", "usage-custom-range"),
        Class("flex min-w-0 flex-wrap items-end gap-3 rounded-xl border border-border bg-muted/30 p-3"),
        Label(Class("flex min-w-0 flex-col gap-1.5 text-xs font-medium text-muted-foreground"), "From",
            new BzInputDate { Value = s.CustomFrom, Attributes = [Attr("data-slot", "usage-from"), Class("w-40 pointer-coarse:[&_input]:h-11")] }),
        Label(Class("flex min-w-0 flex-col gap-1.5 text-xs font-medium text-muted-foreground"), "To",
            new BzInputDate { Value = s.CustomTo, Attributes = [Attr("data-slot", "usage-to"), Class("w-40 pointer-coarse:[&_input]:h-11")] }),
        Span(Class("pb-2 text-xs text-muted-foreground"), Text(() => "Whole days, " + UsageText.Zone(s.Offset))));

    private static Node Filters(UsageState s) => Div(
        Attr("id", "usage-filters"),
        Attr("data-slot", "usage-filters"),
        Attr("role", "group"),
        Attr("aria-label", "Filters"),
        Class(() => (s.FiltersOpen.Value ? "grid" : "hidden") +
            " min-w-0 grid-cols-1 gap-2 rounded-xl border border-border bg-muted/30 p-3 min-[30rem]:grid-cols-2 @3xl/usage:flex @3xl/usage:flex-wrap @3xl/usage:items-center @3xl/usage:rounded-none @3xl/usage:border-0 @3xl/usage:bg-transparent @3xl/usage:p-0"),
        FilterSelect(s, "model", "Model", "All models", s.Model, () => s.Facets.Value?.Models ?? Array.Empty<string>(), m => m),
        FilterSelect(s, "agent", "Agent", "All agents", s.Agent, () => s.Facets.Value?.Agents ?? Array.Empty<string>(), a => a),
        FilterSelect(s, "outcome", "Outcome", "All outcomes", s.Outcome, () => new[] { "done", "error", "stopped", "blocked" },
            o => UsageText.OutcomeWord(ParseOutcome(o) ?? RunRecordOutcome.Done)),
        FilterSelect(s, "bucket", "Granularity", "Auto", s.BucketChoice, () => new[] { "hour", "day", "week" }, b => char.ToUpperInvariant(UsageText.BucketWord(BucketOf(b))[0]) + UsageText.BucketWord(BucketOf(b)).Substring(1)),
        When(() => s.FilterCount() > 0, () => new BzButton
        {
            Variant = ButtonVariant.Ghost,
            Size = ButtonSize.Sm,
            OnClick = s.ClearFilters,
            Attributes = [Attr("data-slot", "usage-clear-filters"), Class("justify-self-start text-muted-foreground pointer-coarse:h-11")],
            ChildContent = new Slot(() => new Content[] { new BzIcon { Icon = BzGlyphs.X, Attributes = [Class("size-4")] }, "Clear filters" }),
        }.Render()));

    private static ChatUsageBucket BucketOf(string key) => key switch
    {
        "hour" => ChatUsageBucket.Hour,
        "week" => ChatUsageBucket.Week,
        _ => ChatUsageBucket.Day,
    };

    internal static RunRecordOutcome? ParseOutcome(string? key) => key switch
    {
        "done" => RunRecordOutcome.Done,
        "error" => RunRecordOutcome.Error,
        "stopped" => RunRecordOutcome.Stopped,
        "blocked" => RunRecordOutcome.Blocked,
        _ => null,
    };

    // A select whose first item is "all" (the value "all").
    private static Node FilterSelect(UsageState s, string key, string label, string all, Signal<string?> value, Func<IReadOnlyList<string>> options, Func<string, string> name) =>
        Div(Attr("data-filter", key), Class("flex min-w-0 flex-col gap-1 @3xl/usage:w-44"),
            Span(Class("text-xs font-medium text-muted-foreground @3xl/usage:sr-only"), label),
            new BzSelect
            {
                Value = value,
                ChildContent = new Slot(() => new Content[]
                {
                    new BzSelectTrigger
                    {
                        AriaLabel = label,
                        Attributes = [Attr("data-slot", "usage-filter-" + key), Class("w-full min-w-0 bg-background pointer-coarse:h-11")],
                        ChildContent = new Slot(() => new BzSelectValue { Placeholder = all }),
                    },
                    new BzSelectContent
                    {
                        ChildContent = new Slot(() => new Content[]
                        {
                            new BzSelectItem { Value = "all", ChildContent = new Slot(() => all) },
                            Each(options, o => o, o => new BzSelectItem { Value = o, ChildContent = new Slot(() => name(o)) }.Render()),
                        }),
                    },
                }),
            });

    // ---- states -------------------------------------------------------------------------------------

    private static Node PendingBody(UsageState s) => Div(
        Attr("data-slot", "usage-pending"),
        Attr("role", "status"),
        Class(CardClasses + " items-center justify-center gap-3 px-6 py-16 text-center"),
        new BzSpinner { Attributes = [Class("size-5 text-primary")] },
        P(Class("text-sm text-muted-foreground tabular-nums"), Text(() => s.Owner.PendingText.Value ?? "Loading runs…")));

    private static Node LoadingBody() => Div(
        Attr("data-slot", "usage-loading"),
        Attr("role", "status"),
        Attr("aria-label", "Loading usage"),
        Class("flex min-w-0 flex-col gap-4 sm:gap-6"),
        Div(Class("grid min-w-0 grid-cols-2 gap-3 @2xl/usage:grid-cols-4"),
            Spread(Enumerable.Range(0, 8).Select(_ => (Content)new BzSkeleton { Attributes = [Class("h-[5.5rem] rounded-xl")] }.Render()).ToArray())),
        Div(Class("grid min-w-0 gap-4 sm:gap-6 @4xl/usage:grid-cols-2"),
            Spread(Enumerable.Range(0, 2).Select(_ => (Content)new BzSkeleton { Attributes = [Class("h-80 rounded-xl")] }.Render()).ToArray())));

    private static Node ErrorBody(UsageState s) => Div(
        Attr("data-slot", "usage-error"),
        Class("flex min-w-0 flex-col items-start gap-3"),
        new BzAlert
        {
            Variant = AlertVariant.Destructive,
            ChildContent = new Slot(() => new Content[]
            {
                new BzIcon { Icon = BzGlyphs.AlertTriangle },
                new BzAlertTitle { ChildContent = new Slot(() => "The runs could not be loaded") },
                new BzAlertDescription { ChildContent = new Slot(() => P(Attr("data-slot", "usage-error-message"), Class("break-words"), Text(() => s.Error.Value ?? ""))) },
            }),
        },
        RetryButton(s));

    private static Node ErrorBanner(UsageState s) => Div(
        Attr("data-slot", "usage-error"),
        Attr("role", "alert"),
        Class("flex min-w-0 flex-wrap items-center gap-x-3 gap-y-2 rounded-xl border border-destructive/40 bg-destructive/5 px-4 py-3 text-sm"),
        new BzIcon { Icon = BzGlyphs.AlertTriangle, Attributes = [Class("size-4 shrink-0 text-destructive")] },
        Span(Class("min-w-0 flex-1 break-words"), Text(() => "Could not update: " + (s.Error.Value ?? ""))),
        RetryButton(s));

    private static Node RetryButton(UsageState s) => new BzButton
    {
        Variant = ButtonVariant.Outline,
        Size = ButtonSize.Sm,
        OnClick = s.Retry,
        Attributes = [Attr("data-slot", "usage-retry"), Class("gap-1.5 pointer-coarse:h-11")],
        ChildContent = new Slot(() => new Content[] { new BzIcon { Icon = BzGlyphs.Refresh, Attributes = [Class("size-4")] }, "Try again" }),
    }.Render();

    private static Node EmptyBody(UsageState s) => Div(
        Attr("data-slot", "usage-empty"),
        Class(CardClasses + " items-center gap-3 px-6 py-14 text-center"),
        Span(Class("flex size-11 items-center justify-center rounded-xl bg-primary/10 text-primary"), Attr("aria-hidden", "true"),
            new BzIcon { Icon = PtViewIcons.Stats, Attributes = [Class("size-5")] }),
        P(Class("text-base font-medium"), "No runs here"),
        P(Class("max-w-md text-sm text-pretty text-muted-foreground"), Text(() => s.FilterCount() > 0
            ? "No run in " + s.RangeWords() + " matches the filters."
            : (s.Facets.Value?.Count ?? 0) == 0
                ? "Runs appear here once your chat sessions record them (PtRunRecorder.Attach)."
                : "No run started in " + s.RangeWords() + ".")),
        Div(Class("flex flex-wrap justify-center gap-2"),
            When(() => s.FilterCount() > 0, () => new BzButton
            {
                Variant = ButtonVariant.Outline,
                OnClick = s.ClearFilters,
                Attributes = [Attr("data-slot", "usage-empty-clear"), Class(TouchClasses)],
                ChildContent = new Slot(() => "Clear filters"),
            }.Render()),
            When(() => s.RangeKey.Value != "90d" && (s.Facets.Value?.Count ?? 0) > 0, () => new BzButton
            {
                Variant = ButtonVariant.Outline,
                OnClick = () => s.RangeKey.Value = "90d",
                Attributes = [Attr("data-slot", "usage-empty-widen"), Class(TouchClasses)],
                ChildContent = new Slot(() => "Show the last 90 days"),
            }.Render())));

    // Renders the node for the current key, and again only when the key changes.
    internal static Content Swap(Func<string> key, Func<string, Node> render) => PtChatView.Swap(key, render);
}
