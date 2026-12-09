// The words, numbers and datasets of the AI usage dashboard, apart from rendering so they are tested
// without a DOM: ranges and buckets, durations, money, the charts' datasets from a summary.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Pawtrace.Data;
using Pawtrace.Usage;

namespace Pawtrace.Views;

/// <summary>A time range the dashboard offers.</summary>
public enum UsageRange
{
    Last24Hours,
    Last7Days,
    Last30Days,
    Last90Days,

    /// <summary>From one day to another (<see cref="PtAiUsage"/>'s custom dates).</summary>
    Custom,
}

internal static class UsageText
{
    public static readonly (UsageRange Range, string Key, string Short, string Long)[] Ranges =
    [
        (UsageRange.Last24Hours, "24h", "24 h", "the last 24 hours"),
        (UsageRange.Last7Days, "7d", "7 d", "the last 7 days"),
        (UsageRange.Last30Days, "30d", "30 d", "the last 30 days"),
        (UsageRange.Last90Days, "90d", "90 d", "the last 90 days"),
        (UsageRange.Custom, "custom", "Custom", "the chosen days"),
    ];

    public static string Key(UsageRange range) => Ranges.First(r => r.Range == range).Key;

    public static UsageRange Parse(string key) => Ranges.FirstOrDefault(r => r.Key == key).Range;

    /// <summary>
    /// The span a range covers at <paramref name="now"/>: the last day, week, month or quarter up to now;
    /// a custom range runs from the start of its first day to the end of its last, at the offset.
    /// </summary>
    public static (DateTimeOffset From, DateTimeOffset To) Span(UsageRange range, DateTimeOffset now, DateTime? customFrom, DateTime? customTo, TimeSpan offset)
    {
        switch (range)
        {
            case UsageRange.Last24Hours:
                return (now.AddHours(-24), now);
            case UsageRange.Last7Days:
                return (now.AddDays(-7), now);
            // Day by day: whole days, today the last of them.
            case UsageRange.Last30Days:
                return (new DateTimeOffset(now.ToOffset(offset).Date.AddDays(-29), offset), now);
            case UsageRange.Last90Days:
                return (new DateTimeOffset(now.ToOffset(offset).Date.AddDays(-89), offset), now);
            default:
                var local = now.ToOffset(offset).Date;
                var first = (customFrom ?? local.AddDays(-6)).Date;
                var last = (customTo ?? local).Date;
                if (last < first)
                {
                    (first, last) = (last, first);
                }

                return (new DateTimeOffset(first, offset), new DateTimeOffset(last.AddDays(1), offset));
        }
    }

    /// <summary>The bucket that reads well for a span: hours up to eight days, days up to four months, weeks beyond.</summary>
    public static ChatUsageBucket AutoBucket(TimeSpan span) =>
        span <= TimeSpan.FromDays(8) ? ChatUsageBucket.Hour
        : span <= TimeSpan.FromDays(120) ? ChatUsageBucket.Day
        : ChatUsageBucket.Week;

    /// <summary>The bucket chosen ("auto", "hour", "day", "week"), made coarser if the span would have too many.</summary>
    public static ChatUsageBucket Bucket(string choice, TimeSpan span)
    {
        var bucket = choice switch
        {
            "hour" => ChatUsageBucket.Hour,
            "day" => ChatUsageBucket.Day,
            "week" => ChatUsageBucket.Week,
            _ => AutoBucket(span),
        };
        while (bucket != ChatUsageBucket.Week && span.Ticks / ChatUsageMath.Length(bucket).Ticks > 5_000)
        {
            bucket = bucket == ChatUsageBucket.Hour ? ChatUsageBucket.Day : ChatUsageBucket.Week;
        }

        return bucket;
    }

    public static string BucketWord(ChatUsageBucket bucket) => bucket switch
    {
        ChatUsageBucket.Hour => "hourly",
        ChatUsageBucket.Day => "daily",
        _ => "weekly",
    };

    /// <summary>"UTC", "UTC+1", "UTC+5:30", "UTC-10".</summary>
    public static string Zone(TimeSpan offset)
    {
        if (offset == TimeSpan.Zero)
        {
            return "UTC";
        }

        var sign = offset < TimeSpan.Zero ? "-" : "+";
        var abs = offset.Duration();
        return "UTC" + sign + abs.Hours.ToString(CultureInfo.InvariantCulture) + (abs.Minutes != 0 ? ":" + abs.Minutes.ToString("00", CultureInfo.InvariantCulture) : "");
    }

    /// <summary>"640 ms", "1.2 s", "14 s", "2.5 min".</summary>
    public static string Duration(double ms) =>
        ms < 1000 ? Math.Round(ms).ToString("0", CultureInfo.InvariantCulture) + " ms"
        : ms < 10_000 ? (ms / 1000).ToString("0.0", CultureInfo.InvariantCulture) + " s"
        : ms < 60_000 ? (ms / 1000).ToString("0", CultureInfo.InvariantCulture) + " s"
        : (ms / 60_000).ToString("0.0", CultureInfo.InvariantCulture) + " min";

    /// <summary>An amount: "$0.0042", "$0.42", "$12.40", "$1,240".</summary>
    public static string Money(double value, string symbol) =>
        symbol + (Math.Abs(value) >= 1000 ? value.ToString("#,##0", CultureInfo.InvariantCulture)
            : Math.Abs(value) >= 1 || value == 0 ? value.ToString("#,##0.00", CultureInfo.InvariantCulture)
            : value.ToString("0.00##", CultureInfo.InvariantCulture));

    /// <summary>A count, compact from ten thousand: "9,876", "12.3K", "4.5M".</summary>
    public static string Count(double value) => Math.Abs(value) >= 10_000 ? ChatValues.Compact(value) : value.ToString("#,##0", CultureInfo.InvariantCulture);

    public static string Percent(double fraction) => (fraction * 100).ToString(fraction < 0.1 ? "0.0" : "0", CultureInfo.InvariantCulture) + "%";

    /// <summary>When a run started, at the offset: "Dec 8, 14:05".</summary>
    public static string When(DateTimeOffset at, TimeSpan offset) => at.ToOffset(offset).ToString("MMM d, HH:mm", CultureInfo.InvariantCulture);

    /// <summary>A span for the subtitle: "Dec 1, 14:00 – Dec 8, 14:00" or "Dec 1 – Dec 7" for whole days.</summary>
    public static string SpanText(DateTimeOffset from, DateTimeOffset to, TimeSpan offset)
    {
        var (f, t) = (from.ToOffset(offset), to.ToOffset(offset));
        if (f.TimeOfDay == TimeSpan.Zero && t.TimeOfDay == TimeSpan.Zero)
        {
            var last = t.AddDays(-1);
            return last.Date == f.Date ? f.ToString("MMM d", CultureInfo.InvariantCulture)
                : f.ToString("MMM d", CultureInfo.InvariantCulture) + " – " + last.ToString("MMM d", CultureInfo.InvariantCulture);
        }

        return f.ToString("MMM d, HH:mm", CultureInfo.InvariantCulture) + " – " + t.ToString("MMM d, HH:mm", CultureInfo.InvariantCulture);
    }

    public static string OutcomeWord(RunRecordOutcome outcome) => outcome switch
    {
        RunRecordOutcome.Error => "Error",
        RunRecordOutcome.Stopped => "Stopped",
        RunRecordOutcome.Blocked => "Blocked",
        _ => "Done",
    };

    /// <summary>The change from <paramref name="before"/> to <paramref name="now"/> as a fraction; null without a base.</summary>
    public static double? Change(double now, double before) => before == 0 ? null : (now - before) / before;

    // ---- the charts' datasets -----------------------------------------------------------------------

    // A bucket's start as the charts' x: its wall-clock time at the offset, written as if it were UTC, so
    // the axis (which formats in UTC) shows local times.
    private static double X(DateTimeOffset start) => (start.UtcDateTime + start.Offset - DateTime.UnixEpoch).TotalMilliseconds;

    private static ChatColumn Time(ChatUsageSummary s) => ChatColumn.Date("time", s.Points.Select(p => X(p.Start)).ToArray(), "Time");

    private static string Title(ChatUsageSummary s) => BucketWord(s.Bucket) + ", " + Zone(TimeSpan.FromMinutes(s.OffsetMinutes));

    /// <summary>Tokens per bucket, one column per model (in the summary's model order).</summary>
    public static ChatDataset Tokens(ChatUsageSummary s) => new("usage-tokens",
        new[] { Time(s) }.Concat(s.Models.Select((m, i) => ChatColumn.Number("m" + i.ToString(CultureInfo.InvariantCulture),
            s.Points.Select(p => (double)p.ByModel[i].Tokens).ToArray(), m.Model, format: "#,##0"))),
        Title(s));

    /// <summary>Cost per bucket, one column per model.</summary>
    public static ChatDataset Cost(ChatUsageSummary s, string symbol) => new("usage-cost",
        new[] { Time(s) }.Concat(s.Models.Select((m, i) => ChatColumn.Number("m" + i.ToString(CultureInfo.InvariantCulture),
            s.Points.Select(p => Math.Round(p.ByModel[i].Cost, 6)).ToArray(), m.Model, format: CostFormat(symbol)))),
        Title(s));

    // A .NET format that writes the symbol first ("$" is not a format character; others are quoted).
    internal static string CostFormat(string symbol) => "'" + symbol.Replace("'", "") + "'#,##0.00##";

    /// <summary>Runs per bucket by how they ended.</summary>
    public static ChatDataset Runs(ChatUsageSummary s) => new("usage-runs",
        [
            Time(s),
            ChatColumn.Number("done", s.Points.Select(p => (double)(p.Runs - p.Errors - p.Stopped - p.Blocked)).ToArray(), "Done", format: "#,##0"),
            ChatColumn.Number("error", s.Points.Select(p => (double)p.Errors).ToArray(), "Error", format: "#,##0"),
            ChatColumn.Number("stopped", s.Points.Select(p => (double)p.Stopped).ToArray(), "Stopped", format: "#,##0"),
            ChatColumn.Number("blocked", s.Points.Select(p => (double)p.Blocked).ToArray(), "Blocked", format: "#,##0"),
        ],
        Title(s));

    /// <summary>The error rate per bucket, in percent (empty buckets have no value).</summary>
    public static ChatDataset ErrorRate(ChatUsageSummary s) => new("usage-error-rate",
        [
            Time(s),
            ChatColumn.Number("rate", s.Points.Select(p => p.Runs == 0 ? double.NaN : Math.Round(p.ErrorRate * 100, 2)).ToArray(), "Error rate", "%", "0.0"),
        ],
        Title(s));

    /// <summary>The median and the 95th percentile of the duration per bucket, in seconds.</summary>
    public static ChatDataset Latency(ChatUsageSummary s) => new("usage-latency",
        [
            Time(s),
            ChatColumn.Number("p50", s.Points.Select(p => p.Runs == 0 ? double.NaN : Math.Round(p.P50Ms / 1000, 3)).ToArray(), "p50", "s", "0.0"),
            ChatColumn.Number("p95", s.Points.Select(p => p.Runs == 0 ? double.NaN : Math.Round(p.P95Ms / 1000, 3)).ToArray(), "p95", "s", "0.0"),
        ],
        Title(s));

    /// <summary>Bars for a few buckets, an area beyond.</summary>
    public static ChartKind StackKind(ChatUsageSummary s) => s.Points.Count <= 45 ? ChartKind.Bar : ChartKind.Area;
}
