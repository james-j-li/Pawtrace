// The card a view of a chat reply sits in: a title bar (the kind's icon, the title, what the data is,
// "Copy data" and "Expand") above the view itself. The card resolves the spec's data (a loading state
// while it arrives), checks the spec against it and draws the view, or a compact error card that names
// what is wrong. Expand opens the view large: a dialog on a wide screen, a bottom sheet on a phone.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using BlaizioNw;
using BlaizioNw.Grid;
using BlaizioNw.Ui;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using Pawtrace.Data;
using static NetWasm.UI.Html;

namespace Pawtrace.Views;

/// <summary>
/// Draws one view spec (<see cref="ChartSpec"/>, <see cref="TableSpec"/>, <see cref="StatSpec"/>,
/// <see cref="TimelineSpec"/> or <see cref="ViewErrorSpec"/>) in a card. <see cref="PawtraceViews.Register"/>
/// puts it on a <c>ChatViews</c>; it can also be used on its own.
/// </summary>
public sealed class PtChatView : Component
{
    /// <summary>The spec to draw. Required.</summary>
    public object? Spec { get; set; }

    /// <summary>Where dataset ids are resolved.</summary>
    public IChatDataSource? Source { get; set; }

    public PawtraceViewOptions? Options { get; set; }

    internal const string CardClasses =
        "pt-view @container/view flex w-full min-w-0 flex-col overflow-hidden rounded-xl border border-border bg-card text-card-foreground shadow-xs data-[state=error]:border-destructive/40";

    // Touch screens get 44px targets.
    internal const string ActionClasses = "shrink-0 text-muted-foreground hover:text-foreground pointer-coarse:size-11";

    protected override Node Build()
    {
        var spec = Spec ?? throw new InvalidOperationException("PtChatView needs a Spec.");
        var options = Options ?? new PawtraceViewOptions();
        var source = Source;
        var kind = (spec is ViewErrorSpec error ? error.ViewKind : ViewKinds.Of(spec)) ?? "view";
        var title = TitleOf(spec, kind);
        var check = new Signal<ViewCheck?>(null);
        var dialogOpen = new Signal<bool>(false);
        var sheetOpen = new Signal<bool>(false);
        var copyText = new Signal<string?>(null);
        var copyNote = new Signal<ChatCsvResult?>(null);
        GridModel<int>? inlineGrid = null;

        // The check: at once for stats, timelines and errors; for a data view once its data has arrived.
        if (spec is ViewErrorSpec failed)
        {
            check.Value = new ViewCheck(spec, null, failed.Problems.Count > 0 ? failed.Problems : new[] { "The view could not be shown." });
        }
        else if (spec is IDataViewSpec)
        {
            var cts = new CancellationTokenSource();
            OnCleanup(cts.Cancel);
            _ = Resolve();

            async System.Threading.Tasks.Task Resolve()
            {
                ViewCheck result;
                try
                {
                    result = await ViewSpecValidator.CheckAsync(spec, source, cts.Token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex)
                {
                    result = new ViewCheck(spec, null, new[] { ex.Message });
                }

                if (!cts.IsCancellationRequested)
                {
                    Scheduler.Batch(() => check.Value = result);
                }
            }
        }
        else
        {
            check.Value = new ViewCheck(spec, null, ViewSpecValidator.Validate(spec, null));
        }

        string State() => check.Value is not { } c ? "loading" : c.Ok ? "ready" : "error";

        void Prepare()
        {
            if (copyText.Peek() is null && check.Peek() is { Ok: true } c)
            {
                var csv = Csv(c, inlineGrid, options.CopyMaxRows);
                copyNote.Value = csv;
                copyText.Value = csv.Text;
            }
        }

        void Expand()
        {
            var width = 1024d;
            try
            {
                width = Viewport().Width;
            }
            catch (NotSupportedException)
            {
            }

            if (width > 0 && width < options.SheetBelow)
            {
                sheetOpen.Value = true;
            }
            else
            {
                dialogOpen.Value = true;
            }
        }

        Content Body(bool expanded) => Swap(State, s => s switch
        {
            "loading" => Loading(options.LoadingLabel),
            "error" => ErrorBody(kind, check.Peek()!.Problems),
            _ => ViewBody(check.Peek()!, expanded, options, title, m =>
            {
                if (!expanded)
                {
                    inlineGrid = m;
                }
            }),
        });

        Node Copy() => new BaseCopyButton
        {
            AriaLabel = options.CopyLabel + ": " + title,
            CopiedLabel = options.CopiedLabel,
            Attributes =
            [
                Attr("data-slot", "pt-view-copy"),
                Attr("data-bz-copy-text", () => copyText.Value),
                On("pointerenter", Prepare),
                On("pointerdown", Prepare),
                On("focus", Prepare),
            ],
            RenderAs = new Slot<BzRenderProps>(p =>
            {
                var copied = BaseCopyButton.CurrentState;
                return new BzButton
                {
                    Variant = ButtonVariant.Ghost,
                    Size = ButtonSize.Sm,
                    Attributes = [Class("h-8 gap-1.5 px-2 " + ActionClasses + " pointer-coarse:w-auto pointer-coarse:min-w-11 pointer-coarse:px-3"), Attr("title", options.CopyLabel), Splat(p.Attributes)],
                    ChildContent = new Slot(() => new Content[]
                    {
                        Swap(() => copied?.Value == true ? "done" : "idle", s => new BzIcon { Icon = s == "done" ? BzGlyphs.Check : BzGlyphs.Copy, Attributes = [Class("size-4")] }.Render()),
                        Span(Attr("data-slot", "pt-view-copy-label"), Class("hidden text-xs @sm/view:inline"),
                            Text(() => copied?.Value == true
                                ? (copyNote.Value is { Truncated: true } note ? options.CopiedLabel + " " + note.Rows.ToString("N0", CultureInfo.InvariantCulture) + " rows" : options.CopiedLabel)
                                : options.CopyLabel)),
                    }),
                }.Render();
            }),
        }.Render();

        Node Bar() => Div(
            Attr("data-slot", "pt-view-bar"),
            Class("flex min-h-12 min-w-0 items-center gap-2.5 border-b border-border py-2 ps-3 pe-1.5"),
            Span(Class(() => "flex size-8 shrink-0 items-center justify-center rounded-lg " + (State() == "error" ? "bg-destructive/10 text-destructive" : "bg-primary/10 text-primary")),
                Attr("aria-hidden", "true"),
                new BzIcon { Icon = IconOf(spec, kind), Attributes = [Class("size-4")] }),
            Div(Class("flex min-w-0 flex-1 flex-col"),
                Span(Attr("data-slot", "pt-view-title"), Class("truncate text-sm leading-5 font-medium"), title),
                Span(Attr("data-slot", "pt-view-meta"), Class("truncate text-xs leading-4 text-muted-foreground"),
                    Text(() => check.Value is { } c ? Meta(c) : options.LoadingLabel + "…"))),
            When(() => State() == "ready", () => Div(Class("flex shrink-0 items-center gap-0.5"),
                Copy(),
                new BzButton
                {
                    Variant = ButtonVariant.Ghost,
                    Size = ButtonSize.IconSm,
                    OnClick = Expand,
                    Attributes = [Attr("data-slot", "pt-view-expand"), Attr("aria-label", options.ExpandLabel + ": " + title), Attr("title", options.ExpandLabel), Class(ActionClasses)],
                    ChildContent = new Slot(() => new BzIcon { Icon = PtViewIcons.Maximize, Attributes = [Class("size-4")] }),
                })));

        Node LargeHeader(bool sheet) => Div(
            Attr("data-slot", "pt-view-large-header"),
            Class("flex min-w-0 shrink-0 items-center gap-3 border-b border-border py-3 ps-4 " + (sheet ? "pe-2" : "pe-12")),
            Span(Class("flex size-9 shrink-0 items-center justify-center rounded-lg bg-primary/10 text-primary"), Attr("aria-hidden", "true"),
                new BzIcon { Icon = IconOf(spec, kind), Attributes = [Class("size-4.5")] }),
            Div(Class("flex min-w-0 flex-1 flex-col"),
                sheet
                    ? new BzDrawerTitle { Attributes = [Class("truncate text-base font-semibold")], ChildContent = new Slot(() => title) }.Render()
                    : new BzDialogTitle { Attributes = [Class("truncate text-base font-semibold")], ChildContent = new Slot(() => title) }.Render(),
                Span(Class("truncate text-xs text-muted-foreground"), Text(() => check.Value is { } c ? Meta(c) : ""))),
            sheet
                ? new BzDrawerClose
                {
                    Variant = ButtonVariant.Ghost,
                    Size = ButtonSize.Icon,
                    Attributes = [Attr("data-slot", "pt-view-large-close"), Attr("aria-label", "Close"), Class("size-11 shrink-0 rounded-full")],
                    ChildContent = new Slot(() => new BzIcon { Icon = BzGlyphs.X, Attributes = [Class("size-5")] }),
                }.Render()
                : Span(Class("hidden")));

        Node LargeBody() => Div(
            Attr("data-slot", "pt-view-large-body"),
            Attr("data-kind", kind),
            Class("flex min-h-0 min-w-0 flex-1 flex-col"),
            Body(expanded: true));

        return Div(
            Attr("data-slot", "pt-view"),
            Attr("data-kind", kind),
            Attr("data-state", State),
            Splat(Attributes, CardClasses),
            Bar(),
            Div(Attr("data-slot", "pt-view-body"), Class("flex min-w-0 flex-col"), Body(expanded: false)),
            new BzDialog
            {
                Open = dialogOpen,
                ChildContent = new Slot(() => new BzDialogContent
                {
                    CloseLabel = "Close",
                    Attributes =
                    [
                        Attr("data-slot", "pt-view-dialog"),
                        Attr("data-kind", kind),
                        Class("pt-view-dialog flex h-[min(88dvh,48rem)]! w-[min(76rem,calc(100vw-3rem))]! max-w-none! flex-col gap-0! overflow-hidden p-0! [&_.bz-dialog-close]:top-3.5 [&_.bz-dialog-close]:end-3.5"),
                    ],
                    ChildContent = new Slot(() => new Content[] { LargeHeader(sheet: false), LargeBody() }),
                }),
            },
            new BzDrawer
            {
                Open = sheetOpen,
                ChildContent = new Slot(() => new BzDrawerContent
                {
                    Side = PanelSide.Bottom,
                    ShowCloseButton = false,
                    Attributes =
                    [
                        Attr("data-slot", "pt-view-sheet"),
                        Attr("data-kind", kind),
                        Class("pt-view-sheet h-[92dvh]! max-h-[92dvh]! gap-0 pb-[env(safe-area-inset-bottom)] text-card-foreground"),
                    ],
                    ChildContent = new Slot(() => new Content[] { LargeHeader(sheet: true), LargeBody() }),
                }),
            });
    }

    // ---- what is drawn ------------------------------------------------------------------------------

    private static Node ViewBody(ViewCheck check, bool expanded, PawtraceViewOptions options, string title, Action<GridModel<int>> grid) => check.Spec switch
    {
        ChartSpec chart => PtChartBody.Build(chart, check.Data!, expanded, options, title),
        TableSpec table => PtTableBody.Build(table, check.Data!, expanded, title, grid),
        StatSpec stats => PtStatsBody.Build(stats, expanded),
        TimelineSpec timeline => PtTimelineBody.Build(timeline, expanded),
        _ => Div(Class("p-3 text-sm text-muted-foreground"), "This view is not available here"),
    };

    private static Node Loading(string label) => Div(
        Attr("data-slot", "pt-view-loading"),
        Attr("role", "status"),
        Class("flex h-56 min-w-0 flex-1 flex-col justify-end gap-3 p-4"),
        Div(Class("flex min-h-0 flex-1 items-end gap-2"), Attr("aria-hidden", "true"),
            Spread(new[] { 45, 70, 55, 85, 60, 95, 75, 50 }.Select(h => (Content)Div(
                Class("flex-1 animate-pulse rounded-sm bg-muted motion-reduce:animate-none"),
                Style("height:" + h.ToString(CultureInfo.InvariantCulture) + "%"))).ToArray())),
        Div(Class("flex items-center gap-2 text-xs text-muted-foreground"),
            new BzSpinner { Attributes = [Class("size-3.5")] },
            Span(label + "…")));

    private static Node ErrorBody(string kind, IReadOnlyList<string> problems) => Div(
        Attr("data-slot", "pt-view-error"),
        Attr("role", "alert"),
        Class("flex min-w-0 flex-col gap-1.5 px-3 py-3 text-sm"),
        Div(Class("flex items-center gap-1.5 font-medium text-destructive"),
            new BzIcon { Icon = BzGlyphs.AlertTriangle, Attributes = [Class("size-4 shrink-0")] },
            Span("This " + Noun(kind) + " could not be shown")),
        Ul(Class("flex list-disc flex-col gap-1 ps-5 text-xs text-pretty break-words text-muted-foreground marker:text-destructive/60"),
            Spread(problems.Select(p => (Content)Li(Attr("data-slot", "pt-view-problem"), p)).ToArray())));

    // ---- labels -------------------------------------------------------------------------------------

    internal static string Noun(string kind) => kind switch
    {
        ViewKinds.Chart => "chart",
        ViewKinds.Table => "table",
        ViewKinds.Stats => "summary",
        ViewKinds.Timeline => "timeline",
        _ => "view",
    };

    internal static string TitleOf(object spec, string kind)
    {
        var title = spec switch
        {
            ChartSpec c => c.Title,
            TableSpec t => t.Title,
            StatSpec s => s.Title,
            TimelineSpec l => l.Title,
            ViewErrorSpec e => e.Title,
            _ => null,
        };
        return string.IsNullOrWhiteSpace(title) ? char.ToUpperInvariant(Noun(kind)[0]) + Noun(kind).Substring(1) : title!;
    }

    private static Icon IconOf(object spec, string kind) => spec switch
    {
        ChartSpec { Kind: ChartKind.Bar } => PtViewIcons.BarChart,
        ChartSpec { Kind: ChartKind.Scatter } => PtViewIcons.Scatter,
        ViewErrorSpec => BzGlyphs.AlertTriangle,
        _ => kind switch
        {
            ViewKinds.Table => PtViewIcons.Table,
            ViewKinds.Stats => PtViewIcons.Stats,
            ViewKinds.Timeline => PtViewIcons.Timeline,
            _ => PtViewIcons.Chart,
        },
    };

    // The line under the title: what the data is.
    internal static string Meta(ViewCheck check)
    {
        if (!check.Ok)
        {
            return check.Problems.Count == 1 ? "1 problem" : check.Problems.Count.ToString(CultureInfo.InvariantCulture) + " problems";
        }

        string Rows(ChatDataset d) => d.RowCount.ToString("N0", CultureInfo.InvariantCulture) + (d.RowCount == 1 ? " row" : " rows") +
            (d.IsInline ? "" : " · " + (d.Title ?? d.Id));

        return check.Spec switch
        {
            ChartSpec c => ViewEnumConverter<ChartKind>.Name(c.Kind) switch { var k => char.ToUpperInvariant(k[0]) + k.Substring(1) } + " chart · " + Rows(check.Data!),
            TableSpec => Rows(check.Data!),
            StatSpec s => s.Stats.Count == 1 ? "1 figure" : s.Stats.Count.ToString(CultureInfo.InvariantCulture) + " figures",
            TimelineSpec t => PtTimelineBody.Range(t),
            _ => "",
        };
    }

    // ---- copy data ----------------------------------------------------------------------------------

    internal static ChatCsvResult Csv(ViewCheck check, GridModel<int>? grid, int maxRows)
    {
        switch (check.Spec)
        {
            case ChartSpec chart:
                return ChatCsv.Write(check.Data!, new[] { chart.X }.Concat(chart.Y).ToArray(), null, maxRows);
            case TableSpec table:
            {
                IReadOnlyList<int>? rows = null;
                if (grid is not null)
                {
                    var view = grid.ViewSourceIndexes;
                    var n = Math.Min(view.Length, maxRows + 1);
                    var picked = new int[n];
                    view.Slice(0, n).CopyTo(picked);
                    rows = view.Length > n ? new CappedRows(picked, view.Length) : picked;
                }

                return ChatCsv.Write(check.Data!, table.Columns, rows, maxRows);
            }

            case StatSpec stats:
            {
                var text = ChatCsv.Write(new[] { "Label", "Value", "Unit", "Change", "Compared with" }, stats.Stats.Select(s => (IReadOnlyList<string?>)new[]
                {
                    s.Label,
                    s.Value.ToString("R", CultureInfo.InvariantCulture),
                    s.Unit,
                    s.Delta?.ToString("R", CultureInfo.InvariantCulture),
                    s.DeltaLabel,
                }));
                return new ChatCsvResult(text, stats.Stats.Count, stats.Stats.Count);
            }

            case TimelineSpec timeline:
            {
                var items = PtTimelineBody.Sorted(timeline);
                var text = ChatCsv.Write(new[] { "Date", "Title", "Detail", "Tone" }, items.Select(i => (IReadOnlyList<string?>)new[]
                {
                    i.Date, i.Title, i.Detail, i.Tone is { } t ? ViewEnumConverter<ViewTone>.Name(t) : null,
                }));
                return new ChatCsvResult(text, items.Count, items.Count);
            }

            default:
                return new ChatCsvResult("", 0, 0);
        }
    }

    // The first rows of a long view, reporting the view's full length (so the CSV's note is right).
    private sealed class CappedRows(int[] rows, int total) : IReadOnlyList<int>
    {
        public int Count => total;

        public int this[int index] => rows[index];

        public IEnumerator<int> GetEnumerator() => ((IEnumerable<int>)rows).GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    // Renders the node for the current key, and again only when the key changes.
    internal static Content Swap(Func<string> key, Func<string, Node> render) => Each(() => new[] { key() }, k => k, render);
}
