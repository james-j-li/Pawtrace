// Checks a view spec before it is drawn: the structure (a chart needs y columns, stats at most four
// figures) and, with the data, that the columns exist and have the right types. Every problem is a
// sentence a person or a model can act on; the error card shows them and a tool call returns them to
// the model, so it can correct the spec.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Pawtrace.Data;

namespace Pawtrace.Views;

/// <summary>A spec checked against its data: the data when it was found, and what is wrong (empty when it can be drawn).</summary>
public sealed record ViewCheck(object Spec, ChatDataset? Data, IReadOnlyList<string> Problems)
{
    /// <summary>Nothing is wrong: the view can be drawn.</summary>
    public bool Ok => Problems.Count == 0;

    /// <summary>The problems as one paragraph, for a tool result: "The chart was not shown. Unknown column ... Fix the arguments and call the tool again."</summary>
    public string Message(string? noun = null) => Ok
        ? ""
        : $"The {noun ?? ViewKinds.Of(Spec) ?? "view"} was not shown. " + string.Join(" ", Problems.Select(p => p.TrimEnd('.') + ".")) +
          " Fix the arguments and call the tool again.";
}

/// <summary>Checks view specs (see <see cref="ViewCheck"/>).</summary>
public static class ViewSpecValidator
{
    /// <summary>The most figures a stats view shows.</summary>
    public const int MaxStats = 4;

    /// <summary>The most series a chart draws (the theme has five chart colours).</summary>
    public const int MaxSeries = 5;

    /// <summary>The most categories along a text x axis.</summary>
    public const int MaxCategories = 200;

    /// <summary>The most items a timeline shows.</summary>
    public const int MaxTimelineItems = 50;

    /// <summary>The largest page of a table.</summary>
    public const int MaxPageSize = 500;

    /// <summary>
    /// Resolves the spec's data from <paramref name="source"/> (or its inline data) and checks the spec
    /// against it. Never throws for a bad spec or missing data: those are problems in the result.
    /// </summary>
    public static async Task<ViewCheck> CheckAsync(object spec, IChatDataSource? source, CancellationToken ct = default)
    {
        if (spec is IDataViewSpec data)
        {
            var structural = Validate(spec, null);
            ChatDataset? dataset = null;
            try
            {
                dataset = await ChatData.ResolveAsync(data.Dataset, data.Data, source, ct).ConfigureAwait(false);
            }
            catch (ChatDataException ex)
            {
                return new ViewCheck(spec, null, structural.Prepend(ex.Message).ToArray());
            }

            return new ViewCheck(spec, dataset, Validate(spec, dataset));
        }

        return new ViewCheck(spec, null, Validate(spec, null));
    }

    /// <summary>
    /// What is wrong with the spec. With <paramref name="data"/> its columns are checked too; without it
    /// only the structure.
    /// </summary>
    public static IReadOnlyList<string> Validate(object spec, ChatDataset? data) => spec switch
    {
        ChartSpec c => Validate(c, data),
        TableSpec t => Validate(t, data),
        StatSpec s => Validate(s),
        TimelineSpec l => Validate(l),
        null => new[] { "There is no spec." },
        _ => new[] { "Pawtrace does not know views of type " + spec.GetType().Name + "." },
    };

    public static IReadOnlyList<string> Validate(ChartSpec spec, ChatDataset? data)
    {
        var problems = new List<string>();
        if (data is { IsInline: true } && ChatData.CheckInline(data) is { } inline)
        {
            problems.Add(inline);
        }

        if (string.IsNullOrWhiteSpace(spec.X))
        {
            problems.Add("\"x\" is missing: name the column along the horizontal axis.");
        }

        if (spec.Y is not { Count: > 0 })
        {
            problems.Add("\"y\" is missing: name one or more number columns to draw.");
        }
        else if (spec.Y.Count > MaxSeries)
        {
            problems.Add($"A chart draws at most {MaxSeries} series; got {spec.Y.Count}.");
        }
        else if (spec.Y.Distinct(StringComparer.Ordinal).Count() != spec.Y.Count)
        {
            problems.Add("\"y\" names a column twice.");
        }

        if (spec.Stacked && spec.Kind is not (ChartKind.Area or ChartKind.Bar))
        {
            problems.Add($"\"stacked\" works with area and bar charts, not {Name(spec.Kind)} charts.");
        }

        if (data is null)
        {
            return problems;
        }

        if (!string.IsNullOrWhiteSpace(spec.X))
        {
            if (Column(data, spec.X, problems) is { } x && !x.IsNumeric)
            {
                if (spec.Kind == ChartKind.Scatter)
                {
                    problems.Add($"Column \"{x.Name}\" is {ChatColumn.TypeName(x.Type)}; a scatter chart's x needs a number or date column.");
                }
                else if (data.RowCount > MaxCategories)
                {
                    problems.Add(string.Format(CultureInfo.InvariantCulture,
                        "Column \"{0}\" is {1}, so each of the {2:N0} rows would be a category; a chart shows at most {3} categories. Use a number or date column for x, or a smaller dataset.",
                        x.Name, ChatColumn.TypeName(x.Type), data.RowCount, MaxCategories));
                }
            }
        }

        foreach (var name in spec.Y ?? Array.Empty<string>())
        {
            if (Column(data, name, problems) is { } y && y.Type != ChatColumnType.Number)
            {
                problems.Add($"Column \"{y.Name}\" is {ChatColumn.TypeName(y.Type)}; a chart's y needs number columns.");
            }
        }

        return problems;
    }

    public static IReadOnlyList<string> Validate(TableSpec spec, ChatDataset? data)
    {
        var problems = new List<string>();
        if (data is { IsInline: true } && ChatData.CheckInline(data) is { } inline)
        {
            problems.Add(inline);
        }

        if (spec.PageSize is { } size && (size < 1 || size > MaxPageSize))
        {
            problems.Add($"\"pageSize\" must be from 1 to {MaxPageSize}; got {size}.");
        }

        if (spec.Columns is { Count: 0 })
        {
            problems.Add("\"columns\" is empty: leave it out to show every column, or name some.");
        }

        if (spec.Sort is { } sort && string.IsNullOrWhiteSpace(sort.Column))
        {
            problems.Add("\"sort\" needs a \"column\".");
        }

        foreach (var f in spec.Filter ?? Array.Empty<TableFilter>())
        {
            if (string.IsNullOrWhiteSpace(f.Column))
            {
                problems.Add("A filter needs a \"column\".");
            }
        }

        if (data is null)
        {
            return problems;
        }

        foreach (var name in spec.Columns ?? Array.Empty<string>())
        {
            Column(data, name, problems);
        }

        if (spec.Sort is { Column.Length: > 0 } s)
        {
            Column(data, s.Column, problems);
        }

        foreach (var f in spec.Filter ?? Array.Empty<TableFilter>())
        {
            if (string.IsNullOrWhiteSpace(f.Column) || Column(data, f.Column, problems) is not { } c)
            {
                continue;
            }

            var op = ViewEnumConverter<TableFilterOp>.Name(f.Op);
            var ordered = f.Op is TableFilterOp.Greater or TableFilterOp.GreaterOrEqual or TableFilterOp.Less or TableFilterOp.LessOrEqual;
            if (ordered && !c.IsNumeric)
            {
                problems.Add($"Filter \"{op}\" needs a number or date column; \"{c.Name}\" is {ChatColumn.TypeName(c.Type)}.");
            }
            else if (f.Op == TableFilterOp.Contains && c.Type != ChatColumnType.Text)
            {
                problems.Add($"Filter \"contains\" needs a text column; \"{c.Name}\" is {ChatColumn.TypeName(c.Type)}.");
            }
            else if (c.Type == ChatColumnType.Number && f.Op != TableFilterOp.Contains
                && !double.TryParse(f.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
            {
                problems.Add($"Filter on \"{c.Name}\" needs a number value; got \"{f.Value}\".");
            }
            else if (c.Type == ChatColumnType.Date && !ChatValues.TryParseDate(f.Value, out _))
            {
                problems.Add($"Filter on \"{c.Name}\" needs an ISO 8601 date value (2026-03-01); got \"{f.Value}\".");
            }
            else if (c.Type == ChatColumnType.Boolean && f.Value is not ("true" or "false"))
            {
                problems.Add($"Filter on \"{c.Name}\" needs true or false; got \"{f.Value}\".");
            }
        }

        return problems;
    }

    public static IReadOnlyList<string> Validate(StatSpec spec)
    {
        var problems = new List<string>();
        var count = spec.Stats?.Count ?? 0;
        if (count == 0)
        {
            problems.Add("\"stats\" is empty: give one to four figures.");
        }
        else if (count > MaxStats)
        {
            problems.Add($"A stats view shows at most {MaxStats} figures; got {count}. Pick the most important, or use a table.");
        }

        var n = 0;
        foreach (var s in spec.Stats ?? Array.Empty<StatItem>())
        {
            n++;
            if (string.IsNullOrWhiteSpace(s.Label))
            {
                problems.Add($"Figure {n} has no \"label\".");
            }

            if (double.IsNaN(s.Value) || double.IsInfinity(s.Value))
            {
                problems.Add($"Figure {n} has no finite \"value\".");
            }
        }

        return problems;
    }

    public static IReadOnlyList<string> Validate(TimelineSpec spec)
    {
        var problems = new List<string>();
        var count = spec.Items?.Count ?? 0;
        if (count == 0)
        {
            problems.Add("\"items\" is empty: give at least one dated item.");
        }
        else if (count > MaxTimelineItems)
        {
            problems.Add($"A timeline shows at most {MaxTimelineItems} items; got {count}.");
        }

        var n = 0;
        foreach (var item in spec.Items ?? Array.Empty<TimelineItem>())
        {
            n++;
            if (!ChatValues.TryParseDate(item.Date, out _))
            {
                problems.Add($"Item {n} has date \"{item.Date}\"; use ISO 8601 (2026-03-01 or 2026-03-01T14:30:00Z).");
            }

            if (string.IsNullOrWhiteSpace(item.Title))
            {
                problems.Add($"Item {n} has no \"title\".");
            }
        }

        return problems;
    }

    // The column, or null with a problem that names the dataset's columns.
    private static ChatColumn? Column(ChatDataset data, string name, List<string> problems)
    {
        if (data.Column(name) is { } column)
        {
            return column;
        }

        var where = data.IsInline ? "the inline data" : $"dataset \"{data.Id}\"";
        var problem = $"Unknown column \"{name}\" in {where}. Its columns: {data.Describe()}.";
        if (!problems.Contains(problem))
        {
            problems.Add(problem);
        }

        return null;
    }

    private static string Name(ChartKind kind) => ViewEnumConverter<ChartKind>.Name(kind);
}
