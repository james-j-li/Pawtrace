// What the AI usage dashboard holds: the range and filters, what the store answered for them (the
// summary, the period before, the notable runs, a page of runs), and the open run. Loads run as tasks
// started by effects (an effect never touches the DOM); a newer load wins over an older one.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BlaizioNw.Grid;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using Pawtrace.Usage;
using static NetWasm.UI.Html;

namespace Pawtrace.Views;

internal sealed class UsageState : IDisposable
{
    private readonly IChatRunStore _store;
    private readonly Func<DateTimeOffset> _now;
    private int _load;
    private int _runsLoad;
    private bool _reloadPending;
    private string? _runsBase;
    private bool _disposed;

    public UsageState(PtAiUsage owner, IChatRunStore store)
    {
        Owner = owner;
        _store = store;
        _now = owner.Clock ?? (() => DateTimeOffset.UtcNow);
        Offset = owner.Offset ?? DateTimeOffset.Now.Offset;
        RangeKey = new Signal<string>(UsageText.Key(owner.Range));
        PageSize = Math.Max(5, Math.Min(500, owner.PageSize));
        Currency = owner.Pricing?.CurrencySymbol ?? "$";

        GridSource = new GridListSource<ChatRunRecord>(Array.Empty<ChatRunRecord>());
        Grid = new GridModel<ChatRunRecord>(GridSource, UsageGrid.Columns(this));
        Grid.Selection.Mode = GridSelectionMode.None;
        ExportSource = new GridListSource<ChatRunRecord>(Array.Empty<ChatRunRecord>());
        ExportModel = new GridModel<ChatRunRecord>(ExportSource, UsageGrid.ExportColumns());

        _store.Changed += OnStoreChanged;

        // The summary, the figures and the notable runs follow the range and the filters.
        var key = new Computed<string>(() => string.Join("|", RangeKey.Value, CustomFrom.Value, CustomTo.Value, Model.Value, Agent.Value, Outcome.Value,
            BucketChoice.Value, Reload.Value, owner.Pending.Value));
        _ = new Effect(() =>
        {
            _ = key.Value;
            if (!Pending())
            {
                StartLoad();
            }
        });

        // The page of runs also follows the search, the sort and the page; a new filter goes back to page 1.
        _ = new Effect(() =>
        {
            var page = PageIndex.Value;
            var runsBase = key.Value + "|" + Search.Value + "|" + Sort.Value + "|" + Descending.Value;
            if (_runsBase != runsBase)
            {
                _runsBase = runsBase;
                if (page != 0)
                {
                    PageIndex.Value = 0;
                    return;
                }
            }

            if (!Pending())
            {
                StartRunsLoad();
            }
        });

        // A header pressed in the grid sorts the store's runs (the grid sorts the page the same way).
        _ = new Effect(() =>
        {
            var sorts = Grid.Sorts.Value;
            var (sort, desc) = sorts.Count > 0 && UsageGrid.SortOf(sorts[0].ColumnId) is { } s ? (s, sorts[0].Descending) : (ChatRunSort.Started, true);
            if (Sort.Peek() != sort || Descending.Peek() != desc)
            {
                Sort.Value = sort;
                Descending.Value = desc;
            }
        });
    }

    public PtAiUsage Owner { get; }

    public TimeSpan Offset { get; }

    public int PageSize { get; }

    public string Currency { get; }

    // ---- the range and the filters (null or "all": no filter) --------------------------------------

    public Signal<string> RangeKey { get; }

    public Signal<DateTime?> CustomFrom { get; } = new(null);

    public Signal<DateTime?> CustomTo { get; } = new(null);

    public Signal<string?> Model { get; } = new(null);

    public Signal<string?> Agent { get; } = new(null);

    public Signal<string?> Outcome { get; } = new(null);

    /// <summary>"auto" (null), "hour", "day" or "week".</summary>
    public Signal<string?> BucketChoice { get; } = new(null);

    public Signal<bool> FiltersOpen { get; } = new(false);

    public Signal<int> Reload { get; } = new(0);

    public bool Pending() => Owner.Pending.Value;

    private static string? Picked(string? value) => value is { Length: > 0 } and not "all" ? value : null;

    public int FilterCount() =>
        (Picked(Model.Value) is null ? 0 : 1) + (Picked(Agent.Value) is null ? 0 : 1) + (Picked(Outcome.Value) is null ? 0 : 1);

    public void ClearFilters()
    {
        Scheduler.Batch(() =>
        {
            Model.Value = null;
            Agent.Value = null;
            Outcome.Value = null;
        });
    }

    public UsageRange Range() => UsageText.Parse(RangeKey.Value);

    public string RangeWords() => UsageText.Ranges.First(r => r.Key == RangeKey.Value).Long;

    /// <summary>The query of the range and the filters, now (untracked: read when a load starts).</summary>
    public ChatRunQuery Base()
    {
        var (from, to) = UsageText.Span(Range(), _now(), CustomFrom.Peek(), CustomTo.Peek(), Offset);
        return new ChatRunQuery
        {
            From = from,
            To = to,
            Model = Picked(Model.Peek()),
            Agent = Picked(Agent.Peek()),
            Outcome = PtAiUsage.ParseOutcome(Picked(Outcome.Peek())),
        };
    }

    // ---- what the store answered --------------------------------------------------------------------

    /// <summary>"loading", "ready" or "error".</summary>
    public Signal<string> State { get; } = new("loading");

    public Signal<string?> Error { get; } = new(null);

    public Signal<ChatRunFacets?> Facets { get; } = new(null);

    public Signal<ChatUsageSummary?> Summary { get; } = new(null);

    /// <summary>The totals of the period before, as long as this one.</summary>
    public Signal<ChatUsageTotals?> Previous { get; } = new(null);

    /// <summary>Counts the summaries loaded: the charts are drawn again for each.</summary>
    public Signal<int> Version { get; } = new(0);

    public Signal<IReadOnlyList<ChatRunRecord>> Slowest { get; } = new(Array.Empty<ChatRunRecord>());

    public Signal<IReadOnlyList<ChatRunRecord>> Costliest { get; } = new(Array.Empty<ChatRunRecord>());

    public Signal<IReadOnlyList<ChatRunRecord>> Failures { get; } = new(Array.Empty<ChatRunRecord>());

    public string BodyKey() => Pending() ? "pending" : Summary.Value is not null ? "ready" : State.Value == "error" ? "error" : "loading";

    public string Subtitle()
    {
        var summary = Summary.Value;
        _ = Version.Value;
        if (Pending() || summary is null)
        {
            return char.ToUpperInvariant(RangeWords()[0]) + RangeWords().Substring(1);
        }

        var runs = summary.Totals.Runs;
        return runs.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + (runs == 1 ? " run · " : " runs · ") + UsageText.SpanText(_span.From, _span.To, Offset) + " · " + UsageText.Zone(Offset);
    }

    private (DateTimeOffset From, DateTimeOffset To) _span;

    public void Retry()
    {
        Reload.Value = Reload.Peek() + 1;
        RunsReload.Value = RunsReload.Peek() + 1;
    }

    private void StartLoad() => _ = LoadAsync(++_load);

    // Started by an effect: the work runs after it (Task.Yield), so nothing it reads or writes (the
    // grid's signals, the version) becomes the effect's dependency.
    private async Task LoadAsync(int me)
    {
        await Task.Yield();
        if (me != _load || _disposed)
        {
            return;
        }

        State.Value = "loading";
        try
        {
            var q = Base();
            var bucket = UsageText.Bucket(BucketChoice.Peek() ?? "auto", q.To!.Value - q.From!.Value);
            var facets = await _store.FacetsAsync().ConfigureAwait(true);
            var summary = await _store.SummarizeAsync(q, bucket, Offset).ConfigureAwait(true);
            var previous = await _store.SummarizeAsync(q.Previous(), ChatUsageBucket.Week, Offset).ConfigureAwait(true);
            var slowest = await _store.QueryAsync(q with { Sort = ChatRunSort.Duration, Take = 5 }).ConfigureAwait(true);
            var costliest = await _store.QueryAsync(q with { Sort = ChatRunSort.Cost, Take = 5 }).ConfigureAwait(true);
            var failures = q.Outcome is null or RunRecordOutcome.Error
                ? (await _store.QueryAsync(q with { Outcome = RunRecordOutcome.Error, Take = 5 }).ConfigureAwait(true)).Items
                : Array.Empty<ChatRunRecord>();
            if (me != _load || _disposed)
            {
                return;
            }

            Scheduler.Batch(() =>
            {
                _span = (q.From!.Value, q.To!.Value);
                Facets.Value = facets;
                Summary.Value = summary;
                Previous.Value = previous.Totals;
                Slowest.Value = slowest.Items;
                Costliest.Value = costliest.Items.Where(r => r.Cost is not null).ToArray();
                Failures.Value = failures;
                Version.Value = Version.Peek() + 1;
                Error.Value = null;
                State.Value = "ready";
            });
        }
        catch (Exception ex)
        {
            if (me == _load && !_disposed)
            {
                Scheduler.Batch(() =>
                {
                    Error.Value = ex.Message;
                    State.Value = "error";
                });
            }
        }
    }

    // A run saved while the dashboard shows: once things are quiet for a moment, load again.
    private void OnStoreChanged()
    {
        if (_reloadPending || _disposed)
        {
            return;
        }

        _reloadPending = true;
        _ = Later();

        async Task Later()
        {
            await Task.Delay(400).ConfigureAwait(true);
            _reloadPending = false;
            if (!_disposed)
            {
                Scheduler.Batch(() => Reload.Value = Reload.Peek() + 1);
            }
        }
    }

    // ---- the page of runs ---------------------------------------------------------------------------

    public Signal<ChatRunPage?> Page { get; } = new(null);

    public Signal<int> PageIndex { get; } = new(0);

    public Signal<ChatRunSort> Sort { get; } = new(ChatRunSort.Started);

    public Signal<bool> Descending { get; } = new(true);

    public Signal<string> Search { get; } = new("");

    public Signal<int> RunsReload { get; } = new(0);

    /// <summary>"loading", "ready" or "error".</summary>
    public Signal<string> RunsState { get; } = new("loading");

    public GridListSource<ChatRunRecord> GridSource { get; }

    public GridModel<ChatRunRecord> Grid { get; }

    public GridListSource<ChatRunRecord> ExportSource { get; }

    public GridModel<ChatRunRecord> ExportModel { get; }

    /// <summary>What the export button says after a press.</summary>
    public Signal<string?> ExportNote { get; } = new(null);

    public ChatRunQuery RunsQuery() => Base() with
    {
        Text = Search.Peek().Trim() is { Length: > 0 } t ? t : null,
        Sort = Sort.Peek(),
        Descending = Descending.Peek(),
        Skip = PageIndex.Peek() * PageSize,
        Take = PageSize,
    };

    private void StartRunsLoad()
    {
        _ = RunsReload.Value;
        _ = LoadRunsAsync(++_runsLoad);
    }

    private async Task LoadRunsAsync(int me)
    {
        await Task.Yield();
        if (me != _runsLoad || _disposed)
        {
            return;
        }

        RunsState.Value = "loading";
        try
        {
            var page = await _store.QueryAsync(RunsQuery()).ConfigureAwait(true);
            if (me != _runsLoad || _disposed)
            {
                return;
            }

            Scheduler.Batch(() =>
            {
                Page.Value = page;
                GridSource.Reset(page.Items);
                RunsState.Value = "ready";
            });
        }
        catch (Exception ex)
        {
            if (me == _runsLoad && !_disposed)
            {
                Scheduler.Batch(() =>
                {
                    Error.Value = ex.Message;
                    RunsState.Value = "error";
                });
            }
        }
    }

    public int PageCount() => Page.Value is { } p ? Math.Max(1, (p.Total + PageSize - 1) / PageSize) : 1;

    public void GoToPage(int index) => PageIndex.Value = Math.Max(0, Math.Min(PageCount() - 1, index));

    /// <summary>Sorts the store's runs (the phone's sort menu); the grid's headers follow.</summary>
    public void SortBy(ChatRunSort sort, bool descending)
    {
        Grid.Sorts.Value = sort == ChatRunSort.Started && descending
            ? Array.Empty<GridSort>()
            : new[] { new GridSort(UsageGrid.ColumnOf(sort), descending) };
    }

    /// <summary>Downloads every run of the query (up to the export limit) as CSV, through the hidden export grid.</summary>
    public async Task ExportAsync()
    {
        ExportNote.Value = "Exporting…";
        try
        {
            var q = RunsQuery() with { Skip = 0, Take = Math.Max(1, Math.Min(ChatRunQuery.MaxTake, Owner.ExportMaxRows)) };
            var page = await _store.QueryAsync(q).ConfigureAwait(true);
            ExportSource.Reset(page.Items);
            ExportModel.ExportCsv("ai-usage-runs-" + _now().ToOffset(Offset).ToString("yyyyMMdd-HHmm", System.Globalization.CultureInfo.InvariantCulture) + ".csv");
            ExportSource.Reset(Array.Empty<ChatRunRecord>());
            ExportNote.Value = page.Items.Count < page.Total
                ? "Exported the first " + UsageText.Count(page.Items.Count) + " of " + UsageText.Count(page.Total)
                : "Exported " + UsageText.Count(page.Items.Count) + (page.Items.Count == 1 ? " run" : " runs");
        }
        catch (Exception ex)
        {
            ExportNote.Value = "Export failed: " + ex.Message;
        }
    }

    // ---- the open run -------------------------------------------------------------------------------

    public Signal<ChatRunRecord?> Open { get; } = new(null);

    /// <summary>The open run with its steps (from the store), once loaded.</summary>
    public Signal<ChatRunRecord?> Detail { get; } = new(null);

    public Signal<bool> DialogOpen { get; } = new(false);

    public Signal<bool> SheetOpen { get; } = new(false);

    private int _openLoad;

    public void OpenRun(ChatRunRecord record)
    {
        var width = 1024d;
        try
        {
            width = Viewport().Width;
        }
        catch (NotSupportedException)
        {
        }

        var me = ++_openLoad;
        Scheduler.Batch(() =>
        {
            Open.Value = record;
            Detail.Value = record.Steps is not null ? record : null;
            if (width > 0 && width < Owner.SheetBelow)
            {
                SheetOpen.Value = true;
            }
            else
            {
                DialogOpen.Value = true;
            }
        });

        if (record.Steps is null)
        {
            _ = Load();
        }

        async Task Load()
        {
            ChatRunRecord? full = null;
            try
            {
                full = await _store.GetAsync(record.Id).ConfigureAwait(true);
            }
            catch (Exception)
            {
                // The summary is shown without steps.
            }

            if (me == _openLoad && !_disposed)
            {
                Detail.Value = full ?? record with { Steps = Array.Empty<ChatRunStepRecord>() };
            }
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _store.Changed -= OnStoreChanged;
    }
}
