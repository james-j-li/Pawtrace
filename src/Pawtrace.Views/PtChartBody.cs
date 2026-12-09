// A chart view: BzPlot (WebGL, level of detail, zoom and pan) for many points or a large view, else
// BlaizioNw's SVG chart sized to its box, so its axis labels stay 11px on a phone. Series colours are
// the theme's --chart-1..5.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BlaizioNw.Plot;
using BlaizioNw.Ui;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using Pawtrace.Data;
using static NetWasm.UI.Html;

namespace Pawtrace.Views;

internal static class PtChartBody
{
    public static Node Build(ChartSpec spec, ChatDataset data, bool expanded, PawtraceViewOptions options, string title)
    {
        var x = data.Column(spec.X)!;
        var ys = spec.Y.Select(n => data.Column(n)!).ToList();
        var unit = spec.Unit ?? ys[0].Unit;
        var usePlot = x.IsNumeric && (expanded || ChartData.Points(spec, data) >= options.PlotThreshold);
        var box = expanded
            ? "flex min-h-0 min-w-0 flex-1 flex-col gap-2 px-3 pt-3 pb-4 sm:px-5"
            : "flex h-72 min-w-0 flex-col gap-1.5 px-3 pt-2.5 pb-3";

        if (usePlot)
        {
            return Div(
                Attr("data-slot", "pt-chart"),
                Attr("data-renderer", "plot"),
                Attr("data-points", ChartData.Points(spec, data).ToString(CultureInfo.InvariantCulture)),
                Class(box + " pt-chart-plot"),
                new BzPlot
                {
                    Model = PlotModelFor(spec, data, x, ys, unit, expanded),
                    Legend = ys.Count > 1 || expanded,
                    AriaLabel = title,
                    Attributes = [Class("bz-plot min-h-0 flex-1")],
                });
        }

        return Div(
            Attr("data-slot", "pt-chart"),
            Attr("data-renderer", "svg"),
            Attr("data-points", ChartData.Points(spec, data).ToString(CultureInfo.InvariantCulture)),
            Class(box),
            Div(Class("flex min-w-0 flex-wrap items-center justify-between gap-x-4 gap-y-1"),
                Span(Attr("data-slot", "pt-chart-y-label"), Class("truncate text-xs text-muted-foreground"), YCaption(ys, unit)),
                ys.Count > 1 ? Legend(ys) : Spread()),
            new PtSvgChart { Spec = spec, Data = data, Unit = unit, Title = title },
            Span(Attr("data-slot", "pt-chart-x-label"), Class("truncate text-center text-xs text-muted-foreground"), x.Label));
    }

    internal static string YCaption(List<ChatColumn> ys, string? unit) =>
        ys.Count == 1 ? ys[0].Label + (unit is null ? "" : " (" + unit + ")") : unit ?? "";

    private static Node Legend(List<ChatColumn> ys) => Div(
        Attr("data-slot", "pt-chart-legend"),
        Class("flex min-w-0 flex-wrap items-center gap-x-3 gap-y-1 text-xs text-muted-foreground"),
        Spread(ys.Select((y, i) => (Content)Span(Class("inline-flex min-w-0 items-center gap-1.5"),
            Span(Class("size-2.5 shrink-0 rounded-[3px]"), Style("background:var(--chart-" + (i % 5 + 1).ToString(CultureInfo.InvariantCulture) + ")"), Attr("aria-hidden", "true")),
            Span(Class("truncate"), y.Label))).ToArray()));

    private static PlotModel PlotModelFor(ChartSpec spec, ChatDataset data, ChatColumn x, List<ChatColumn> ys, string? unit, bool expanded)
    {
        var scatter = spec.Kind == ChartKind.Scatter;
        var yFormat = ys[0].Format;
        var model = new PlotModel
        {
            X = new PlotAxis
            {
                Kind = x.Type == ChatColumnType.Date ? PlotAxisKind.Time : PlotAxisKind.Number,
                Label = x.Label,
                Format = x.Type == ChatColumnType.Date ? v => ChatValues.Date(v, x.Format ?? "yyyy-MM-dd HH:mm") : v => ChatValues.Number(v, x.Format),
            },
            Y = new PlotAxis
            {
                Label = YCaption(ys, unit),
                Format = v => ChatValues.Number(v, yFormat) + (unit is null ? "" : " " + unit),
            },
            ZoomBoth = scatter,
            Navigator = expanded && !scatter,
        };

        var kind = spec.Kind switch
        {
            ChartKind.Area => PlotKind.Area,
            ChartKind.Bar => PlotKind.Bar,
            ChartKind.Scatter => PlotKind.Scatter,
            _ => PlotKind.Line,
        };

        var series = ChartData.ForPlot(spec, data);
        // Stacked: the top series is drawn first, so the lower ones stay visible in front of it.
        var order = spec.Stacked ? Enumerable.Range(0, series.Count).Reverse() : Enumerable.Range(0, series.Count);
        foreach (var i in order)
        {
            var s = model.Add(new PlotSeries(series[i].Name, kind)
            {
                Color = "var(--chart-" + (i % 5 + 1).ToString(CultureInfo.InvariantCulture) + ")",
                LineWidth = 1.5,
                PointSize = 3,
            });
            s.Take(series[i].X, series[i].Y);
        }

        return model;
    }
}

/// <summary>BlaizioNw's SVG chart at the size of its box (measured with a ResizeObserver, never in an effect).</summary>
internal sealed class PtSvgChart : Component
{
    public ChartSpec Spec { get; set; } = null!;

    public ChatDataset Data { get; set; } = null!;

    public string? Unit { get; set; }

    public string Title { get; set; } = "";

    protected override Node Build()
    {
        var (spec, data, unit, title) = (Spec, Data, Unit, Title);
        var rows = ChartData.ForSvg(spec, data);
        var size = new Signal<string>("");
        var host = Div(
            Attr("data-slot", "pt-chart-svg"),
            Class("relative min-h-0 min-w-0 flex-1"),
            PtChatView.Swap(() => size.Value, key => key.Length == 0
                ? Span(Class("hidden"))
                : Div(Class("absolute inset-0"), Chart(spec, data, rows, unit, title, key))));
        OnResize(host, r =>
        {
            var w = (int)Math.Floor(r.Width);
            var h = (int)Math.Floor(r.Height);
            var key = w.ToString(CultureInfo.InvariantCulture) + "x" + h.ToString(CultureInfo.InvariantCulture);
            if (w >= 40 && h >= 40 && key != size.Peek())
            {
                size.Value = key;
            }
        });
        return host;
    }

    private static Node Chart(ChartSpec spec, ChatDataset data, int[] rows, string? unit, string title, string key)
    {
        var parts = key.Split('x');
        var w = int.Parse(parts[0], CultureInfo.InvariantCulture);
        var h = int.Parse(parts[1], CultureInfo.InvariantCulture);
        var x = data.Column(spec.X)!;
        var ys = spec.Y.Select(n => data.Column(n)!).ToList();
        var yFormat = ys[0].Format;
        var series = new List<BzChartSeries<int>>();
        for (var i = 0; i < ys.Count; i++)
        {
            var y = ys[i];
            var color = "var(--chart-" + (i % 5 + 1).ToString(CultureInfo.InvariantCulture) + ")";
            Func<int, double> value = r => y.NumberAt(r);
            series.Add(spec.Kind switch
            {
                ChartKind.Bar => new BzChartBarSeries<int> { Name = y.Label, Value = value, Color = color },
                ChartKind.Area => new BzChartAreaSeries<int> { Name = y.Label, Value = value, Color = color, Gradient = true },
                ChartKind.Scatter => new BzChartScatterSeries<int> { Name = y.Label, Value = value, Color = color },
                _ => new BzChartLineSeries<int> { Name = y.Label, Value = value, Color = color },
            });
        }

        Func<double, string>? xFormat = null;
        Func<int, double>? xValue = x.IsNumeric ? r => x.NumberAt(r) : null;
        if (x.Type == ChatColumnType.Date && rows.Length > 0)
        {
            var span = x.NumberAt(rows[rows.Length - 1]) - x.NumberAt(rows[0]);
            var pattern = span > 400 * 86_400_000d ? "MMM yyyy" : span > 2 * 86_400_000d ? "MMM d" : "HH:mm";
            // BzChart rounds its x range and ticks to 1, 2 or 5 times a power of ten. In milliseconds those
            // fall between days (Dec 6 → "Dec 9" two ticks on); in days or hours they fall on midnights and
            // whole hours, and the range ends at most one tick past the data.
            var step = span > 2 * 86_400_000d ? 86_400_000d : 3_600_000d;
            xValue = r => x.NumberAt(r) / step;
            xFormat = v => ChatValues.Date(v * step, pattern);
        }
        else if (x.Type == ChatColumnType.Number)
        {
            xFormat = ChatValues.Compact;
        }

        return new BzChart<int>
        {
            Data = new Prop<IReadOnlyList<int>>(rows),
            Label = x.IsNumeric ? null : r => x.Display(r),
            XValue = xValue,
            XFormatter = xFormat,
            Width = w,
            Height = h,
            Stacked = spec.Stacked,
            ValueFormatter = v => ChatValues.Number(v, yFormat) + (unit is null ? "" : " " + unit),
            AriaLabel = title,
            Series = series,
            Grid = new BzChartGrid(),
            XAxis = new BzChartXAxis { TickCount = Math.Max(2, Math.Min(8, w / (x.Type == ChatColumnType.Date ? 55 : 110))) },
            YAxis = new BzChartYAxis { TickCount = h < 200 ? 3 : 4, Formatter = ChatValues.Compact },
            Tooltip = new BzChartTooltip(),
        }.Render();
    }
}
