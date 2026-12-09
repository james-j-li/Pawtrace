// A dataset as CSV (RFC 4180): comma separated, CRLF line ends, a field quoted when it holds a comma, a
// quote or a line break (quotes doubled), invariant culture, a header row of the columns' labels. Huge
// sets are capped: the result says how many rows it holds of how many.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Pawtrace.Data;

/// <summary>CSV text and how much of the data it holds.</summary>
public sealed record ChatCsvResult(string Text, int Rows, int TotalRows)
{
    /// <summary>Some rows were left out (the cap).</summary>
    public bool Truncated => Rows < TotalRows;

    /// <summary>For people, when <see cref="Truncated"/>: "The first 10,000 of 1,000,000 rows." Else null.</summary>
    public string? Note => Truncated
        ? string.Format(CultureInfo.InvariantCulture, "The first {0:N0} of {1:N0} rows.", Rows, TotalRows)
        : null;
}

/// <summary>Writes datasets as CSV.</summary>
public static class ChatCsv
{
    /// <summary>The most rows written unless the caller says otherwise.</summary>
    public const int DefaultMaxRows = 100_000;

    /// <summary>
    /// The dataset as CSV. <paramref name="columns"/> picks and orders columns by name (unknown names are
    /// skipped; null writes all). <paramref name="rows"/> picks and orders rows by index (a sorted or
    /// filtered view; null writes them in order). At most <paramref name="maxRows"/> rows are written.
    /// </summary>
    public static ChatCsvResult Write(ChatDataset dataset, IReadOnlyList<string>? columns = null, IReadOnlyList<int>? rows = null, int maxRows = DefaultMaxRows)
    {
        if (dataset is null)
        {
            throw new ArgumentNullException(nameof(dataset));
        }

        var picked = new List<ChatColumn>();
        if (columns is null)
        {
            picked.AddRange(dataset.Columns);
        }
        else
        {
            foreach (var name in columns)
            {
                if (dataset.Column(name) is { } c)
                {
                    picked.Add(c);
                }
            }
        }

        var total = rows?.Count ?? dataset.RowCount;
        var count = Math.Max(0, Math.Min(total, maxRows));
        var text = new StringBuilder(Math.Min(count, 4096) * Math.Max(1, picked.Count) * 8);
        for (var c = 0; c < picked.Count; c++)
        {
            if (c > 0)
            {
                text.Append(',');
            }

            Field(text, picked[c].Unit is { } unit ? picked[c].Label + " (" + unit + ")" : picked[c].Label);
        }

        text.Append("\r\n");
        for (var r = 0; r < count; r++)
        {
            var row = rows is null ? r : rows[r];
            for (var c = 0; c < picked.Count; c++)
            {
                if (c > 0)
                {
                    text.Append(',');
                }

                Field(text, picked[c].Raw(row));
            }

            text.Append("\r\n");
        }

        return new ChatCsvResult(text.ToString(), count, total);
    }

    /// <summary>Rows of plain strings as CSV (a header, then the rows), for views whose data is not a dataset.</summary>
    public static string Write(IReadOnlyList<string> header, IEnumerable<IReadOnlyList<string?>> rows)
    {
        var text = new StringBuilder();
        Line(text, header);
        foreach (var row in rows)
        {
            Line(text, row);
        }

        return text.ToString();
    }

    private static void Line(StringBuilder text, IReadOnlyList<string?> fields)
    {
        for (var i = 0; i < fields.Count; i++)
        {
            if (i > 0)
            {
                text.Append(',');
            }

            Field(text, fields[i] ?? "");
        }

        text.Append("\r\n");
    }

    /// <summary>Appends one field, quoted when it must be.</summary>
    public static void Field(StringBuilder text, string value)
    {
        if (value.IndexOfAny(Special) < 0)
        {
            text.Append(value);
            return;
        }

        text.Append('"').Append(value.Replace("\"", "\"\"")).Append('"');
    }

    private static readonly char[] Special = [',', '"', '\r', '\n'];
}
