// What an agent's reply asks to show: a chart, a table, stats or a timeline, each a typed spec (plain
// records, no reflection) that can come from a server or a model's tool call as JSON (ViewSpecJson).
// The data is passed by reference: a dataset id the app resolves, or a little data inline.
using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using Pawtrace.Data;

namespace Pawtrace.Views;

/// <summary>The view kinds Pawtrace draws (the names in <c>ChatUpdate.View(kind, ...)</c>).</summary>
public static class ViewKinds
{
    public const string Chart = "chart";
    public const string Table = "table";
    public const string Stats = "stats";
    public const string Timeline = "timeline";

    /// <summary>A view that could not be shown: its spec failed the checks (<see cref="ViewErrorSpec"/>).</summary>
    public const string Error = "view-error";

    /// <summary>The kind for a spec of one of Pawtrace's types, or null.</summary>
    public static string? Of(object? spec) => spec switch
    {
        ChartSpec => Chart,
        TableSpec => Table,
        StatSpec => Stats,
        TimelineSpec => Timeline,
        ViewErrorSpec => Error,
        _ => null,
    };
}

/// <summary>How a chart draws its series.</summary>
[JsonConverter(typeof(ViewEnumConverter<ChartKind>))]
public enum ChartKind
{
    Line,
    Area,
    Bar,
    Scatter,
}

/// <summary>The colour role of a figure or a timeline item. Colour is never the only signal: an icon or a sign goes with it.</summary>
[JsonConverter(typeof(ViewEnumConverter<ViewTone>))]
public enum ViewTone
{
    Neutral,
    Positive,
    Negative,
    Warning,
    Info,
}

/// <summary>How a table filter compares.</summary>
[JsonConverter(typeof(ViewEnumConverter<TableFilterOp>))]
public enum TableFilterOp
{
    Equals,
    NotEquals,
    Contains,
    Greater,
    GreaterOrEqual,
    Less,
    LessOrEqual,
}

/// <summary>The common part of specs drawn from a dataset: the title and where the data is.</summary>
public interface IDataViewSpec
{
    string? Title { get; }

    /// <summary>The id of a dataset in the app's <see cref="IChatDataSource"/>.</summary>
    string? Dataset { get; }

    /// <summary>Data inline in the spec, up to <see cref="ChatDataset.MaxInlineRows"/> rows. Either this or <see cref="Dataset"/>.</summary>
    ChatDataset? Data { get; }
}

/// <summary>
/// A chart: one or more number columns (<see cref="Y"/>, one series each) over <see cref="X"/> (a number
/// or date column; a text column for a few categories). JSON:
/// <c>{"title":"Revenue by month","dataset":"orders","x":"month","y":["revenue"],"kind":"bar","unit":"€","stacked":false}</c>.
/// </summary>
public sealed record ChartSpec : IDataViewSpec
{
    public string? Title { get; init; }

    public string? Dataset { get; init; }

    [JsonConverter(typeof(InlineDataConverter))]
    public ChatDataset? Data { get; init; }

    /// <summary>The column along the horizontal axis.</summary>
    public string X { get; init; } = "";

    /// <summary>The columns drawn, one series each (a single name is accepted in JSON too).</summary>
    [JsonConverter(typeof(StringListConverter))]
    public IReadOnlyList<string> Y { get; init; } = Array.Empty<string>();

    public ChartKind Kind { get; init; } = ChartKind.Line;

    /// <summary>The unit of the values ("€", "°C"); defaults to the first y column's unit.</summary>
    public string? Unit { get; init; }

    /// <summary>Stack the series (area and bar charts).</summary>
    public bool Stacked { get; init; }
}

/// <summary>The order of a table.</summary>
public sealed record TableSort
{
    public string Column { get; init; } = "";

    public bool Descending { get; init; }
}

/// <summary>A row filter of a table: rows where <see cref="Column"/> compares to <see cref="Value"/> with <see cref="Op"/>.</summary>
public sealed record TableFilter
{
    public string Column { get; init; } = "";

    public TableFilterOp Op { get; init; } = TableFilterOp.Equals;

    /// <summary>The value, as text: a number, an ISO date, true/false or text (a JSON number is accepted too).</summary>
    [JsonConverter(typeof(LenientStringConverter))]
    public string? Value { get; init; }
}

/// <summary>
/// A table of a dataset's rows, virtualised, sortable. JSON:
/// <c>{"title":"Largest orders","dataset":"orders","columns":["id","region","revenue"],"sort":{"column":"revenue","descending":true},"filter":[{"column":"region","op":"equals","value":"North"}],"pageSize":50}</c>.
/// </summary>
public sealed record TableSpec : IDataViewSpec
{
    public string? Title { get; init; }

    public string? Dataset { get; init; }

    [JsonConverter(typeof(InlineDataConverter))]
    public ChatDataset? Data { get; init; }

    /// <summary>The columns shown, in order; null shows all.</summary>
    [JsonConverter(typeof(StringListConverter))]
    public IReadOnlyList<string>? Columns { get; init; }

    public TableSort? Sort { get; init; }

    public IReadOnlyList<TableFilter>? Filter { get; init; }

    /// <summary>Rows per page (1 to 500); null scrolls through all rows.</summary>
    public int? PageSize { get; init; }
}

/// <summary>One figure of a <see cref="StatSpec"/>.</summary>
public sealed record StatItem
{
    public string Label { get; init; } = "";

    public double Value { get; init; }

    public string? Unit { get; init; }

    /// <summary>A .NET format for the value ("N0", "P1"); without it large values are written compactly (1.2M).</summary>
    public string? Format { get; init; }

    /// <summary>The change as a fraction (0.042 is +4.2%).</summary>
    public double? Delta { get; init; }

    /// <summary>What the change is against ("vs last month").</summary>
    public string? DeltaLabel { get; init; }

    /// <summary>Good, bad or neutral; defaults from the sign of <see cref="Delta"/>.</summary>
    public ViewTone? Tone { get; init; }
}

/// <summary>
/// Up to four figures in a row (2 by 2 on a phone). JSON:
/// <c>{"title":"This month","stats":[{"label":"Revenue","value":182400,"unit":"€","delta":0.042,"deltaLabel":"vs November"}]}</c>.
/// </summary>
public sealed record StatSpec
{
    public string? Title { get; init; }

    public IReadOnlyList<StatItem> Stats { get; init; } = Array.Empty<StatItem>();
}

/// <summary>One dated item of a <see cref="TimelineSpec"/>.</summary>
public sealed record TimelineItem
{
    /// <summary>ISO 8601: "2026-03-01" or "2026-03-01T14:30:00Z".</summary>
    public string Date { get; init; } = "";

    public string Title { get; init; } = "";

    public string? Detail { get; init; }

    public ViewTone? Tone { get; init; }
}

/// <summary>
/// Dated items, drawn vertically in date order. JSON:
/// <c>{"title":"Incidents","items":[{"date":"2026-11-03","title":"Checkout outage","detail":"42 minutes","tone":"negative"}]}</c>.
/// </summary>
public sealed record TimelineSpec
{
    public string? Title { get; init; }

    public IReadOnlyList<TimelineItem> Items { get; init; } = Array.Empty<TimelineItem>();
}

/// <summary>A view that could not be shown, drawn as a compact error card that names the reasons.</summary>
public sealed record ViewErrorSpec(string ViewKind, string? Title, IReadOnlyList<string> Problems);
