// The runs of the AI usage dashboard: the slowest, the costliest and the failed; every run, a page at
// a time (a data grid on a wide screen, cards on a narrow one); the CSV export.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BlaizioNw;
using BlaizioNw.Grid;
using BlaizioNw.Ui;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using Pawtrace.Usage;
using static NetWasm.UI.Html;

namespace Pawtrace.Views;

public sealed partial class PtAiUsage
{
    internal static readonly Icon DownloadIcon = new("""<path d="M4 17v2a2 2 0 0 0 2 2h12a2 2 0 0 0 2 -2v-2" /><path d="M7 11l5 5l5 -5" /><path d="M12 4l0 12" />""", IconKind.Outline);

    // ---- notable runs -------------------------------------------------------------------------------

    private static Node Notable(UsageState s) => Div(
        Attr("data-slot", "usage-notable"),
        Class("grid min-w-0 gap-4 sm:gap-6 @4xl/usage:grid-cols-3"),
        RunList(s, "slowest", "Slowest runs", "By duration", () => s.Slowest.Value, r => UsageText.Duration(r.DurationMs), "No runs."),
        RunList(s, "costliest", "Costliest runs", "By cost", () => s.Costliest.Value, r => UsageText.Money((double)(r.Cost ?? 0), s.Currency), "No priced runs."),
        RunList(s, "failures", "Recent failures", "Ended in an error", () => s.Failures.Value, r => UsageText.Duration(r.DurationMs), "No failures. Nice."));

    private static Node RunList(UsageState s, string key, string title, string meta, Func<IReadOnlyList<ChatRunRecord>> runs, Func<ChatRunRecord, string> metric, string empty) => Section(
        Attr("data-slot", "usage-list"),
        Attr("data-list", key),
        Attr("aria-labelledby", "usage-list-" + key),
        Class(CardClasses),
        CardHeader("usage-list-" + key, title, () => meta),
        Swap(() => s.Version.Value.ToString(CultureInfo.InvariantCulture), _ => runs() is { Count: > 0 } list
            ? Ul(Class("flex min-w-0 flex-col p-1.5"),
                Spread(list.Select(r => (Content)Li(Class("min-w-0"),
                    Button(
                        Attr("type", "button"),
                        Attr("data-slot", "usage-list-run"),
                        Attr("data-run-id", r.Id),
                        Class("flex w-full min-w-0 items-center gap-3 rounded-lg px-2.5 py-2 text-start outline-none transition-colors hover:bg-muted/60 focus-visible:ring-[3px] focus-visible:ring-ring/50 " + TouchClasses),
                        OnClick(() => s.OpenRun(r)),
                        Div(Class("flex min-w-0 flex-1 flex-col"),
                            Span(Class("truncate text-sm"), Attr("title", r.Title ?? r.Id), r.Error is { Length: > 0 } && key == "failures" ? r.Error : r.Title ?? r.Id),
                            Span(Class("truncate text-xs text-muted-foreground"), UsageText.When(r.StartedAt, s.Offset) + " · " + (r.Model ?? "no model"))),
                        Span(Class("shrink-0 text-sm font-medium tabular-nums " + (key == "failures" ? "text-destructive" : "")), metric(r))))).ToArray()))
            : P(Class("px-4 py-6 text-center text-sm text-muted-foreground"), empty)));

    // ---- every run ----------------------------------------------------------------------------------

    private static readonly (string Key, string Label, ChatRunSort Sort, bool Desc)[] SortOptions =
    [
        ("newest", "Newest first", ChatRunSort.Started, true),
        ("oldest", "Oldest first", ChatRunSort.Started, false),
        ("slowest", "Slowest first", ChatRunSort.Duration, true),
        ("costliest", "Costliest first", ChatRunSort.Cost, true),
        ("tokens", "Most tokens first", ChatRunSort.Tokens, true),
        ("tools", "Most tool calls first", ChatRunSort.ToolCalls, true),
    ];

    private Node AllRuns(UsageState s)
    {
        var sortKey = new Signal<string?>("newest");
        // The phone's sort menu and the grid's headers say the same thing.
        _ = new Effect(() =>
        {
            var (sort, desc) = (s.Sort.Value, s.Descending.Value);
            var key = SortOptions.FirstOrDefault(o => o.Sort == sort && o.Desc == desc).Key;
            if (key is not null && sortKey.Peek() != key)
            {
                sortKey.Value = key;
            }
        });
        _ = new Effect(() =>
        {
            if (sortKey.Value is { } key && SortOptions.FirstOrDefault(o => o.Key == key) is { Key: not null } o && (o.Sort != s.Sort.Peek() || o.Desc != s.Descending.Peek()))
            {
                s.SortBy(o.Sort, o.Desc);
            }
        });

        string Range()
        {
            if (s.Page.Value is not { Total: > 0 } page)
            {
                return s.RunsState.Value == "loading" ? "Loading runs…" : "No runs";
            }

            var first = s.PageIndex.Value * s.PageSize + 1;
            var last = Math.Min(page.Total, first + page.Items.Count - 1);
            return first.ToString("N0", CultureInfo.InvariantCulture) + "–" + last.ToString("N0", CultureInfo.InvariantCulture) + " of " + page.Total.ToString("N0", CultureInfo.InvariantCulture);
        }

        return Section(
            Attr("data-slot", "usage-runs"),
            Attr("aria-labelledby", "usage-runs-title"),
            Attr("data-state", () => s.RunsState.Value),
            Class(CardClasses),
            CardHeader("usage-runs-title", "All runs", () => s.Page.Value is { } p ? p.Total.ToString("N0", CultureInfo.InvariantCulture) + (p.Total == 1 ? " run matches" : " runs match") : "Loading…"),
            Div(Class("flex min-w-0 flex-wrap items-center gap-2 border-b border-border px-3 py-2.5 sm:px-4"),
                Div(Class("relative min-w-0 flex-1 basis-56"),
                    new BzIcon { Icon = BzGlyphs.Search, Attributes = [Class("pointer-events-none absolute top-1/2 left-2.5 size-4 -translate-y-1/2 text-muted-foreground")] },
                    new BzInputText
                    {
                        Value = s.Search,
                        Type = "search",
                        DebounceDelay = 250,
                        Placeholder = "Search question, id, error, tag",
                        Attributes = [Attr("data-slot", "usage-search"), Attr("aria-label", "Search runs"), Class("w-full ps-8 pointer-coarse:h-11")],
                    }),
                Div(Attr("data-slot", "usage-sort"), Class("min-w-0 basis-44 @4xl/usage:hidden"),
                    new BzSelect
                    {
                        Value = sortKey,
                        ChildContent = new Slot(() => new Content[]
                        {
                            new BzSelectTrigger { AriaLabel = "Sort runs", Attributes = [Attr("data-slot", "usage-sort-trigger"), Class("w-full pointer-coarse:h-11")], ChildContent = new Slot(() => new BzSelectValue()) },
                            new BzSelectContent
                            {
                                ChildContent = new Slot(() => SortOptions.Select(o => (Content)new BzSelectItem { Value = o.Key, ChildContent = new Slot(() => o.Label) }).ToArray()),
                            },
                        }),
                    }),
                new BzButton
                {
                    Variant = ButtonVariant.Outline,
                    Size = ButtonSize.Sm,
                    OnClick = () => _ = s.ExportAsync(),
                    Disabled = new Prop<bool>(() => s.Page.Value is not { Total: > 0 } || s.ExportNote.Value == "Exporting…"),
                    Attributes = [Attr("data-slot", "usage-export"), Attr("title", "Download the runs that match as CSV"), Class("shrink-0 gap-1.5 pointer-coarse:h-11 pointer-coarse:px-3")],
                    ChildContent = new Slot(() => new Content[] { new BzIcon { Icon = DownloadIcon, Attributes = [Class("size-4")] }, "Export CSV" }),
                },
                When(() => s.ExportNote.Value is not null, () => Span(Attr("data-slot", "usage-export-note"), Attr("role", "status"), Class("basis-full text-xs text-muted-foreground @2xl/usage:basis-auto"),
                    Text(() => s.ExportNote.Value ?? "")))),
            // Wide: the grid, scrolling inside its box. Narrow: cards.
            Div(Attr("data-slot", "usage-grid"), Class("hidden h-[34rem] min-w-0 @4xl/usage:block"),
                new BzDataGrid<ChatRunRecord>
                {
                    Model = s.Grid,
                    Toolbar = false,
                    StatusBar = false,
                    AriaLabel = "Runs",
                    Empty = new Slot(() => Span(Class("text-sm text-muted-foreground"), "No run matches.")),
                }),
            Div(Attr("data-slot", "usage-cards"), Class("min-w-0 @4xl/usage:hidden"),
                Swap(() => s.Page.Value is { Items.Count: > 0 } ? "list" : s.RunsState.Value == "loading" ? "loading" : "empty", k => k switch
                {
                    "list" => Ul(Attr("aria-label", "Runs"), Class("flex min-w-0 flex-col divide-y divide-border"),
                        Each(() => s.Page.Value?.Items ?? Array.Empty<ChatRunRecord>(), r => r.Id, r => RunCard(s, r))),
                    "loading" => Div(Class("flex items-center justify-center gap-2 px-4 py-8 text-sm text-muted-foreground"), new BzSpinner { Attributes = [Class("size-4")] }, "Loading runs…"),
                    _ => P(Class("px-4 py-8 text-center text-sm text-muted-foreground"), "No run matches."),
                })),
            Div(Attr("data-slot", "usage-pager"), Class("flex min-w-0 items-center justify-between gap-2 border-t border-border px-3 py-2 sm:px-4"),
                new BzButton
                {
                    Variant = ButtonVariant.Ghost,
                    Size = ButtonSize.Sm,
                    OnClick = () => s.GoToPage(s.PageIndex.Peek() - 1),
                    Disabled = new Prop<bool>(() => s.PageIndex.Value == 0),
                    Attributes = [Attr("data-slot", "usage-prev"), Attr("aria-label", "Previous page"), Class("gap-1 pointer-coarse:h-11 pointer-coarse:min-w-11")],
                    ChildContent = new Slot(() => new Content[] { new BzIcon { Icon = BzGlyphs.ChevronLeft, Attributes = [Class("size-4")] }, Span(Class("max-[30rem]:sr-only"), "Previous") }),
                },
                Span(Attr("data-slot", "usage-page"), Attr("aria-live", "polite"), Class("truncate text-xs text-muted-foreground tabular-nums"), Text(Range)),
                new BzButton
                {
                    Variant = ButtonVariant.Ghost,
                    Size = ButtonSize.Sm,
                    OnClick = () => s.GoToPage(s.PageIndex.Peek() + 1),
                    Disabled = new Prop<bool>(() => s.PageIndex.Value >= s.PageCount() - 1),
                    Attributes = [Attr("data-slot", "usage-next"), Attr("aria-label", "Next page"), Class("gap-1 pointer-coarse:h-11 pointer-coarse:min-w-11")],
                    ChildContent = new Slot(() => new Content[] { Span(Class("max-[30rem]:sr-only"), "Next"), new BzIcon { Icon = BzGlyphs.ChevronRight, Attributes = [Class("size-4")] } }),
                }));
    }

    private static Node RunCard(UsageState s, ChatRunRecord r) => Li(Class("min-w-0"),
        Button(
            Attr("type", "button"),
            Attr("data-slot", "usage-run-card"),
            Attr("data-run-id", r.Id),
            Class("flex w-full min-w-0 flex-col gap-1 px-4 py-3 text-start outline-none transition-colors hover:bg-muted/60 focus-visible:bg-muted/60 " + TouchClasses),
            OnClick(() => s.OpenRun(r)),
            Div(Class("flex min-w-0 items-center gap-2"),
                Span(Class("min-w-0 flex-1 truncate text-sm font-medium"), r.Title ?? r.Id),
                OutcomeBadge(r.Outcome)),
            Span(Class("truncate text-xs text-muted-foreground"), UsageText.When(r.StartedAt, s.Offset) + " · " + (r.Agent ?? "no agent") + " · " + (r.Model ?? "no model")),
            Span(Class("flex min-w-0 flex-wrap gap-x-3 text-xs tabular-nums"),
                Span(UsageText.Duration(r.DurationMs)),
                Span(UsageText.Count(r.TotalTokens) + " tokens"),
                Span(r.Cost is { } c ? UsageText.Money((double)c, s.Currency) : "no price"),
                Span(r.ToolCalls == 1 ? "1 tool" : r.ToolCalls.ToString(CultureInfo.InvariantCulture) + " tools"))));

    internal static Node OutcomeBadge(RunRecordOutcome outcome) => new BzBadge
    {
        Variant = outcome switch
        {
            RunRecordOutcome.Error => BadgeVariant.Destructive,
            RunRecordOutcome.Blocked => BadgeVariant.Warning,
            RunRecordOutcome.Stopped => BadgeVariant.Outline,
            _ => BadgeVariant.Secondary,
        },
        Attributes = [Attr("data-outcome", ViewEnumConverter<RunRecordOutcome>.Name(outcome)), Class("shrink-0")],
        ChildContent = new Slot(() => UsageText.OutcomeWord(outcome)),
    }.Render();

    // The export's grid: never seen, raw columns (ISO times, milliseconds, plain numbers); it holds rows only while it writes a file.
    private static Node ExportGrid(UsageState s) => Div(
        Attr("data-slot", "usage-export-grid"),
        Attr("aria-hidden", "true"),
        Class("hidden"),
        new BzDataGrid<ChatRunRecord> { Model = s.ExportModel, Toolbar = false, StatusBar = false, Animate = false, AriaLabel = "Export" });
}

/// <summary>The run grid's columns and how they map to the store's sorts.</summary>
internal static class UsageGrid
{
    public static ChatRunSort? SortOf(string columnId) => columnId switch
    {
        "started" => ChatRunSort.Started,
        "duration" => ChatRunSort.Duration,
        "cost" => ChatRunSort.Cost,
        "tokens" => ChatRunSort.Tokens,
        "model" => ChatRunSort.Model,
        "agent" => ChatRunSort.Agent,
        "outcome" => ChatRunSort.Outcome,
        "tools" => ChatRunSort.ToolCalls,
        _ => null,
    };

    public static string ColumnOf(ChatRunSort sort) => sort switch
    {
        ChatRunSort.Duration => "duration",
        ChatRunSort.Cost => "cost",
        ChatRunSort.Tokens => "tokens",
        ChatRunSort.Model => "model",
        ChatRunSort.Agent => "agent",
        ChatRunSort.Outcome => "outcome",
        ChatRunSort.ToolCalls => "tools",
        _ => "started",
    };

    public static IReadOnlyList<GridColumn<ChatRunRecord>> Columns(UsageState s)
    {
        var offset = s.Offset;
        var currency = s.Currency;
        GridColumn<ChatRunRecord> Fixed(GridColumn<ChatRunRecord> c, double width, bool sortable = true) => new(c)
        {
            Width = width,
            Sortable = sortable,
            Filterable = false,
            Reorderable = false,
        };

        return
        [
            new GridColumn<ChatRunRecord>(GridColumns.Date<ChatRunRecord>("started", "Started", r => r.StartedAt.ToOffset(offset).DateTime, "MMM d, HH:mm:ss"))
            {
                Width = 150,
                Filterable = false,
                Reorderable = false,
                Pin = GridPin.Left,
                // The run opens from its first cell: a button, so a keyboard reaches it too.
                Cell = ctx =>
                {
                    var text = ctx.Bind(r => UsageText.When(r.StartedAt, offset), "");
                    var id = ctx.Bind(r => r.Id, "");
                    return Button(
                        Attr("type", "button"),
                        Attr("data-slot", "usage-grid-open"),
                        Attr("data-run-id", () => id()),
                        Attr("aria-label", () => "Open run " + id()),
                        Class("inline-flex h-full w-full min-w-0 items-center gap-1.5 truncate text-start font-medium text-primary underline-offset-4 outline-none hover:underline focus-visible:underline"),
                        OnClick(() =>
                        {
                            var i = ctx.SourceIndex.Value;
                            if (i >= 0 && i < ctx.Model.Source.Count)
                            {
                                s.OpenRun(ctx.Model.Source[i]);
                            }
                        }),
                        Text(text));
                },
            },
            Fixed(GridColumns.Text<ChatRunRecord>("title", "Question", r => r.Title ?? r.Id), 400, sortable: false),
            Fixed(GridColumns.Status<ChatRunRecord>("outcome", "Outcome", r => UsageText.OutcomeWord(r.Outcome), o => o switch
            {
                "Error" => "negative",
                "Blocked" => "warning",
                "Stopped" => "off",
                _ => null,
            }), 108),
            Fixed(GridColumns.Text<ChatRunRecord>("agent", "Agent", r => r.Agent), 130),
            Fixed(GridColumns.Text<ChatRunRecord>("model", "Model", r => r.Model), 180),
            Fixed(GridColumns.Number<ChatRunRecord>("duration", "Duration (s)", r => r.DurationMs / 1000, "N1"), 112),
            Fixed(GridColumns.Number<ChatRunRecord>("tokens", "Tokens", r => r.TotalTokens, "N0"), 104),
            Fixed(GridColumns.Number<ChatRunRecord>("cost", "Cost", r => r.Cost is { } c ? (double)c : double.NaN, UsageText.CostFormat(currency)), 104),
            Fixed(GridColumns.Number<ChatRunRecord>("tools", "Tools", r => r.ToolCalls, "N0"), 80),
        ];
    }

    public static IReadOnlyList<GridColumn<ChatRunRecord>> ExportColumns()
    {
        static string N(double v) => v.ToString("R", CultureInfo.InvariantCulture);
        return
        [
            GridColumns.Text<ChatRunRecord>("id", "id", r => r.Id),
            GridColumns.Text<ChatRunRecord>("started", "started", r => r.StartedAt.ToString("o", CultureInfo.InvariantCulture)),
            GridColumns.Text<ChatRunRecord>("duration_ms", "duration_ms", r => N(Math.Round(r.DurationMs))),
            GridColumns.Text<ChatRunRecord>("agent", "agent", r => r.Agent),
            GridColumns.Text<ChatRunRecord>("model", "model", r => r.Model),
            GridColumns.Text<ChatRunRecord>("models", "models", r => string.Join(";", r.Models.Select(m => m.Model))),
            GridColumns.Text<ChatRunRecord>("input_tokens", "input_tokens", r => r.InputTokens.ToString(CultureInfo.InvariantCulture)),
            GridColumns.Text<ChatRunRecord>("output_tokens", "output_tokens", r => r.OutputTokens.ToString(CultureInfo.InvariantCulture)),
            GridColumns.Text<ChatRunRecord>("cached_input_tokens", "cached_input_tokens", r => r.CachedInputTokens.ToString(CultureInfo.InvariantCulture)),
            GridColumns.Text<ChatRunRecord>("cost", "cost", r => r.Cost?.ToString("0.######", CultureInfo.InvariantCulture)),
            GridColumns.Text<ChatRunRecord>("outcome", "outcome", r => ViewEnumConverter<RunRecordOutcome>.Name(r.Outcome)),
            GridColumns.Text<ChatRunRecord>("tool_calls", "tool_calls", r => r.ToolCalls.ToString(CultureInfo.InvariantCulture)),
            GridColumns.Text<ChatRunRecord>("steps", "steps", r => r.StepCount.ToString(CultureInfo.InvariantCulture)),
            GridColumns.Text<ChatRunRecord>("title", "title", r => r.Title),
            GridColumns.Text<ChatRunRecord>("error", "error", r => r.Error),
        ];
    }
}
