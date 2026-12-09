// The figures, the charts and the models of the AI usage dashboard.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BlaizioNw.Ui;
using NetWasm.UI;
using Pawtrace.Data;
using Pawtrace.Usage;
using static NetWasm.UI.Html;

namespace Pawtrace.Views;

public sealed partial class PtAiUsage
{
    // ---- the figures --------------------------------------------------------------------------------

    private static Node Kpis(UsageState s) => Div(
        Attr("data-slot", "usage-kpis"),
        Attr("role", "group"),
        Attr("aria-label", "Figures"),
        Class("grid min-w-0 grid-cols-2 gap-3 @2xl/usage:grid-cols-4"),
        Swap(() => s.Version.Value.ToString(CultureInfo.InvariantCulture), _ => Div(Class("contents"),
            Spread(Figures(s.Summary.Peek()!.Totals, s.Previous.Peek(), s.Currency, s.RangeKey.Peek()).Select(f => (Content)Div(
                Attr("data-kpi", f.Key),
                Class("min-w-0 [&>[data-slot=pt-stat]]:h-full [&>[data-slot=pt-stat]]:bg-card [&>[data-slot=pt-stat]]:shadow-xs [&>[data-slot=pt-stat]]:border-border [&>[data-slot=pt-stat]]:px-4 [&>[data-slot=pt-stat]]:py-3"),
                PtStatsBody.Tile(f.Item, expanded: false))).ToArray()))));

    /// <summary>The eight figures and how each changed against the period before (up is bad for errors, latency and cost per run).</summary>
    internal static IReadOnlyList<(string Key, StatItem Item)> Figures(ChatUsageTotals t, ChatUsageTotals? before, string currency, string rangeKey)
    {
        var against = rangeKey switch
        {
            "24h" => "vs the 24 h before",
            "7d" => "vs the 7 days before",
            "30d" => "vs the 30 days before",
            "90d" => "vs the 90 days before",
            _ => "vs the days before",
        };
        double PerRun(ChatUsageTotals x) => x.Runs == 0 ? 0 : x.Cost / x.Runs;
        // polarity: +1 up is good, -1 up is bad, 0 neither (tokens, cost: a change, not a verdict).
        StatItem Item(string label, double value, double? previous, string? unit, string? format, int polarity)
        {
            var delta = previous is { } p && before is { Runs: > 0 } ? UsageText.Change(value, p) : null;
            if (delta is { } d && (double.IsNaN(d) || double.IsInfinity(d)))
            {
                delta = null;
            }

            return new StatItem
            {
                Label = label,
                Value = value,
                Unit = unit,
                Format = format,
                Delta = delta is { } x ? Math.Round(x, 4) : null,
                DeltaLabel = before is { Runs: > 0 } ? against : "no earlier runs",
                Tone = delta is not { } change || Math.Abs(change) < 0.0005 || polarity == 0 ? ViewTone.Neutral
                    : (change > 0) == (polarity > 0) ? ViewTone.Positive
                    : ViewTone.Negative,
            };
        }

        var seconds = t.P50Ms >= 1000 || t.P95Ms >= 1000;
        return
        [
            ("runs", Item("Runs", t.Runs, before?.Runs, null, "N0", 1)),
            ("error-rate", Item("Error rate", Math.Round(t.ErrorRate * 100, 2), before is null ? null : before.ErrorRate * 100, "%", "0.0", -1)),
            ("input-tokens", Item("Input tokens", t.InputTokens + t.CachedInputTokens, before is null ? null : before.InputTokens + before.CachedInputTokens, null, null, 0)),
            ("output-tokens", Item("Output tokens", t.OutputTokens, before?.OutputTokens, null, null, 0)),
            ("cost", Item("Cost", t.Cost, before?.Cost, currency, t.Cost >= 1000 ? "#,##0" : "#,##0.00", 0)),
            ("cost-per-run", Item("Cost per run", PerRun(t), before is null ? null : PerRun(before), currency, "0.000#", -1)),
            ("p50", Item("Latency p50", seconds ? t.P50Ms / 1000 : t.P50Ms, before is null ? null : seconds ? before.P50Ms / 1000 : before.P50Ms, seconds ? "s" : "ms", seconds ? "0.0" : "0", -1)),
            ("p95", Item("Latency p95", seconds ? t.P95Ms / 1000 : t.P95Ms, before is null ? null : seconds ? before.P95Ms / 1000 : before.P95Ms, seconds ? "s" : "ms", seconds ? "0.0" : "0", -1)),
        ];
    }

    // ---- the charts ---------------------------------------------------------------------------------

    private Node Charts(UsageState s)
    {
        var options = ViewOptions ?? new PawtraceViewOptions();
        return Div(
            Attr("data-slot", "usage-charts"),
            Class("grid min-w-0 gap-4 sm:gap-6 @4xl/usage:grid-cols-2"),
            Swap(() => s.Version.Value.ToString(CultureInfo.InvariantCulture), _ =>
            {
                var summary = s.Summary.Peek()!;
                var stack = UsageText.StackKind(summary);
                return Div(Class("contents"),
                    Chart("tokens", new ChartSpec { Title = "Tokens by model", Dataset = "usage-tokens", X = "time", Y = Ys(summary), Kind = stack, Stacked = true, Unit = "tokens" },
                        UsageText.Tokens(summary), options),
                    Chart("cost", new ChartSpec { Title = "Cost by model", Dataset = "usage-cost", X = "time", Y = Ys(summary), Kind = stack, Stacked = true },
                        UsageText.Cost(summary, s.Currency), options),
                    Chart("runs", new ChartSpec { Title = "Runs by outcome", Dataset = "usage-runs", X = "time", Y = ["done", "error", "stopped", "blocked"], Kind = ChartKind.Bar, Stacked = true, Unit = "runs" },
                        UsageText.Runs(summary), options),
                    Chart("error-rate", new ChartSpec { Title = "Error rate", Dataset = "usage-error-rate", X = "time", Y = ["rate"], Kind = ChartKind.Line },
                        UsageText.ErrorRate(summary), options),
                    Chart("latency", new ChartSpec { Title = "Latency", Dataset = "usage-latency", X = "time", Y = ["p50", "p95"], Kind = ChartKind.Line, Unit = "s" },
                        UsageText.Latency(summary), options));
            }),
            ModelBreakdown(s));
    }

    private static IReadOnlyList<string> Ys(ChatUsageSummary s) => s.Models.Select((_, i) => "m" + i.ToString(CultureInfo.InvariantCulture)).ToArray();

    private static Node Chart(string key, ChartSpec spec, ChatDataset data, PawtraceViewOptions options) =>
        new PtChatView
        {
            Spec = spec,
            Source = new OneDataset(data),
            Options = options,
            Attributes = [Attr("data-chart", key), Class("h-full")],
        }.Render();

    // The dataset of one chart, ready at once (no loading state between summaries).
    private sealed class OneDataset(ChatDataset data) : IChatDataSource
    {
        public Task<ChatDataset> GetAsync(string id, CancellationToken ct) => Task.FromResult(data);
    }

    // ---- the models ---------------------------------------------------------------------------------

    private static Node ModelBreakdown(UsageState s) => Section(
        Attr("data-slot", "usage-models"),
        Attr("aria-labelledby", "usage-models-title"),
        Class(CardClasses),
        CardHeader("usage-models-title", "Models", () => s.Summary.Value is { } sum ? sum.Models.Count.ToString(CultureInfo.InvariantCulture) + (sum.Models.Count == 1 ? " model" : " models") + " · share of cost" : ""),
        Swap(() => s.Version.Value.ToString(CultureInfo.InvariantCulture), _ =>
        {
            var summary = s.Summary.Peek()!;
            var totalCost = Math.Max(1e-12, summary.Models.Sum(m => m.Cost));
            var totalTokens = Math.Max(1, summary.Models.Sum(m => m.InputTokens + m.OutputTokens + m.CachedInputTokens));
            var byCost = summary.Models.Sum(m => m.Cost) > 0;
            return Ul(Class("flex min-w-0 flex-col divide-y divide-border"),
                Spread(summary.Models.Select((m, i) =>
                {
                    var tokens = m.InputTokens + m.OutputTokens + m.CachedInputTokens;
                    var share = byCost ? m.Cost / totalCost : (double)tokens / totalTokens;
                    var color = "var(--chart-" + (i % 5 + 1).ToString(CultureInfo.InvariantCulture) + ")";
                    return (Content)Li(
                        Attr("data-model", m.Model),
                        Class("flex min-w-0 flex-col gap-2 px-4 py-3"),
                        Div(Class("flex min-w-0 items-center gap-2"),
                            Span(Class("size-2.5 shrink-0 rounded-[3px]"), Style("background:" + color), Attr("aria-hidden", "true")),
                            Span(Class("min-w-0 flex-1 truncate font-mono text-[13px] font-medium"), Attr("title", m.Model), m.Model),
                            Span(Class("shrink-0 text-sm font-semibold tabular-nums"), UsageText.Money(m.Cost, s.Currency))),
                        Div(Class("flex min-w-0 items-center gap-3"),
                            Div(Class("h-1.5 min-w-0 flex-1 overflow-hidden rounded-full bg-muted"), Attr("role", "img"),
                                Attr("aria-label", UsageText.Percent(share) + (byCost ? " of the cost" : " of the tokens")),
                                Div(Class("h-full rounded-full"), Style("width:" + (share * 100).ToString("0.##", CultureInfo.InvariantCulture) + "%;background:" + color))),
                            Span(Class("w-10 shrink-0 text-end text-xs text-muted-foreground tabular-nums"), UsageText.Percent(share))),
                        El("dl", Class("grid min-w-0 grid-cols-2 gap-x-4 gap-y-1 text-xs min-[30rem]:grid-cols-4"),
                            Fact("Runs", UsageText.Count(m.Runs)),
                            Fact("Tokens", UsageText.Count(tokens)),
                            Fact("Avg latency", UsageText.Duration(m.AverageMs)),
                            Fact("Errors", m.Runs == 0 ? "0%" : UsageText.Percent((double)m.Errors / m.Runs))));
                }).ToArray()));
        }));

    private static Node Fact(string label, string value) => Div(Class("flex min-w-0 flex-col"),
        El("dt", Class("truncate text-muted-foreground"), label),
        El("dd", Class("m-0 truncate font-medium tabular-nums"), value));

    internal static Node CardHeader(string id, string title, Func<string> meta, params Content[] actions) => Div(
        Class("flex min-h-12 min-w-0 flex-wrap items-center gap-x-3 gap-y-2 border-b border-border px-4 py-2.5"),
        Div(Class("flex min-w-0 flex-1 flex-col"),
            H3(Attr("id", id), Class("truncate text-sm leading-5 font-medium"), title),
            Span(Class("truncate text-xs leading-4 text-muted-foreground tabular-nums"), Text(meta))),
        Spread(actions));
}
