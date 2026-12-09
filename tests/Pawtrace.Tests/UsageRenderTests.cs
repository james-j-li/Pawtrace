using System.Collections.Concurrent;
using System.Globalization;
using BlaizioNw;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using NetWasm.UI.Testing;
using Pawtrace.Demos;
using Pawtrace.Usage;
using Pawtrace.Views;

namespace Pawtrace.Tests;

// In the renderer collection: NetWasm.UI allows one live TestRenderer at a time.
[Collection("Renderer")]
public class UsageRenderTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);

    private sealed class NoScripts : IBzScripts
    {
        public IBzScriptHandle Create(string module, string function, BzArgs args) => new Handle();

        public void Call(string module, string function, BzArgs args)
        {
        }

        private sealed class Handle : IBzScriptHandle
        {
            public void Invoke(string method, BzArgs? args = null)
            {
            }

            public void Dispose()
            {
            }
        }
    }

    // The dashboard's loads yield before they start; in the browser that is the one UI thread. Here the
    // test runs on one thread too, with its continuations queued to it, so the fake DOM is never touched
    // from two threads at once.
    private sealed class OneThread : SynchronizationContext
    {
        private readonly BlockingCollection<(SendOrPostCallback Work, object? State)> _queue = new();

        public override void Post(SendOrPostCallback d, object? state) => _queue.Add((d, state));

        public static void Run(Func<Task> body)
        {
            var previous = Current;
            var context = new OneThread();
            SetSynchronizationContext(context);
            try
            {
                var task = body();
                task.ContinueWith(_ => context._queue.CompleteAdding(), TaskScheduler.Default);
                foreach (var (work, state) in context._queue.GetConsumingEnumerable())
                {
                    work(state);
                }

                task.GetAwaiter().GetResult();
            }
            finally
            {
                SetSynchronizationContext(previous);
            }
        }
    }

    // Throws until Fail is false.
    private sealed class FlakyStore(IChatRunStore inner) : IChatRunStore
    {
        public bool Fail { get; set; } = true;

        public event Action? Changed
        {
            add => inner.Changed += value;
            remove => inner.Changed -= value;
        }

        private void Check()
        {
            if (Fail)
            {
                throw new HttpRequestException("The run store is down.");
            }
        }

        public Task SaveAsync(ChatRunRecord record, CancellationToken ct = default) => inner.SaveAsync(record, ct);

        public Task<ChatRunRecord?> GetAsync(string id, CancellationToken ct = default) => inner.GetAsync(id, ct);

        public Task<ChatRunPage> QueryAsync(ChatRunQuery query, CancellationToken ct = default)
        {
            Check();
            return inner.QueryAsync(query, ct);
        }

        public Task<ChatUsageSummary> SummarizeAsync(ChatRunQuery query, ChatUsageBucket bucket, TimeSpan offset = default, CancellationToken ct = default)
        {
            Check();
            return inner.SummarizeAsync(query, bucket, offset, ct);
        }

        public Task<ChatRunFacets> FacetsAsync(CancellationToken ct = default)
        {
            Check();
            return inner.FacetsAsync(ct);
        }
    }

    private static InMemoryChatRunStore Store(int count = 20_000)
    {
        var store = new InMemoryChatRunStore();
        store.AddRange(UsageData.Generate(Now, count));
        return store;
    }

    private static PtAiUsage Usage(IChatRunStore store) => new()
    {
        Store = store,
        Pricing = UsageData.Pricing,
        Blueprints = AiUsageDemo.Blueprint,
        Clock = () => Now,
        Offset = TimeSpan.Zero,
    };

    private static TestRenderer Render(Component c) => TestRenderer.Render(c, new Services().Add<IBzScripts>(new NoScripts()));

    private static async Task Settle(Func<bool> done)
    {
        for (var i = 0; i < 400 && !done(); i++)
        {
            await Task.Delay(5);
            NetWasm.UI.Reactive.Scheduler.Flush();
        }
    }

    private static string? State(TestRenderer r) => r.FindAll("[data-slot=ai-usage]").FirstOrDefault()?.GetAttribute("data-state");

    private static string Kpi(TestRenderer r, string key) => r.FindAll($"[data-kpi={key}] [data-slot=pt-stat-value]").FirstOrDefault()?.Text.Trim() ?? "";

    private static async Task<TestRenderer> Ready(IChatRunStore store)
    {
        var r = Render(Usage(store));
        await Settle(() => State(r) == "ready" && r.FindAll("[data-slot=usage-runs][data-state=ready]").Count == 1);
        return r;
    }

    [Fact]
    public void The_dashboard_shows_the_figures_charts_models_lists_and_a_page_of_runs() => OneThread.Run(async () =>
    {
        var store = Store();
        using var r = await Ready(store);
        Assert.Equal("ready", State(r));

        var week = await store.QueryAsync(new ChatRunQuery { From = Now.AddDays(-7), To = Now, Take = 0 });
        Assert.Equal(week.Total.ToString("N0", CultureInfo.InvariantCulture), Kpi(r, "runs"));
        var kpis = r.FindAll("[data-kpi]");
        Assert.Equal(["runs", "error-rate", "input-tokens", "output-tokens", "cost", "cost-per-run", "p50", "p95"], kpis.Select(k => k.GetAttribute("data-kpi")));
        Assert.All(kpis, k => Assert.Matches(@"\d", k.Find("[data-slot=pt-stat-value]").Text));

        Assert.Equal(["tokens", "cost", "runs", "error-rate", "latency"], r.FindAll("[data-chart]").Select(c => c.GetAttribute("data-chart")));
        Assert.Equal(3, r.FindAll("[data-slot=usage-models] [data-model]").Count);
        Assert.Equal(["slowest", "costliest", "failures"], r.FindAll("[data-slot=usage-list]").Select(l => l.GetAttribute("data-list")));
        Assert.Equal(5, r.FindAll("[data-list=slowest] [data-slot=usage-list-run]").Count);
        Assert.StartsWith("1–25 of " + week.Total.ToString("N0", CultureInfo.InvariantCulture), r.Find("[data-slot=usage-page]").Text);
        Assert.Equal(25, r.FindAll("[data-slot=usage-run-card]").Count);
    });

    [Fact]
    public void A_new_range_and_the_next_page_query_the_store_again() => OneThread.Run(async () =>
    {
        var store = Store();
        using var r = await Ready(store);
        var week = Kpi(r, "runs");

        r.Click(r.Find("[data-slot=usage-range] [data-value=\"30d\"]"));
        await Settle(() => Kpi(r, "runs") is { Length: > 0 } k && k != week && r.FindAll("[data-slot=usage-runs][data-state=ready]").Count == 1);
        var month = await store.QueryAsync(new ChatRunQuery { From = new DateTimeOffset(Now.UtcDateTime.Date, TimeSpan.Zero).AddDays(-29), To = Now, Take = 0 });
        Assert.Equal(month.Total.ToString("N0", CultureInfo.InvariantCulture), Kpi(r, "runs"));

        r.Click(r.Find("[data-slot=usage-next]"));
        await Settle(() => r.Find("[data-slot=usage-page]").Text.StartsWith("26–50", StringComparison.Ordinal));
        Assert.StartsWith("26–50 of ", r.Find("[data-slot=usage-page]").Text);
    });

    [Fact]
    public void An_empty_store_says_how_runs_get_there() => OneThread.Run(async () =>
    {
        var r = Render(Usage(new InMemoryChatRunStore()));
        using (r)
        {
            await Settle(() => r.FindAll("[data-slot=usage-empty]").Count == 1);
            Assert.Contains("PtRunRecorder.Attach", r.Find("[data-slot=usage-empty]").Text);
            Assert.Empty(r.FindAll("[data-kpi]"));
        }
    });

    [Fact]
    public void A_failing_store_shows_its_error_and_Try_again_loads_it() => OneThread.Run(async () =>
    {
        var store = new FlakyStore(Store(2_000));
        var r = Render(Usage(store));
        using (r)
        {
            await Settle(() => r.FindAll("[data-slot=usage-error]").Count == 1);
            Assert.Contains("The run store is down.", r.Find("[data-slot=usage-error]").Text);

            store.Fail = false;
            r.Click(r.Find("[data-slot=usage-error] button"));
            await Settle(() => State(r) == "ready");
            Assert.Equal("ready", State(r));
            Assert.Equal(8, r.FindAll("[data-kpi]").Count);
        }
    });

    [Fact]
    public void While_the_host_is_pending_the_dashboard_waits() => OneThread.Run(async () =>
    {
        var pending = new Signal<bool>(true);
        var usage = Usage(Store(2_000));
        usage.Pending = new Prop<bool>((Func<bool>)(() => pending.Value));
        usage.PendingText = "Making runs…";
        var r = Render(usage);
        using (r)
        {
            await Settle(() => false);
            Assert.Contains("Making runs…", r.Find("[data-slot=usage-pending]").Text);
            Assert.Empty(r.FindAll("[data-kpi]"));

            pending.Value = false;
            await Settle(() => State(r) == "ready");
            Assert.Equal(8, r.FindAll("[data-kpi]").Count);
        }
    });
}
