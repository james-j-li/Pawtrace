// One typed column of a ChatDataset: its metadata (name, label, type, unit, format) and its values in
// one array per column (double[] for numbers and dates, string?[] for text, bool?[] for booleans), so a
// million numeric rows are a million doubles rather than a million row objects.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Pawtrace.Data;

/// <summary>What a <see cref="ChatColumn"/> holds.</summary>
public enum ChatColumnType
{
    /// <summary>Numbers (doubles; NaN is a missing value).</summary>
    Number,

    /// <summary>Instants, kept as Unix time in milliseconds (UTC; NaN is a missing value).</summary>
    Date,

    /// <summary>Text (null is a missing value).</summary>
    Text,

    /// <summary>True or false (null is a missing value).</summary>
    Boolean,
}

/// <summary>
/// A column of a <see cref="ChatDataset"/>. Make one with <see cref="Number"/>, <see cref="Date(string, double[], string?, string?)"/>,
/// <see cref="Text"/> or <see cref="Boolean"/>. The arrays it is given are kept, not copied: do not
/// change them afterwards.
/// </summary>
public sealed class ChatColumn
{
    private readonly double[]? _numbers;
    private readonly string?[]? _texts;
    private readonly bool?[]? _booleans;

    private ChatColumn(string name, ChatColumnType type, int length, double[]? numbers, string?[]? texts, bool?[]? booleans, string? label, string? unit, string? format)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("A column needs a name.", nameof(name));
        }

        Name = name;
        Type = type;
        Length = length;
        _numbers = numbers;
        _texts = texts;
        _booleans = booleans;
        Label = string.IsNullOrWhiteSpace(label) ? name : label!;
        Unit = string.IsNullOrWhiteSpace(unit) ? null : unit;
        Format = string.IsNullOrWhiteSpace(format) ? null : format;
    }

    /// <summary>The column's id in specs ("revenue"). Unique in its dataset.</summary>
    public string Name { get; }

    /// <summary>What people read ("Revenue"). Defaults to <see cref="Name"/>.</summary>
    public string Label { get; }

    public ChatColumnType Type { get; }

    /// <summary>The unit of a number column ("€", "°C", "ms"), shown with axis labels and figures.</summary>
    public string? Unit { get; }

    /// <summary>A .NET format string for display ("N0", "P1", "yyyy-MM-dd"), invariant culture. Optional.</summary>
    public string? Format { get; }

    /// <summary>The number of values.</summary>
    public int Length { get; }

    /// <summary>A number or date column: one is drawn on a chart's axis.</summary>
    public bool IsNumeric => Type is ChatColumnType.Number or ChatColumnType.Date;

    /// <summary>A number column.</summary>
    public static ChatColumn Number(string name, double[] values, string? label = null, string? unit = null, string? format = null) =>
        new(name, ChatColumnType.Number, (values ?? throw new ArgumentNullException(nameof(values))).Length, values, null, null, label, unit, format);

    /// <summary>A date column of Unix times in milliseconds (UTC).</summary>
    public static ChatColumn Date(string name, double[] unixMilliseconds, string? label = null, string? format = null) =>
        new(name, ChatColumnType.Date, (unixMilliseconds ?? throw new ArgumentNullException(nameof(unixMilliseconds))).Length, unixMilliseconds, null, null, label, null, format);

    /// <summary>A date column.</summary>
    public static ChatColumn Date(string name, IReadOnlyList<DateTimeOffset> values, string? label = null, string? format = null)
    {
        if (values is null)
        {
            throw new ArgumentNullException(nameof(values));
        }

        var ms = new double[values.Count];
        for (var i = 0; i < ms.Length; i++)
        {
            ms[i] = values[i].ToUnixTimeMilliseconds();
        }

        return Date(name, ms, label, format);
    }

    /// <summary>A text column.</summary>
    public static ChatColumn Text(string name, string?[] values, string? label = null) =>
        new(name, ChatColumnType.Text, (values ?? throw new ArgumentNullException(nameof(values))).Length, null, values, null, label, null, null);

    /// <summary>A true/false column.</summary>
    public static ChatColumn Boolean(string name, bool?[] values, string? label = null) =>
        new(name, ChatColumnType.Boolean, (values ?? throw new ArgumentNullException(nameof(values))).Length, null, null, values, label, null, null);

    /// <summary>The values of a number or date column (dates as Unix milliseconds); empty for the others.</summary>
    public ReadOnlySpan<double> GetNumbers() => _numbers;

    // The array itself, for a chart that keeps it rather than copying a million values (Pawtrace.Views).
    internal double[]? NumberArray => _numbers;

    /// <summary>Row <paramref name="row"/> of a number or date column; NaN for a missing value or another type.</summary>
    public double NumberAt(int row) => _numbers is { } n ? n[row] : double.NaN;

    /// <summary>Row <paramref name="row"/> of a date column, or null.</summary>
    public DateTimeOffset? DateAt(int row) =>
        Type == ChatColumnType.Date && _numbers is { } n && !double.IsNaN(n[row]) ? ChatValues.FromUnixMs(n[row]) : null;

    /// <summary>Row <paramref name="row"/> of a text column, or null.</summary>
    public string? TextAt(int row) => _texts?[row];

    /// <summary>Row <paramref name="row"/> of a true/false column, or null.</summary>
    public bool? BooleanAt(int row) => _booleans?[row];

    /// <summary>Whether row <paramref name="row"/> has no value.</summary>
    public bool IsMissing(int row) => Type switch
    {
        ChatColumnType.Text => _texts![row] is null,
        ChatColumnType.Boolean => _booleans![row] is null,
        _ => double.IsNaN(_numbers![row]),
    };

    /// <summary>Row <paramref name="row"/> for people: formatted with <see cref="Format"/>, invariant culture, no unit. "" when missing.</summary>
    public string Display(int row)
    {
        if (IsMissing(row))
        {
            return "";
        }

        return Type switch
        {
            ChatColumnType.Number => ChatValues.Number(_numbers![row], Format),
            ChatColumnType.Date => ChatValues.Date(_numbers![row], Format),
            ChatColumnType.Boolean => _booleans![row] == true ? "Yes" : "No",
            _ => _texts![row]!,
        };
    }

    /// <summary>Row <paramref name="row"/> as data (CSV, JSON text): round-trip numbers, ISO 8601 dates, true/false. "" when missing.</summary>
    public string Raw(int row)
    {
        if (IsMissing(row))
        {
            return "";
        }

        return Type switch
        {
            ChatColumnType.Number => _numbers![row].ToString("R", CultureInfo.InvariantCulture),
            ChatColumnType.Date => ChatValues.IsoDate(_numbers![row]),
            ChatColumnType.Boolean => _booleans![row] == true ? "true" : "false",
            _ => _texts![row]!,
        };
    }

    /// <summary>The type's name in specs and JSON: "number", "date", "text" or "boolean".</summary>
    public static string TypeName(ChatColumnType type) => type switch
    {
        ChatColumnType.Number => "number",
        ChatColumnType.Date => "date",
        ChatColumnType.Boolean => "boolean",
        _ => "text",
    };

    /// <summary>Reads a type name ("number", "date", "text", "boolean"; any case); false for another.</summary>
    public static bool TryParseType(string? name, out ChatColumnType type)
    {
        switch (name?.Trim().ToLowerInvariant())
        {
            case "number":
            case "numeric":
                type = ChatColumnType.Number;
                return true;
            case "date":
            case "datetime":
            case "time":
                type = ChatColumnType.Date;
                return true;
            case "text":
            case "string":
                type = ChatColumnType.Text;
                return true;
            case "boolean":
            case "bool":
                type = ChatColumnType.Boolean;
                return true;
            default:
                type = ChatColumnType.Text;
                return false;
        }
    }
}

/// <summary>How Pawtrace writes values: invariant culture, so a chart reads the same everywhere.</summary>
public static class ChatValues
{
    private static readonly DateTimeOffset Epoch = new(1970, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>A Unix time in milliseconds as a date.</summary>
    public static DateTimeOffset FromUnixMs(double ms) => Epoch.AddMilliseconds(ms);

    /// <summary>A number with <paramref name="format"/>, or grouped with up to two decimals.</summary>
    public static string Number(double value, string? format = null)
    {
        if (double.IsNaN(value))
        {
            return "";
        }

        if (format is { Length: > 0 })
        {
            try
            {
                return value.ToString(format, CultureInfo.InvariantCulture);
            }
            catch (FormatException)
            {
                // An unusable format from a spec: fall back to the default.
            }
        }

        return value.ToString(Math.Abs(value) >= 100 ? "#,##0.#" : "#,##0.##", CultureInfo.InvariantCulture);
    }

    /// <summary>A number in a few characters: 1.2M, 45.3K, 812, 0.42.</summary>
    public static string Compact(double value)
    {
        if (double.IsNaN(value))
        {
            return "";
        }

        var a = Math.Abs(value);
        return a >= 1e9 ? (value / 1e9).ToString("0.#", CultureInfo.InvariantCulture) + "B"
            : a >= 1e6 ? (value / 1e6).ToString("0.#", CultureInfo.InvariantCulture) + "M"
            : a >= 1e4 ? (value / 1e3).ToString("0.#", CultureInfo.InvariantCulture) + "K"
            : a >= 100 ? value.ToString("#,##0", CultureInfo.InvariantCulture)
            : value.ToString("0.##", CultureInfo.InvariantCulture);
    }

    /// <summary>A date (Unix milliseconds) with <paramref name="format"/>, or yyyy-MM-dd (with the time when it has one).</summary>
    public static string Date(double unixMs, string? format = null)
    {
        if (double.IsNaN(unixMs))
        {
            return "";
        }

        var t = FromUnixMs(unixMs).UtcDateTime;
        if (format is { Length: > 0 })
        {
            try
            {
                return t.ToString(format, CultureInfo.InvariantCulture);
            }
            catch (FormatException)
            {
            }
        }

        return t.ToString(t.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    }

    /// <summary>ISO 8601: yyyy-MM-dd for a midnight (UTC), else yyyy-MM-ddTHH:mm:ss(.fff)Z.</summary>
    public static string IsoDate(double unixMs)
    {
        var t = FromUnixMs(unixMs).UtcDateTime;
        return t.TimeOfDay == TimeSpan.Zero
            ? t.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : t.ToString(t.Millisecond != 0 ? "yyyy-MM-dd'T'HH:mm:ss.fff'Z'" : "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
    }

    /// <summary>Reads an ISO 8601 date or date and time (no zone means UTC) as Unix milliseconds.</summary>
    public static bool TryParseDate(string? text, out double unixMs)
    {
        unixMs = double.NaN;
        // ISO 8601 only (yyyy-MM-dd...): "3 March" or "03/04/2026" mean different days in different places.
        if (string.IsNullOrWhiteSpace(text) || text!.Length < 10 || !char.IsDigit(text[0]) || !char.IsDigit(text[3]) || text[4] != '-' || text[7] != '-')
        {
            return false;
        }

        if (DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date))
        {
            unixMs = (date - Epoch).TotalMilliseconds;
            return true;
        }

        return false;
    }
}
