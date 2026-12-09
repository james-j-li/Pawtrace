// Where finished runs are kept and asked about: a page of runs for a query (filters, sort, paging), a
// summary in time buckets (tokens, cost, runs, errors, latency percentiles, split by model) and the
// models and agents there are. InMemoryChatRunStore keeps them in the browser (or a server's memory);
// Pawtrace.AgUi's HttpChatRunStore asks a server that answers the endpoints in docs/usage.md.
using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Pawtrace.Views;

namespace Pawtrace.Usage;

/// <summary>Keeps finished runs and answers queries over them.</summary>
public interface IChatRunStore
{
    /// <summary>Keeps a run. A record whose id is already kept replaces it.</summary>
    Task SaveAsync(ChatRunRecord record, CancellationToken ct = default);

    /// <summary>The run with this id, with its steps when the store has them; null when unknown.</summary>
    Task<ChatRunRecord?> GetAsync(string id, CancellationToken ct = default);

    /// <summary>The runs that match <paramref name="query"/>, sorted, one page of them, and how many match.</summary>
    Task<ChatRunPage> QueryAsync(ChatRunQuery query, CancellationToken ct = default);

    /// <summary>
    /// The runs that match <paramref name="query"/> (its sort and paging are ignored), summed into time
    /// buckets. Buckets start at whole hours, days or weeks (Mondays) at the UTC offset
    /// <paramref name="offset"/>; every bucket from the query's start to its end is there, empty or not.
    /// </summary>
    Task<ChatUsageSummary> SummarizeAsync(ChatRunQuery query, ChatUsageBucket bucket, TimeSpan offset = default, CancellationToken ct = default);

    /// <summary>The models and agents of every kept run, the first and the last start, and the count.</summary>
    Task<ChatRunFacets> FacetsAsync(CancellationToken ct = default);

    /// <summary>Raised after a run was saved through this store.</summary>
    event Action? Changed;
}

/// <summary>What the runs are sorted by.</summary>
[JsonConverter(typeof(ViewEnumConverter<ChatRunSort>))]
public enum ChatRunSort
{
    Started,
    Duration,
    Cost,
    Tokens,
    Model,
    Agent,
    Outcome,
    ToolCalls,
}

/// <summary>The size of a summary's time buckets.</summary>
[JsonConverter(typeof(ViewEnumConverter<ChatUsageBucket>))]
public enum ChatUsageBucket
{
    Hour,
    Day,

    /// <summary>Weeks from Monday.</summary>
    Week,
}

/// <summary>Which runs, in what order, which page. Every filter is optional.</summary>
public sealed record ChatRunQuery
{
    /// <summary>Runs that started at or after this.</summary>
    public DateTimeOffset? From { get; init; }

    /// <summary>Runs that started before this.</summary>
    public DateTimeOffset? To { get; init; }

    /// <summary>Runs that used this model (no case).</summary>
    public string? Model { get; init; }

    /// <summary>Runs of this agent (no case).</summary>
    public string? Agent { get; init; }

    public RunRecordOutcome? Outcome { get; init; }

    /// <summary>Text in the run's id, title, error, agent, models or tag values (no case).</summary>
    public string? Text { get; init; }

    public ChatRunSort Sort { get; init; } = ChatRunSort.Started;

    /// <summary>Largest (or newest) first. True by default.</summary>
    public bool Descending { get; init; } = true;

    public int Skip { get; init; }

    /// <summary>The page's size, 0 to <see cref="MaxTake"/>. 50 by default.</summary>
    public int Take { get; init; } = 50;

    /// <summary>The largest page a store returns.</summary>
    public const int MaxTake = 100_000;

    /// <summary>The same filters, over the time range just before this one, of the same length (for "vs the previous period").</summary>
    public ChatRunQuery Previous() => From is { } from && To is { } to
        ? this with { From = from - (to - from), To = from }
        : this;
}

/// <summary>A page of runs and how many runs match.</summary>
public sealed record ChatRunPage(IReadOnlyList<ChatRunRecord> Items, int Total);

/// <summary>What a store holds: its models and agents (sorted), its first and last run, and how many.</summary>
public sealed record ChatRunFacets
{
    public int Count { get; init; }

    public DateTimeOffset? First { get; init; }

    public DateTimeOffset? Last { get; init; }

    public IReadOnlyList<string> Models { get; init; } = Array.Empty<string>();

    public IReadOnlyList<string> Agents { get; init; } = Array.Empty<string>();
}

/// <summary>Runs summed over a time range: totals, per model, and per bucket.</summary>
public sealed record ChatUsageSummary
{
    /// <summary>The first bucket's start.</summary>
    public DateTimeOffset From { get; init; }

    /// <summary>The end of the range summed (the query's end, or the last run's start).</summary>
    public DateTimeOffset To { get; init; }

    public ChatUsageBucket Bucket { get; init; }

    /// <summary>The UTC offset the buckets are aligned to, in minutes.</summary>
    public int OffsetMinutes { get; init; }

    public ChatUsageTotals Totals { get; init; } = new();

    /// <summary>Per model, sorted by name; a run with two models counts for both.</summary>
    public IReadOnlyList<ChatModelTotals> Models { get; init; } = Array.Empty<ChatModelTotals>();

    /// <summary>The buckets, oldest first, every one in the range.</summary>
    public IReadOnlyList<ChatUsagePoint> Points { get; init; } = Array.Empty<ChatUsagePoint>();
}

/// <summary>Sums over runs.</summary>
public sealed record ChatUsageTotals
{
    public int Runs { get; init; }

    /// <summary>Runs that ended in an error.</summary>
    public int Errors { get; init; }

    public int Stopped { get; init; }

    public int Blocked { get; init; }

    public long InputTokens { get; init; }

    public long OutputTokens { get; init; }

    public long CachedInputTokens { get; init; }

    /// <summary>The cost of the priced runs.</summary>
    public double Cost { get; init; }

    public long ToolCalls { get; init; }

    /// <summary>The median duration, in milliseconds (0 without runs).</summary>
    public double P50Ms { get; init; }

    /// <summary>The 95th percentile of the duration, in milliseconds.</summary>
    public double P95Ms { get; init; }

    public double AverageMs { get; init; }

    /// <summary>Errors per run (0 to 1).</summary>
    [JsonIgnore]
    public double ErrorRate => Runs == 0 ? 0 : (double)Errors / Runs;
}

/// <summary>One model's share of a summary.</summary>
public sealed record ChatModelTotals
{
    public string Model { get; init; } = "";

    public int Runs { get; init; }

    public int Errors { get; init; }

    public long InputTokens { get; init; }

    public long OutputTokens { get; init; }

    public long CachedInputTokens { get; init; }

    public double Cost { get; init; }

    /// <summary>The average duration of its runs, in milliseconds.</summary>
    public double AverageMs { get; init; }
}

/// <summary>One time bucket of a summary.</summary>
public sealed record ChatUsagePoint
{
    /// <summary>The bucket's start, at the summary's offset.</summary>
    public DateTimeOffset Start { get; init; }

    public int Runs { get; init; }

    public int Errors { get; init; }

    public int Stopped { get; init; }

    public int Blocked { get; init; }

    public long InputTokens { get; init; }

    public long OutputTokens { get; init; }

    public long CachedInputTokens { get; init; }

    public double Cost { get; init; }

    public double P50Ms { get; init; }

    public double P95Ms { get; init; }

    /// <summary>Per model, in the order of <see cref="ChatUsageSummary.Models"/> (one entry each).</summary>
    public IReadOnlyList<ChatModelSlice> ByModel { get; init; } = Array.Empty<ChatModelSlice>();

    [JsonIgnore]
    public double ErrorRate => Runs == 0 ? 0 : (double)Errors / Runs;
}

/// <summary>One model's part of a bucket.</summary>
public sealed record ChatModelSlice
{
    public int Runs { get; init; }

    /// <summary>Input, output and cached tokens.</summary>
    public long Tokens { get; init; }

    public double Cost { get; init; }
}
