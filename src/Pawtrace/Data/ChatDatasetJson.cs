// A dataset as JSON, one array of values per column ("typed columns"): the shape of GET /datasets/{id}
// (HttpChatDataSource in Pawtrace.AgUi) and of the inline "data" of a view spec. Written and read by hand
// with Utf8JsonWriter / JsonDocument: no reflection, and no object per row.
//
// {
//   "id": "orders", "title": "Orders by region",
//   "columns": [
//     { "name": "region", "type": "text", "label": "Region", "values": ["North", "South"] },
//     { "name": "revenue", "type": "number", "label": "Revenue", "unit": "€", "format": "N0", "values": [1200.5, 980] },
//     { "name": "day", "type": "date", "values": ["2026-01-01", "2026-01-02T08:30:00Z"] },
//     { "name": "repeat", "type": "boolean", "values": [true, null] }
//   ]
// }
//
// Missing values are null. Dates are ISO 8601 strings (no zone means UTC) or Unix milliseconds.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Pawtrace.Data;

/// <summary>Reads and writes datasets as typed-column JSON (see docs/views.md).</summary>
public static class ChatDatasetJson
{
    /// <summary>The dataset as JSON.</summary>
    public static string Write(ChatDataset dataset)
    {
        using var stream = new MemoryStream();
        Write(dataset, stream);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>Writes the dataset as JSON (UTF-8) to <paramref name="stream"/>.</summary>
    public static void Write(ChatDataset dataset, Stream stream)
    {
        if (dataset is null)
        {
            throw new ArgumentNullException(nameof(dataset));
        }

        using var w = new Utf8JsonWriter(stream);
        Write(dataset, w);
        w.Flush();
    }

    /// <summary>Writes the dataset as a JSON object.</summary>
    public static void Write(ChatDataset dataset, Utf8JsonWriter w)
    {
        w.WriteStartObject();
        if (!dataset.IsInline)
        {
            w.WriteString("id", dataset.Id);
        }

        if (dataset.Title is { } title)
        {
            w.WriteString("title", title);
        }

        w.WriteNumber("rowCount", dataset.RowCount);
        w.WriteStartArray("columns");
        foreach (var c in dataset.Columns)
        {
            w.WriteStartObject();
            w.WriteString("name", c.Name);
            w.WriteString("type", ChatColumn.TypeName(c.Type));
            if (c.Label != c.Name)
            {
                w.WriteString("label", c.Label);
            }

            if (c.Unit is { } unit)
            {
                w.WriteString("unit", unit);
            }

            if (c.Format is { } format)
            {
                w.WriteString("format", format);
            }

            w.WriteStartArray("values");
            for (var i = 0; i < c.Length; i++)
            {
                if (c.IsMissing(i))
                {
                    w.WriteNullValue();
                    continue;
                }

                switch (c.Type)
                {
                    case ChatColumnType.Number:
                        w.WriteNumberValue(c.NumberAt(i));
                        break;
                    case ChatColumnType.Date:
                        w.WriteStringValue(ChatValues.IsoDate(c.NumberAt(i)));
                        break;
                    case ChatColumnType.Boolean:
                        w.WriteBooleanValue(c.BooleanAt(i) == true);
                        break;
                    default:
                        w.WriteStringValue(c.TextAt(i));
                        break;
                }
            }

            w.WriteEndArray();
            w.WriteEndObject();
        }

        w.WriteEndArray();
        w.WriteEndObject();
    }

    /// <summary>
    /// Reads a dataset. <paramref name="fallbackId"/> names it when the JSON has no "id". Throws
    /// <see cref="FormatException"/> with what is wrong (a missing name, an unknown type, columns of
    /// different lengths, a value of the wrong type).
    /// </summary>
    public static ChatDataset Read(string json, string? fallbackId = null)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json ?? throw new ArgumentNullException(nameof(json)));
        }
        catch (JsonException ex)
        {
            throw new FormatException("The dataset is not valid JSON: " + ex.Message, ex);
        }

        using (document)
        {
            return Read(document.RootElement, fallbackId);
        }
    }

    /// <summary>Reads a dataset from a stream of UTF-8 JSON.</summary>
    public static async Task<ChatDataset> ReadAsync(Stream stream, string? fallbackId = null, CancellationToken ct = default)
    {
        JsonDocument document;
        try
        {
            document = await JsonDocument.ParseAsync(stream, default, ct).ConfigureAwait(false);
        }
        catch (JsonException ex)
        {
            throw new FormatException("The dataset is not valid JSON: " + ex.Message, ex);
        }

        using (document)
        {
            return Read(document.RootElement, fallbackId);
        }
    }

    /// <summary>Reads a dataset from a JSON object (see the shape above).</summary>
    public static ChatDataset Read(JsonElement root, string? fallbackId = null)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new FormatException("A dataset is a JSON object with \"columns\".");
        }

        var id = String(root, "id") ?? fallbackId ?? ChatDataset.InlineId;
        var title = String(root, "title");
        if (!root.TryGetProperty("columns", out var columns) || columns.ValueKind != JsonValueKind.Array)
        {
            throw new FormatException("A dataset needs \"columns\": an array of { name, type, values }.");
        }

        var list = new List<ChatColumn>();
        var n = 0;
        foreach (var column in columns.EnumerateArray())
        {
            n++;
            list.Add(Column(column, n));
        }

        try
        {
            return new ChatDataset(id, list, title);
        }
        catch (ArgumentException ex)
        {
            throw new FormatException(ex.Message.Split('\r', '\n')[0].Replace(" (Parameter 'columns')", ""), ex);
        }
    }

    private static ChatColumn Column(JsonElement column, int n)
    {
        if (column.ValueKind != JsonValueKind.Object)
        {
            throw new FormatException($"Column {n} is not an object.");
        }

        var name = String(column, "name");
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new FormatException($"Column {n} has no \"name\".");
        }

        var typeName = String(column, "type") ?? "text";
        if (!ChatColumn.TryParseType(typeName, out var type))
        {
            throw new FormatException($"Column \"{name}\" has type \"{typeName}\"; use number, date, text or boolean.");
        }

        if (!column.TryGetProperty("values", out var values) || values.ValueKind != JsonValueKind.Array)
        {
            throw new FormatException($"Column \"{name}\" needs \"values\": an array.");
        }

        var (label, unit, format) = (String(column, "label"), String(column, "unit"), String(column, "format"));
        var count = values.GetArrayLength();
        var i = 0;
        switch (type)
        {
            case ChatColumnType.Number:
            {
                var a = new double[count];
                foreach (var v in values.EnumerateArray())
                {
                    a[i++] = v.ValueKind switch
                    {
                        JsonValueKind.Number => v.GetDouble(),
                        JsonValueKind.Null => double.NaN,
                        JsonValueKind.String when double.TryParse(v.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) => d,
                        _ => throw Wrong(name!, "a number", i, v),
                    };
                }

                return ChatColumn.Number(name!, a, label, unit, format);
            }

            case ChatColumnType.Date:
            {
                var a = new double[count];
                foreach (var v in values.EnumerateArray())
                {
                    a[i++] = v.ValueKind switch
                    {
                        JsonValueKind.Number => v.GetDouble(),
                        JsonValueKind.Null => double.NaN,
                        JsonValueKind.String when ChatValues.TryParseDate(v.GetString(), out var ms) => ms,
                        _ => throw Wrong(name!, "an ISO 8601 date", i, v),
                    };
                }

                return ChatColumn.Date(name!, a, label, format);
            }

            case ChatColumnType.Boolean:
            {
                var a = new bool?[count];
                foreach (var v in values.EnumerateArray())
                {
                    a[i++] = v.ValueKind switch
                    {
                        JsonValueKind.True => true,
                        JsonValueKind.False => false,
                        JsonValueKind.Null => null,
                        _ => throw Wrong(name!, "true or false", i, v),
                    };
                }

                return ChatColumn.Boolean(name!, a, label);
            }

            default:
            {
                var a = new string?[count];
                foreach (var v in values.EnumerateArray())
                {
                    a[i++] = v.ValueKind switch
                    {
                        JsonValueKind.String => v.GetString(),
                        JsonValueKind.Null => null,
                        JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => v.GetRawText(),
                        _ => throw Wrong(name!, "text", i, v),
                    };
                }

                return ChatColumn.Text(name!, a, label);
            }
        }
    }

    private static FormatException Wrong(string column, string expected, int index, JsonElement value) =>
        new($"Column \"{column}\", value {index}: expected {expected}, got {Shorten(value.GetRawText())}.");

    private static string Shorten(string s) => s.Length > 40 ? s.Substring(0, 40) + "…" : s;

    private static string? String(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
