using BlaizioNw;
using BlaizioNw.Ui;
using NetWasm.UI;
using NetWasm.UI.Testing;
using Pawtrace.Data;
using Pawtrace.Views;

namespace Pawtrace.Tests;

// One collection with ComponentTests: NetWasm.UI allows one live TestRenderer at a time, so the two must not run in parallel.
[Collection("Renderer")]
public class ViewRenderTests
{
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

    private static TestRenderer Render(Component c) => TestRenderer.Render(c, new Services().Add<IBzScripts>(new NoScripts()));

    private static InMemoryChatDataSource Source()
    {
        var n = 5_000;
        var t = new double[n];
        var v = new double[n];
        for (var i = 0; i < n; i++)
        {
            t[i] = DataTests.Ms(2026, 1, 1) + i * 60_000d;
            v[i] = Math.Sin(i / 50.0) * 10 + 20;
        }

        return new InMemoryChatDataSource()
            .Add(DataTests.Orders())
            .Add(new ChatDataset("sensor", [ChatColumn.Date("time", t, "Time"), ChatColumn.Number("value", v, "Temperature", "°C")]));
    }

    private static async Task Settle(TestRenderer r, Func<bool> done)
    {
        for (var i = 0; i < 200 && !done(); i++)
        {
            await Task.Delay(5);
            NetWasm.UI.Reactive.Scheduler.Flush();
        }
    }

    private static async Task<TestRenderer> Ready(object spec)
    {
        var r = Render(new PtChatView { Spec = spec, Source = Source() });
        try
        {
            await Settle(r, () => r.FindAll("[data-slot=pt-view]").FirstOrDefault()?.GetAttribute("data-state") is { } state && state != "loading");
            return r;
        }
        catch
        {
            r.Dispose();
            throw;
        }
    }

    [Fact]
    public void A_small_chart_resolves_its_data_and_draws_the_svg_chart() => OneThread.Run(async () =>
    {
        using var r = await Ready(new ChartSpec { Title = "Revenue by day", Dataset = "orders", X = "day", Y = ["revenue"], Kind = ChartKind.Bar });
        Assert.Equal("ready", r.Find("[data-slot=pt-view]").GetAttribute("data-state"));
        Assert.Equal("Revenue by day", r.Find("[data-slot=pt-view-title]").Text);
        Assert.Equal("Bar chart · 3 rows · Orders", r.Find("[data-slot=pt-view-meta]").Text);
        Assert.Equal("svg", r.Find("[data-slot=pt-chart]").GetAttribute("data-renderer"));
        Assert.Equal("Revenue (€)", r.Find("[data-slot=pt-chart-y-label]").Text);
        Assert.Equal("Day", r.Find("[data-slot=pt-chart-x-label]").Text);
        Assert.Single(r.FindAll("[data-slot=pt-view-copy]"));
        Assert.Single(r.FindAll("[data-slot=pt-view-expand]"));
    });

    [Fact]
    public void A_chart_of_many_points_uses_the_big_data_plot() => OneThread.Run(async () =>
    {
        using var r = await Ready(new ChartSpec { Dataset = "sensor", X = "time", Y = ["value"] });
        Assert.Equal("plot", r.Find("[data-slot=pt-chart]").GetAttribute("data-renderer"));
        Assert.Equal("5000", r.Find("[data-slot=pt-chart]").GetAttribute("data-points"));
        Assert.Single(r.FindAll("[data-slot=plot]"));
    });

    [Fact]
    public void A_failed_check_renders_a_compact_error_card_that_names_the_reason() => OneThread.Run(async () =>
    {
        using (var r = await Ready(new ChartSpec { Title = "Signups", Dataset = "orders", X = "day", Y = ["signups"] }))
        {
            Assert.Equal("error", r.Find("[data-slot=pt-view]").GetAttribute("data-state"));
            Assert.Equal("alert", r.Find("[data-slot=pt-view-error]").GetAttribute("role"));
            Assert.Contains("Unknown column \"signups\"", r.Find("[data-slot=pt-view-problem]").Text);
            Assert.Empty(r.FindAll("[data-slot=pt-view-copy]"));
            Assert.Empty(r.FindAll("[data-slot=pt-chart]"));
        }

        using (var missing = await Ready(new TableSpec { Dataset = "nope" }))
        {
            Assert.Equal("Unknown dataset \"nope\". Known datasets: orders, sensor.", missing.Find("[data-slot=pt-view-problem]").Text);
        }

        using var given = Render(new PtChatView { Spec = new ViewErrorSpec(ViewKinds.Chart, "Weekly signups", ["Bad arguments."]) });
        Assert.Equal("error", given.Find("[data-slot=pt-view]").GetAttribute("data-state"));
        Assert.Equal("chart", given.Find("[data-slot=pt-view]").GetAttribute("data-kind"));
        Assert.Equal("Weekly signups", given.Find("[data-slot=pt-view-title]").Text);
    });

    [Fact]
    public void A_table_draws_the_data_grid_with_the_specs_columns() => OneThread.Run(async () =>
    {
        using var r = await Ready(new TableSpec { Dataset = "orders", Columns = ["region", "revenue"], Sort = new TableSort { Column = "revenue", Descending = true } });
        Assert.Single(r.FindAll("[data-slot=pt-table]"));
        Assert.Equal("3 rows · Orders", r.Find("[data-slot=pt-view-meta]").Text);
    });

    [Fact]
    public void Stats_draw_up_to_four_figures_with_signed_changes()
    {
        using var r = Render(new PtChatView
        {
            Spec = new StatSpec
            {
                Stats =
                [
                    new StatItem { Label = "Revenue", Value = 182_400, Unit = "€", Delta = 0.042 },
                    new StatItem { Label = "Orders", Value = 1_204, Delta = -0.013, DeltaLabel = "vs November" },
                    new StatItem { Label = "Mean", Value = 21.37, Unit = "°C" },
                ],
            },
        });
        Assert.Equal(3, r.FindAll("[data-slot=pt-stat]").Count);
        Assert.Equal("€182.4K", r.FindAll("[data-slot=pt-stat-value]")[0].Text);
        Assert.Equal("+4.2%", r.FindAll("[data-slot=pt-stat-delta]")[0].Text.Trim());
        Assert.Equal("−1.3%", r.FindAll("[data-slot=pt-stat-delta]")[1].Text.Trim());
        Assert.Equal("negative", r.FindAll("[data-slot=pt-stat]")[1].GetAttribute("data-tone"));
        Assert.Equal("3 figures", r.Find("[data-slot=pt-view-meta]").Text);
    }

    [Fact]
    public void A_timeline_lists_items_in_date_order()
    {
        using var r = Render(new PtChatView
        {
            Spec = new TimelineSpec
            {
                Items =
                [
                    new TimelineItem { Date = "2026-11-03", Title = "Outage", Tone = ViewTone.Negative },
                    new TimelineItem { Date = "2026-03-01", Title = "Launch", Tone = ViewTone.Positive },
                ],
            },
        });
        Assert.Equal(["Launch", "Outage"], r.FindAll("[data-slot=pt-timeline-title]").Select(e => e.Text));
        Assert.Equal("2 events · Mar 1 – Nov 3, 2026", r.Find("[data-slot=pt-view-meta]").Text);
    }

    [Fact]
    public void Registering_puts_every_kind_on_a_chat_views_registry() => OneThread.Run(async () =>
    {
        var views = PawtraceViews.Register(new ChatViews(), Source());
        foreach (var kind in new[] { ViewKinds.Chart, ViewKinds.Table, ViewKinds.Stats, ViewKinds.Timeline, ViewKinds.Error })
        {
            Assert.True(views.Has(kind), kind);
        }

        using var r = Render(new BzChatView { Part = new ViewPart(ViewKinds.Stats, new StatSpec { Stats = [new StatItem { Label = "A", Value = 1 }] }), Views = views });
        Assert.Single(r.FindAll("[data-slot=pt-view]"));
        await Task.CompletedTask;
    });

    [Fact]
    public void Copy_data_writes_the_views_data_as_csv()
    {
        var check = new ViewCheck(new ChartSpec { Dataset = "orders", X = "day", Y = ["revenue"] }, DataTests.Orders(), []);
        Assert.Equal("Day,Revenue (€)\r\n2026-01-01,1200.5\r\n2026-01-02T08:30:00Z,980\r\n,\r\n", PtChatView.Csv(check, null, 100).Text);
        var stats = new ViewCheck(new StatSpec { Stats = [new StatItem { Label = "Revenue", Value = 1.5, Unit = "€" }] }, null, []);
        Assert.Equal("Label,Value,Unit,Change,Compared with\r\nRevenue,1.5,€,,\r\n", PtChatView.Csv(stats, null, 100).Text);
    }

    [Fact]
    public void Chart_data_is_ordered_complete_and_stacked_without_copying_what_is_already_right()
    {
        var x = new double[] { 3, 1, 2, double.NaN };
        var a = new double[] { 30, 10, double.NaN, 5 };
        var b = new double[] { 1, 2, 3, 4 };
        var ds = new ChatDataset("d", [ChatColumn.Number("x", x), ChatColumn.Number("a", a), ChatColumn.Number("b", b)]);

        var plain = ChartData.ForPlot(new ChartSpec { X = "x", Y = ["a", "b"] }, ds);
        Assert.Equal([1d, 3d], plain[0].X);
        Assert.Equal([10d, 30d], plain[0].Y);
        Assert.Equal([1d, 2d, 3d], plain[1].X);
        Assert.Equal([2d, 3d, 1d], plain[1].Y);

        var stacked = ChartData.ForPlot(new ChartSpec { X = "x", Y = ["a", "b"], Kind = ChartKind.Area, Stacked = true }, ds);
        Assert.Equal([10d, 0d, 30d], stacked[0].Y);
        Assert.Equal([12d, 3d, 31d], stacked[1].Y);
        Assert.Equal([1, 2, 0], ChartData.ForSvg(new ChartSpec { X = "x", Y = ["a"] }, ds));

        var sorted = new ChatDataset("s", [ChatColumn.Number("x", [1, 2, 2, 3]), ChatColumn.Number("y", [4, 5, 6, 7])]);
        var shared = ChartData.ForPlot(new ChartSpec { X = "x", Y = ["y"] }, sorted);
        Assert.Same(sorted.Column("x")!.NumberArray, shared[0].X);
        Assert.Same(sorted.Column("y")!.NumberArray, shared[0].Y);
    }
}
