// The views as tools a model can call: show_chart, show_table, show_stats and show_timeline, each with a
// name, a description and a JSON Schema of its spec (hand-written: no reflection), and the step that
// turns a call's JSON arguments into a checked spec and a ChatUpdate.View, or into the error card and
// the text that tells the model what to fix. The same code runs in the browser (Pawtrace.AgUi, the demo)
// and on a server (an AIFunction that wraps it).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BlaizioNw.Ui;
using Pawtrace.Data;

namespace Pawtrace.Views;

/// <summary>One view as a tool: its name, the view kind it shows, a description and the JSON Schema of its arguments.</summary>
public sealed class ViewToolDefinition
{
    /// <param name="name">The tool's name ("show_chart").</param>
    /// <param name="viewKind">The view kind registered on <c>ChatViews</c> ("chart").</param>
    /// <param name="description">What the model reads about the tool.</param>
    /// <param name="parametersSchema">The JSON Schema of the arguments (an object schema), as JSON text.</param>
    /// <param name="parse">Reads the arguments' JSON into the spec; throws <see cref="FormatException"/> with the reason.</param>
    /// <param name="check">Checks the spec against its data; null uses <see cref="ViewSpecValidator.CheckAsync"/>.</param>
    public ViewToolDefinition(string name, string viewKind, string description, string parametersSchema, Func<string, object> parse,
        Func<object, IChatDataSource?, CancellationToken, Task<ViewCheck>>? check = null)
    {
        Name = string.IsNullOrWhiteSpace(name) ? throw new ArgumentException("A tool needs a name.", nameof(name)) : name;
        ViewKind = string.IsNullOrWhiteSpace(viewKind) ? throw new ArgumentException("A tool needs a view kind.", nameof(viewKind)) : viewKind;
        Description = description ?? "";
        ParametersSchema = parametersSchema ?? "{\"type\":\"object\"}";
        Parse = parse ?? throw new ArgumentNullException(nameof(parse));
        Check = check ?? ((spec, source, ct) => ViewSpecValidator.CheckAsync(spec, source, ct));
    }

    public string Name { get; }

    public string ViewKind { get; }

    public string Description { get; }

    /// <summary>The JSON Schema of the arguments, as JSON text.</summary>
    public string ParametersSchema { get; }

    public Func<string, object> Parse { get; }

    public Func<object, IChatDataSource?, CancellationToken, Task<ViewCheck>> Check { get; }

    /// <summary>The tool as the agent blueprint shows it (the flow view draws it as one of the agent's tools).</summary>
    public AgentTool ToAgentTool() => new(Name, Description) { ParametersJson = ParametersSchema };
}

/// <summary>What a view tool call came to: the view to show (or the error card), and the text to return to the model.</summary>
public sealed record ViewToolResult(string ToolName, string ViewKind, object? Spec, ChatDataset? Data, IReadOnlyList<string> Problems, string Result, string? Title)
{
    /// <summary>The spec passed its checks: <see cref="View"/> shows it.</summary>
    public bool Ok => Problems.Count == 0 && Spec is not null;

    /// <summary>The update that shows the view, or the error card (<see cref="ViewKinds.Error"/>) naming the problems.</summary>
    public ChatUpdate View => Ok
        ? ChatUpdate.View(ViewKind, Spec!, Title)
        : ChatUpdate.View(ViewKinds.Error, new ViewErrorSpec(ViewKind, Title, Problems), Title);
}

/// <summary>
/// The view tools an agent may call (<see cref="Default"/>: show_chart, show_table, show_stats,
/// show_timeline), their descriptions and schemas for the model, and <see cref="RunAsync"/>, which turns
/// a call into a view.
/// </summary>
public sealed class PawtraceViewTools
{
    public const string ShowChart = "show_chart";
    public const string ShowTable = "show_table";
    public const string ShowStats = "show_stats";
    public const string ShowTimeline = "show_timeline";

    private readonly List<ViewToolDefinition> _tools = new();

    /// <summary>A new set with Pawtrace's four view tools.</summary>
    public static PawtraceViewTools Default => new PawtraceViewTools()
        .Add(new ViewToolDefinition(ShowChart, ViewKinds.Chart, ViewToolSchemas.ChartDescription, ViewToolSchemas.Chart, ViewSpecJson.ReadChart))
        .Add(new ViewToolDefinition(ShowTable, ViewKinds.Table, ViewToolSchemas.TableDescription, ViewToolSchemas.Table, ViewSpecJson.ReadTable))
        .Add(new ViewToolDefinition(ShowStats, ViewKinds.Stats, ViewToolSchemas.StatsDescription, ViewToolSchemas.Stats, ViewSpecJson.ReadStats))
        .Add(new ViewToolDefinition(ShowTimeline, ViewKinds.Timeline, ViewToolSchemas.TimelineDescription, ViewToolSchemas.Timeline, ViewSpecJson.ReadTimeline));

    public IReadOnlyList<ViewToolDefinition> Tools => _tools;

    /// <summary>Adds a tool (a custom view kind); one with the same name is replaced.</summary>
    public PawtraceViewTools Add(ViewToolDefinition tool)
    {
        if (tool is null)
        {
            throw new ArgumentNullException(nameof(tool));
        }

        _tools.RemoveAll(t => t.Name == tool.Name);
        _tools.Add(tool);
        return this;
    }

    /// <summary>The tool named <paramref name="name"/>, or null.</summary>
    public ViewToolDefinition? Find(string? name) => name is null ? null : _tools.FirstOrDefault(t => t.Name == name);

    /// <summary>Whether a tool call of this name is a view.</summary>
    public bool IsViewTool(string? name) => Find(name) is not null;

    /// <summary>The tools as the agent blueprint shows them.</summary>
    public IReadOnlyList<AgentTool> ToAgentTools() => _tools.Select(t => t.ToAgentTool()).ToArray();

    /// <summary>
    /// Runs a view tool call: reads <paramref name="argumentsJson"/>, resolves the data from
    /// <paramref name="source"/> and checks the spec. Never throws for a bad call: the result carries the
    /// problems, the error card and the text for the model.
    /// </summary>
    public async Task<ViewToolResult> RunAsync(string toolName, string argumentsJson, IChatDataSource? source, CancellationToken ct = default)
    {
        var tool = Find(toolName) ?? throw new ArgumentException($"\"{toolName}\" is not a view tool.", nameof(toolName));
        object spec;
        try
        {
            spec = tool.Parse(argumentsJson);
        }
        catch (FormatException ex)
        {
            var problems = new[] { ex.Message };
            return new ViewToolResult(tool.Name, tool.ViewKind, null, null, problems, NotShown(tool.ViewKind, problems), TitleIn(argumentsJson));
        }

        var check = await tool.Check(spec, source, ct).ConfigureAwait(false);
        var title = ViewSummary.TitleOf(spec);
        return check.Ok
            ? new ViewToolResult(tool.Name, tool.ViewKind, spec, check.Data, check.Problems, "Shown to the person: " + ViewSummary.Describe(spec, check.Data) + ".", title)
            : new ViewToolResult(tool.Name, tool.ViewKind, spec, check.Data, check.Problems, check.Message(Noun(tool.ViewKind)), title);
    }

    private static string NotShown(string kind, IReadOnlyList<string> problems) =>
        $"The {Noun(kind)} was not shown. " + string.Join(" ", problems.Select(p => p.TrimEnd('.') + ".")) + " Fix the arguments and call the tool again.";

    private static string Noun(string kind) => kind == ViewKinds.Stats ? "stats view" : kind;

    // The title of arguments that did not parse, if it can be read, for the error card.
    private static string? TitleIn(string json)
    {
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(json);
            return document.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object
                && document.RootElement.TryGetProperty("title", out var t) && t.ValueKind == System.Text.Json.JsonValueKind.String ? t.GetString() : null;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }
}

/// <summary>A view in a few words: for a tool result, the flow's step details and screen readers.</summary>
public static class ViewSummary
{
    /// <summary>The spec's title, or null.</summary>
    public static string? TitleOf(object? spec) => spec switch
    {
        ChartSpec c => c.Title,
        TableSpec t => t.Title,
        StatSpec s => s.Title,
        TimelineSpec l => l.Title,
        ViewErrorSpec e => e.Title,
        _ => null,
    };

    /// <summary>"a line chart of Temperature over Time (dataset sensor, 1,000,000 rows)", "a table of 5 columns ...".</summary>
    public static string Describe(object spec, ChatDataset? data)
    {
        string Label(string name) => data?.Column(name)?.Label ?? name;
        string Rows() => data is null ? "" : data.IsInline
            ? string.Format(CultureInfo.InvariantCulture, " (inline data, {0:N0} rows)", data.RowCount)
            : string.Format(CultureInfo.InvariantCulture, " (dataset {0}, {1:N0} rows)", data.Id, data.RowCount);
        var titled = TitleOf(spec) is { Length: > 0 } title ? " titled \"" + title + "\"" : "";

        switch (spec)
        {
            case ChartSpec c:
            {
                var kind = ViewEnumConverter<ChartKind>.Name(c.Kind);
                var stacked = c.Stacked ? "stacked " : "";
                return $"a {stacked}{kind} chart{titled} of {string.Join(", ", c.Y.Select(Label))} over {Label(c.X)}{Rows()}";
            }

            case TableSpec t:
            {
                var columns = t.Columns ?? data?.Columns.Select(c => c.Name).ToArray() ?? Array.Empty<string>();
                var sort = t.Sort is { } s ? $", sorted by {Label(s.Column)}{(s.Descending ? " descending" : "")}" : "";
                var filters = t.Filter is { Count: > 0 } f ? $", {f.Count} filter{(f.Count == 1 ? "" : "s")}" : "";
                return $"a table{titled} of {string.Join(", ", columns.Select(Label))}{sort}{filters}{Rows()}";
            }

            case StatSpec s:
                return $"{s.Stats.Count} figure{(s.Stats.Count == 1 ? "" : "s")}{titled}: " +
                    string.Join(", ", s.Stats.Select(i => i.Label + " " + ChatValues.Number(i.Value) + (i.Unit is null ? "" : " " + i.Unit)));

            case TimelineSpec l:
                return $"a timeline{titled} of {l.Items.Count} item{(l.Items.Count == 1 ? "" : "s")}";

            default:
                return "a view";
        }
    }
}
