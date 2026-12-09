// What a chart draws, worked out from a spec and its dataset without a DOM (unit tested): the rows in
// x order, missing values left out, stacked series summed. The dataset's own arrays are handed to the
// chart unchanged when they are already in order and complete, so a million points are not copied.
using System;
using System.Collections.Generic;
using Pawtrace.Data;

namespace Pawtrace.Views;

internal sealed record PlotSeriesData(string Name, double[] X, double[] Y);

internal static class ChartData
{
    /// <summary>Points the chart draws: rows times series.</summary>
    public static long Points(ChartSpec spec, ChatDataset data) => (long)data.RowCount * Math.Max(1, spec.Y.Count);

    /// <summary>The series for BzPlot (x must be a number or date column).</summary>
    public static List<PlotSeriesData> ForPlot(ChartSpec spec, ChatDataset data)
    {
        var x = data.Column(spec.X) ?? throw new ArgumentException("Unknown x column.");
        var xs = x.NumberArray ?? throw new ArgumentException("x is not a number or date column.");
        var ys = new List<ChatColumn>();
        foreach (var name in spec.Y)
        {
            ys.Add(data.Column(name) ?? throw new ArgumentException("Unknown y column " + name));
        }

        var ordered = spec.Kind == ChartKind.Scatter || IsAscending(xs);
        var list = new List<PlotSeriesData>(ys.Count);
        if (spec.Stacked)
        {
            var rows = Rows(xs, ordered);
            var sx = Pick(xs, rows);
            var sum = new double[rows.Length];
            foreach (var y in ys)
            {
                var values = y.NumberArray!;
                var stacked = new double[rows.Length];
                for (var i = 0; i < rows.Length; i++)
                {
                    var v = values[rows[i]];
                    sum[i] += double.IsNaN(v) ? 0 : v;
                    stacked[i] = sum[i];
                }

                list.Add(new PlotSeriesData(y.Label, sx, stacked));
            }

            return list;
        }

        var xComplete = !HasNaN(xs);
        foreach (var y in ys)
        {
            var values = y.NumberArray!;
            if (ordered && xComplete && !HasNaN(values))
            {
                list.Add(new PlotSeriesData(y.Label, xs, values));
                continue;
            }

            var rows = Rows(xs, ordered);
            var keep = new List<int>(rows.Length);
            foreach (var r in rows)
            {
                if (!double.IsNaN(values[r]))
                {
                    keep.Add(r);
                }
            }

            var picked = keep.ToArray();
            list.Add(new PlotSeriesData(y.Label, Pick(xs, picked), Pick(values, picked)));
        }

        return list;
    }

    /// <summary>The rows for the SVG chart, in the order drawn: by x for a number or date x (not scatter), else as they are.</summary>
    public static int[] ForSvg(ChartSpec spec, ChatDataset data)
    {
        var x = data.Column(spec.X) ?? throw new ArgumentException("Unknown x column.");
        if (x.NumberArray is { } xs)
        {
            return Rows(xs, spec.Kind == ChartKind.Scatter || IsAscending(xs));
        }

        var all = new int[data.RowCount];
        for (var i = 0; i < all.Length; i++)
        {
            all[i] = i;
        }

        return all;
    }

    internal static bool IsAscending(double[] values)
    {
        for (var i = 1; i < values.Length; i++)
        {
            if (!(values[i] >= values[i - 1]))
            {
                return false;
            }
        }

        return values.Length == 0 || !double.IsNaN(values[0]);
    }

    private static bool HasNaN(double[] values)
    {
        foreach (var v in values)
        {
            if (double.IsNaN(v))
            {
                return true;
            }
        }

        return false;
    }

    // The rows whose x is known, in x order (a stable sort) unless already ordered.
    private static int[] Rows(double[] xs, bool ordered)
    {
        var count = 0;
        foreach (var v in xs)
        {
            if (!double.IsNaN(v))
            {
                count++;
            }
        }

        var rows = new int[count];
        var keys = new double[count];
        var k = 0;
        for (var i = 0; i < xs.Length; i++)
        {
            if (!double.IsNaN(xs[i]))
            {
                rows[k] = i;
                keys[k++] = xs[i];
            }
        }

        if (!ordered)
        {
            // Equal x keep their order: sort by (x, row).
            Array.Sort(keys, rows);
            var start = 0;
            for (var i = 1; i <= count; i++)
            {
                if (i == count || keys[i] != keys[start])
                {
                    Array.Sort(rows, start, i - start);
                    start = i;
                }
            }

        }

        return rows;
    }

    private static double[] Pick(double[] values, int[] rows)
    {
        var a = new double[rows.Length];
        for (var i = 0; i < rows.Length; i++)
        {
            a[i] = values[rows[i]];
        }

        return a;
    }
}

/// <summary>0, 1, 2 ... n-1 without an array: the grid's rows are the dataset's row indexes.</summary>
internal sealed class RowRange : IReadOnlyList<int>
{
    public RowRange(int count) => Count = count;

    public int Count { get; }

    public int this[int index] => (uint)index < (uint)Count ? index : throw new ArgumentOutOfRangeException(nameof(index));

    public IEnumerator<int> GetEnumerator()
    {
        for (var i = 0; i < Count; i++)
        {
            yield return i;
        }
    }

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
