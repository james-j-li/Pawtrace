// The arithmetic of usage summaries, kept apart so any store (in memory, a server's database) buckets
// and ranks the same way: bucket edges at an offset, percentiles by linear interpolation.
using System;
using System.Collections.Generic;

namespace Pawtrace.Usage;

/// <summary>Bucket edges and percentiles, as the stores compute them.</summary>
public static class ChatUsageMath
{
    /// <summary>The most buckets a summary holds; a longer range needs a larger bucket.</summary>
    public const int MaxBuckets = 20_000;

    /// <summary>
    /// The start of the bucket <paramref name="at"/> falls in: the whole hour, the day or the week (from
    /// Monday) at the UTC offset <paramref name="offset"/>.
    /// </summary>
    public static DateTimeOffset Floor(DateTimeOffset at, ChatUsageBucket bucket, TimeSpan offset)
    {
        var local = at.ToOffset(offset);
        var t = local.DateTime;
        var start = bucket switch
        {
            ChatUsageBucket.Hour => new DateTime(t.Year, t.Month, t.Day, t.Hour, 0, 0),
            ChatUsageBucket.Day => t.Date,
            _ => t.Date.AddDays(-(((int)t.DayOfWeek + 6) % 7)),
        };
        return new DateTimeOffset(start, offset);
    }

    /// <summary>The start of the bucket after the one starting at <paramref name="start"/>.</summary>
    public static DateTimeOffset Next(DateTimeOffset start, ChatUsageBucket bucket) => bucket switch
    {
        ChatUsageBucket.Hour => start.AddHours(1),
        ChatUsageBucket.Day => start.AddDays(1),
        _ => start.AddDays(7),
    };

    /// <summary>A bucket's length.</summary>
    public static TimeSpan Length(ChatUsageBucket bucket) => bucket switch
    {
        ChatUsageBucket.Hour => TimeSpan.FromHours(1),
        ChatUsageBucket.Day => TimeSpan.FromDays(1),
        _ => TimeSpan.FromDays(7),
    };

    /// <summary>
    /// The bucket starts from the one holding <paramref name="from"/> up to (not including) the first
    /// at or after <paramref name="to"/>; at least one. Throws when there would be more than <see cref="MaxBuckets"/>.
    /// </summary>
    public static IReadOnlyList<DateTimeOffset> Starts(DateTimeOffset from, DateTimeOffset to, ChatUsageBucket bucket, TimeSpan offset)
    {
        var first = Floor(from, bucket, offset);
        var span = (to - first).Ticks / (double)Length(bucket).Ticks;
        if (span > MaxBuckets)
        {
            throw new ArgumentOutOfRangeException(nameof(bucket), $"{Math.Ceiling(span):N0} buckets is more than {MaxBuckets:N0}: use a larger bucket or a shorter range.");
        }

        var starts = new List<DateTimeOffset> { first };
        for (var s = Next(first, bucket); s < to; s = Next(s, bucket))
        {
            starts.Add(s);
        }

        return starts;
    }

    /// <summary>
    /// The <paramref name="q"/> quantile (0 to 1) of <paramref name="sorted"/>'s values from
    /// <paramref name="start"/>, <paramref name="count"/> of them, sorted ascending: linear interpolation
    /// between the closest ranks (as a spreadsheet's PERCENTILE.INC). 0 when there are none.
    /// </summary>
    public static double Percentile(double[] sorted, int start, int count, double q)
    {
        if (count <= 0)
        {
            return 0;
        }

        if (count == 1)
        {
            return sorted[start];
        }

        q = q < 0 ? 0 : q > 1 ? 1 : q;
        var h = (count - 1) * q;
        var lo = (int)Math.Floor(h);
        var hi = Math.Min(count - 1, lo + 1);
        return sorted[start + lo] + (h - lo) * (sorted[start + hi] - sorted[start + lo]);
    }

    /// <summary>The <paramref name="q"/> quantile of <paramref name="sorted"/> (sorted ascending).</summary>
    public static double Percentile(double[] sorted, double q) => Percentile(sorted, 0, sorted.Length, q);
}
