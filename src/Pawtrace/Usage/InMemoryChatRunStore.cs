// Runs kept in memory, sorted by start, with their numbers in a compact row array beside the records: a
// time range is two binary searches, a filter one pass over the rows in it, a page of the newest runs
// needs no sort, and a page of the costliest a selection of the top few rather than a sort of all.
// 100,000 runs take a few milliseconds to query or summarise. Used by the browser (the demo) and by the
// server sample's /runs endpoints.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Pawtrace.Usage;

/// <summary>An <see cref="IChatRunStore"/> in memory. Thread-safe.</summary>
public sealed class InMemoryChatRunStore : IChatRunStore
{
    // The largest page sorted by selection (the top k) rather than by sorting every match.
    private const int SelectBelow = 2_000;

    private struct Row
    {
        public long Start;
        public double Duration;
        public double Cost;      // NaN when not priced
        public long Tokens;
        public int ModelMask;    // bit i: model i (i < 31); bit 31: a model past the 30th
        public int Agent;        // -1: none
        public byte Outcome;
        public int Tools;
        public long Seq;         // the order it was added, for a stable sort by start
    }

    private readonly object _gate = new();
    private ChatRunRecord[] _records = new ChatRunRecord[256];
    private int[][] _modelIndexes = new int[256][];
    private Row[] _rows = new Row[256];
    private int _count;
    private long _seq;
    private bool _sorted = true;
    private readonly Dictionary<string, ChatRunRecord> _byId = new(StringComparer.Ordinal);
    private readonly List<string> _models = new();
    private readonly Dictionary<string, int> _modelIndex = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _agents = new();
    private readonly Dictionary<string, int> _agentIndex = new(StringComparer.OrdinalIgnoreCase);
    private int[] _matches = new int[256];

    /// <summary>Raised after <see cref="SaveAsync"/>, <see cref="Add"/>, <see cref="AddRange"/> or <see cref="Clear"/>.</summary>
    public event Action? Changed;

    /// <summary>How many runs are kept.</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _count;
            }
        }
    }

    public Task SaveAsync(ChatRunRecord record, CancellationToken ct = default)
    {
        Add(record);
        return Task.CompletedTask;
    }

    /// <summary>Keeps a run (a record whose id is already kept replaces it).</summary>
    public void Add(ChatRunRecord record)
    {
        if (record is null)
        {
            throw new ArgumentNullException(nameof(record));
        }

        lock (_gate)
        {
            Put(record);
        }

        Changed?.Invoke();
    }

    /// <summary>Keeps many runs at once (one <see cref="Changed"/>); fastest when they come oldest first.</summary>
    public void AddRange(IEnumerable<ChatRunRecord> records)
    {
        if (records is null)
        {
            throw new ArgumentNullException(nameof(records));
        }

        lock (_gate)
        {
            foreach (var record in records)
            {
                Put(record ?? throw new ArgumentException("A record is null.", nameof(records)));
            }
        }

        Changed?.Invoke();
    }

    /// <summary>Forgets every run.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            Array.Clear(_records, 0, _count);
            Array.Clear(_modelIndexes, 0, _count);
            _count = 0;
            _sorted = true;
            _byId.Clear();
        }

        Changed?.Invoke();
    }

    public Task<ChatRunRecord?> GetAsync(string id, CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult(id is not null && _byId.TryGetValue(id, out var r) ? r : null);
        }
    }

    public Task<ChatRunFacets> FacetsAsync(CancellationToken ct = default)
    {
        lock (_gate)
        {
            EnsureSorted();
            var models = _models.ToArray();
            var agents = _agents.ToArray();
            Array.Sort(models, StringComparer.OrdinalIgnoreCase);
            Array.Sort(agents, StringComparer.OrdinalIgnoreCase);
            return Task.FromResult(new ChatRunFacets
            {
                Count = _count,
                First = _count > 0 ? _records[0].StartedAt : null,
                Last = _count > 0 ? _records[_count - 1].StartedAt : null,
                Models = models,
                Agents = agents,
            });
        }
    }

    public Task<ChatRunPage> QueryAsync(ChatRunQuery query, CancellationToken ct = default)
    {
        if (query is null)
        {
            throw new ArgumentNullException(nameof(query));
        }

        lock (_gate)
        {
            return Task.FromResult(Query(query));
        }
    }

    public Task<ChatUsageSummary> SummarizeAsync(ChatRunQuery query, ChatUsageBucket bucket, TimeSpan offset = default, CancellationToken ct = default)
    {
        if (query is null)
        {
            throw new ArgumentNullException(nameof(query));
        }

        lock (_gate)
        {
            return Task.FromResult(Summarize(query, bucket, offset));
        }
    }

    // ---- keeping ------------------------------------------------------------------------------------

    private void Put(ChatRunRecord record)
    {
        if (_byId.ContainsKey(record.Id))
        {
            Remove(record.Id);
        }

        if (_count == _records.Length)
        {
            var size = _records.Length * 2;
            Array.Resize(ref _records, size);
            Array.Resize(ref _modelIndexes, size);
            Array.Resize(ref _rows, size);
        }

        var models = new int[record.Models.Count == 0 && record.Model is { Length: > 0 } ? 1 : record.Models.Count];
        var mask = 0;
        for (var i = 0; i < models.Length; i++)
        {
            var name = record.Models.Count == 0 ? record.Model! : record.Models[i].Model;
            models[i] = IndexOf(_models, _modelIndex, name);
            mask |= models[i] < 31 ? 1 << models[i] : 1 << 31;
        }

        var row = new Row
        {
            Start = record.StartedAt.UtcTicks,
            Duration = record.DurationMs,
            Cost = record.Cost is { } c ? (double)c : double.NaN,
            Tokens = record.TotalTokens,
            ModelMask = mask,
            Agent = record.Agent is { Length: > 0 } agent ? IndexOf(_agents, _agentIndex, agent) : -1,
            Outcome = (byte)record.Outcome,
            Tools = record.ToolCalls,
            Seq = _seq++,
        };

        if (_count > 0 && row.Start < _rows[_count - 1].Start)
        {
            _sorted = false;
        }

        _records[_count] = record;
        _modelIndexes[_count] = models;
        _rows[_count] = row;
        _count++;
        _byId[record.Id] = record;
    }

    private void Remove(string id)
    {
        var at = -1;
        for (var i = 0; i < _count; i++)
        {
            if (_records[i].Id == id)
            {
                at = i;
                break;
            }
        }

        if (at < 0)
        {
            return;
        }

        var tail = _count - at - 1;
        Array.Copy(_records, at + 1, _records, at, tail);
        Array.Copy(_modelIndexes, at + 1, _modelIndexes, at, tail);
        Array.Copy(_rows, at + 1, _rows, at, tail);
        _count--;
        _records[_count] = null!;
        _modelIndexes[_count] = null!;
        _byId.Remove(id);
    }

    private static int IndexOf(List<string> names, Dictionary<string, int> index, string name)
    {
        if (!index.TryGetValue(name, out var i))
        {
            i = names.Count;
            names.Add(name);
            index[name] = i;
        }

        return i;
    }

    // Runs added out of order are put in order (by start, then the order they came in) before a read.
    private void EnsureSorted()
    {
        if (_sorted)
        {
            return;
        }

        var order = new int[_count];
        for (var i = 0; i < _count; i++)
        {
            order[i] = i;
        }

        var rows = _rows;
        Array.Sort(order, (a, b) =>
        {
            var c = rows[a].Start.CompareTo(rows[b].Start);
            return c != 0 ? c : rows[a].Seq.CompareTo(rows[b].Seq);
        });

        var records = new ChatRunRecord[_records.Length];
        var indexes = new int[_records.Length][];
        var sortedRows = new Row[_records.Length];
        for (var i = 0; i < _count; i++)
        {
            records[i] = _records[order[i]];
            indexes[i] = _modelIndexes[order[i]];
            sortedRows[i] = _rows[order[i]];
        }

        (_records, _modelIndexes, _rows, _sorted) = (records, indexes, sortedRows, true);
    }

    // ---- matching -----------------------------------------------------------------------------------

    // The rows that match the query's filters, ascending by start, into _matches; returns how many.
    private int Match(ChatRunQuery q)
    {
        EnsureSorted();
        var lo = q.From is { } from ? LowerBound(from.UtcTicks) : 0;
        var hi = q.To is { } to ? LowerBound(to.UtcTicks) : _count;
        if (hi <= lo)
        {
            return 0;
        }

        var modelBit = 0;
        string? modelName = null;
        if (q.Model is { Length: > 0 } model)
        {
            if (!_modelIndex.TryGetValue(model, out var m))
            {
                return 0;
            }

            modelBit = m < 31 ? 1 << m : 1 << 31;
            modelName = m < 31 ? null : model;
        }

        var agent = -2;
        if (q.Agent is { Length: > 0 } agentName)
        {
            if (!_agentIndex.TryGetValue(agentName, out agent))
            {
                return 0;
            }
        }

        var outcome = q.Outcome is { } o ? (int)o : -1;
        var text = q.Text is { } t && t.Trim().Length > 0 ? t.Trim() : null;
        if (_matches.Length < hi - lo)
        {
            _matches = new int[Math.Max(hi - lo, _matches.Length * 2)];
        }

        var n = 0;
        for (var i = lo; i < hi; i++)
        {
            ref var row = ref _rows[i];
            if ((modelBit != 0 && (row.ModelMask & modelBit) == 0) ||
                (agent != -2 && row.Agent != agent) ||
                (outcome >= 0 && row.Outcome != outcome) ||
                (modelName is not null && !_records[i].UsesModel(modelName)) ||
                (text is not null && !HasText(_records[i], text)))
            {
                continue;
            }

            _matches[n++] = i;
        }

        return n;
    }

    private int LowerBound(long ticks)
    {
        int lo = 0, hi = _count;
        while (lo < hi)
        {
            var mid = (lo + hi) >>> 1;
            if (_rows[mid].Start < ticks)
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid;
            }
        }

        return lo;
    }

    private static bool HasText(ChatRunRecord r, string text)
    {
        static bool In(string? s, string t) => s is not null && s.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0;
        if (In(r.Id, text) || In(r.Title, text) || In(r.Error, text) || In(r.Agent, text) || In(r.Model, text))
        {
            return true;
        }

        foreach (var m in r.Models)
        {
            if (In(m.Model, text))
            {
                return true;
            }
        }

        if (r.Tags is { } tags)
        {
            foreach (var tag in tags)
            {
                if (In(tag.Value, text))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // ---- a page -------------------------------------------------------------------------------------

    private ChatRunPage Query(ChatRunQuery q)
    {
        var n = Match(q);
        var skip = Math.Max(0, q.Skip);
        var take = Math.Max(0, Math.Min(ChatRunQuery.MaxTake, q.Take));
        if (skip >= n || take == 0)
        {
            return new ChatRunPage(Array.Empty<ChatRunRecord>(), n);
        }

        var count = Math.Min(take, n - skip);
        var items = new ChatRunRecord[count];
        if (q.Sort == ChatRunSort.Started)
        {
            // Already in order of start.
            for (var k = 0; k < count; k++)
            {
                items[k] = _records[_matches[q.Descending ? n - 1 - skip - k : skip + k]];
            }

            return new ChatRunPage(items, n);
        }

        var key = KeyOf(q.Sort);
        var want = skip + count;
        int[] order;
        if (want <= SelectBelow && want < n / 4)
        {
            order = Top(n, want, key, q.Descending);
        }
        else
        {
            order = SortAll(n, key, q.Descending);
        }

        for (var k = 0; k < count; k++)
        {
            items[k] = _records[order[skip + k]];
        }

        return new ChatRunPage(items, n);
    }

    private Func<int, double> KeyOf(ChatRunSort sort)
    {
        var rows = _rows;
        switch (sort)
        {
            case ChatRunSort.Duration:
                return i => rows[i].Duration;
            case ChatRunSort.Cost:
                return i => double.IsNaN(rows[i].Cost) ? -1 : rows[i].Cost;
            case ChatRunSort.Tokens:
                return i => rows[i].Tokens;
            case ChatRunSort.ToolCalls:
                return i => rows[i].Tools;
            case ChatRunSort.Outcome:
                return i => rows[i].Outcome;
            case ChatRunSort.Agent:
            {
                var rank = Ranks(_agents);
                return i => rows[i].Agent < 0 ? -1 : rank[rows[i].Agent];
            }

            case ChatRunSort.Model:
            {
                var rank = Ranks(_models);
                var indexes = _modelIndexes;
                return i => indexes[i].Length == 0 ? -1 : rank[indexes[i][0]];
            }

            default:
                return i => rows[i].Start;
        }
    }

    // Each name's place in alphabetical order.
    private static int[] Ranks(List<string> names)
    {
        var order = new int[names.Count];
        for (var i = 0; i < order.Length; i++)
        {
            order[i] = i;
        }

        Array.Sort(order, (a, b) => StringComparer.OrdinalIgnoreCase.Compare(names[a], names[b]));
        var rank = new int[names.Count];
        for (var i = 0; i < order.Length; i++)
        {
            rank[order[i]] = i;
        }

        return rank;
    }

    // Every match sorted by key; equal keys by start (newest first when descending). Returns row indexes.
    private int[] SortAll(int n, Func<int, double> key, bool descending)
    {
        var keys = new double[n];
        var order = new int[n];
        for (var k = 0; k < n; k++)
        {
            order[k] = _matches[k];
            keys[k] = key(order[k]);
        }

        Array.Sort(keys, order);
        // Array.Sort is not stable: equal keys back in the order of start.
        for (var s = 0; s < n;)
        {
            var e = s + 1;
            while (e < n && keys[e] == keys[s])
            {
                e++;
            }

            if (e - s > 1)
            {
                Array.Sort(order, s, e - s);
            }

            s = e;
        }

        if (descending)
        {
            Array.Reverse(order);
        }

        return order;
    }

    // The best `want` matches in order, by selection: one pass, a sorted window of `want`.
    private int[] Top(int n, int want, Func<int, double> key, bool descending)
    {
        var keys = new double[want];
        var order = new int[want];
        var size = 0;
        for (var k = 0; k < n; k++)
        {
            var i = _matches[k];
            var v = key(i);
            // Better: a larger key when descending (a later start wins a tie, as matches come oldest
            // first), a smaller one when ascending (an earlier start wins).
            if (size == want && (descending ? v < keys[size - 1] : v >= keys[size - 1]))
            {
                continue;
            }

            // Where it goes: after every entry at least as good.
            int lo = 0, hi = size;
            while (lo < hi)
            {
                var mid = (lo + hi) >>> 1;
                var better = descending ? keys[mid] > v : keys[mid] <= v;
                if (better)
                {
                    lo = mid + 1;
                }
                else
                {
                    hi = mid;
                }
            }

            var last = Math.Min(size, want - 1);
            Array.Copy(keys, lo, keys, lo + 1, last - lo);
            Array.Copy(order, lo, order, lo + 1, last - lo);
            keys[lo] = v;
            order[lo] = i;
            size = Math.Min(want, size + 1);
        }

        return order;
    }

    // ---- a summary ----------------------------------------------------------------------------------

    private ChatUsageSummary Summarize(ChatRunQuery q, ChatUsageBucket bucket, TimeSpan offset)
    {
        var n = Match(q);
        var from = q.From ?? (n > 0 ? _records[_matches[0]].StartedAt : DateTimeOffset.UtcNow);
        var to = q.To ?? (n > 0 ? _records[_matches[n - 1]].StartedAt.AddTicks(1) : from.AddTicks(1));
        var starts = ChatUsageMath.Starts(from, to > from ? to : from.AddTicks(1), bucket, offset);
        var b = starts.Count;
        var edges = new long[b + 1];
        for (var k = 0; k < b; k++)
        {
            edges[k] = starts[k].UtcTicks;
        }

        edges[b] = long.MaxValue;
        var m = _models.Count;
        var runs = new int[b];
        var errors = new int[b];
        var stopped = new int[b];
        var blocked = new int[b];
        var input = new long[b];
        var output = new long[b];
        var cachedTokens = new long[b];
        var cost = new double[b];
        var tools = 0L;
        var modelRuns = new int[b * m];
        var modelTokens = new long[b * m];
        var modelCost = new double[b * m];
        var modelErrors = new int[m];
        var modelIn = new long[m];
        var modelOut = new long[m];
        var modelCached = new long[m];
        var modelMs = new double[m];
        var durations = new double[n];
        var segment = new int[b + 1];

        var at = 0;
        for (var k = 0; k < n; k++)
        {
            var i = _matches[k];
            ref var row = ref _rows[i];
            while (row.Start >= edges[at + 1])
            {
                at++;
                segment[at] = k;
            }

            var r = _records[i];
            runs[at]++;
            switch ((RunRecordOutcome)row.Outcome)
            {
                case RunRecordOutcome.Error:
                    errors[at]++;
                    break;
                case RunRecordOutcome.Stopped:
                    stopped[at]++;
                    break;
                case RunRecordOutcome.Blocked:
                    blocked[at]++;
                    break;
            }

            input[at] += r.InputTokens;
            output[at] += r.OutputTokens;
            cachedTokens[at] += r.CachedInputTokens;
            if (!double.IsNaN(row.Cost))
            {
                cost[at] += row.Cost;
            }

            tools += row.Tools;
            durations[k] = row.Duration;
            var indexes = _modelIndexes[i];
            for (var x = 0; x < indexes.Length; x++)
            {
                var mi = indexes[x];
                var cell = at * m + mi;
                modelRuns[cell]++;
                if (r.Models.Count > x)
                {
                    var usage = r.Models[x];
                    modelTokens[cell] += usage.InputTokens + usage.OutputTokens + usage.CachedInputTokens;
                    modelCost[cell] += usage.Cost is { } c ? (double)c : 0;
                    modelIn[mi] += usage.InputTokens;
                    modelOut[mi] += usage.OutputTokens;
                    modelCached[mi] += usage.CachedInputTokens;
                }

                modelMs[mi] += row.Duration;
                if (row.Outcome == (byte)RunRecordOutcome.Error)
                {
                    modelErrors[mi]++;
                }
            }
        }

        for (var k = at + 1; k <= b; k++)
        {
            segment[k] = n;
        }

        // Percentiles: the whole range from a sorted copy; each bucket from its segment, sorted in place.
        var all = (double[])durations.Clone();
        Array.Sort(all);
        double sumMs = 0;
        foreach (var d in all)
        {
            sumMs += d;
        }

        // The models with runs in the range, by name; each bucket lists them in that order.
        var present = new List<int>();
        for (var mi = 0; mi < m; mi++)
        {
            var any = 0;
            for (var k = 0; k < b && any == 0; k++)
            {
                any = modelRuns[k * m + mi];
            }

            if (any > 0)
            {
                present.Add(mi);
            }
        }

        present.Sort((x, y) => StringComparer.OrdinalIgnoreCase.Compare(_models[x], _models[y]));
        var models = new ChatModelTotals[present.Count];
        for (var p = 0; p < present.Count; p++)
        {
            var mi = present[p];
            int mRuns = 0;
            double mCost = 0;
            for (var k = 0; k < b; k++)
            {
                mRuns += modelRuns[k * m + mi];
                mCost += modelCost[k * m + mi];
            }

            models[p] = new ChatModelTotals
            {
                Model = _models[mi],
                Runs = mRuns,
                Errors = modelErrors[mi],
                InputTokens = modelIn[mi],
                OutputTokens = modelOut[mi],
                CachedInputTokens = modelCached[mi],
                Cost = mCost,
                AverageMs = mRuns == 0 ? 0 : modelMs[mi] / mRuns,
            };
        }

        var points = new ChatUsagePoint[b];
        long totalIn = 0, totalOut = 0, totalCached = 0;
        int totalErrors = 0, totalStopped = 0, totalBlocked = 0;
        double totalCost = 0;
        for (var k = 0; k < b; k++)
        {
            var s = segment[k];
            var len = segment[k + 1] - s;
            if (len > 1)
            {
                Array.Sort(durations, s, len);
            }

            var slices = new ChatModelSlice[present.Count];
            for (var p = 0; p < present.Count; p++)
            {
                var cell = k * m + present[p];
                slices[p] = new ChatModelSlice { Runs = modelRuns[cell], Tokens = modelTokens[cell], Cost = modelCost[cell] };
            }

            points[k] = new ChatUsagePoint
            {
                Start = starts[k],
                Runs = runs[k],
                Errors = errors[k],
                Stopped = stopped[k],
                Blocked = blocked[k],
                InputTokens = input[k],
                OutputTokens = output[k],
                CachedInputTokens = cachedTokens[k],
                Cost = cost[k],
                P50Ms = ChatUsageMath.Percentile(durations, s, len, 0.5),
                P95Ms = ChatUsageMath.Percentile(durations, s, len, 0.95),
                ByModel = slices,
            };
            totalIn += input[k];
            totalOut += output[k];
            totalCached += cachedTokens[k];
            totalErrors += errors[k];
            totalStopped += stopped[k];
            totalBlocked += blocked[k];
            totalCost += cost[k];
        }

        return new ChatUsageSummary
        {
            From = starts[0],
            To = to,
            Bucket = bucket,
            OffsetMinutes = (int)Math.Round(offset.TotalMinutes),
            Totals = new ChatUsageTotals
            {
                Runs = n,
                Errors = totalErrors,
                Stopped = totalStopped,
                Blocked = totalBlocked,
                InputTokens = totalIn,
                OutputTokens = totalOut,
                CachedInputTokens = totalCached,
                Cost = totalCost,
                ToolCalls = tools,
                P50Ms = ChatUsageMath.Percentile(all, 0.5),
                P95Ms = ChatUsageMath.Percentile(all, 0.95),
                AverageMs = n == 0 ? 0 : sumMs / n,
            },
            Models = models,
            Points = points,
        };
    }
}
