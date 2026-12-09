using System.Text.Json;
using BlaizioNw.Ui;
using Pawtrace.Data;
using Pawtrace.Views;

namespace Pawtrace.Tests;

public class ViewToolTests
{
    private static InMemoryChatDataSource Source() => new InMemoryChatDataSource().Add(DataTests.Orders());

    [Fact]
    public void The_default_set_has_four_tools_with_valid_schemas()
    {
        var tools = PawtraceViewTools.Default;
        Assert.Equal(["show_chart", "show_table", "show_stats", "show_timeline"], tools.Tools.Select(t => t.Name));
        Assert.Equal(["chart", "table", "stats", "timeline"], tools.Tools.Select(t => t.ViewKind));
        foreach (var tool in tools.Tools)
        {
            using var schema = JsonDocument.Parse(tool.ParametersSchema);
            Assert.Equal("object", schema.RootElement.GetProperty("type").GetString());
            Assert.NotEmpty(tool.Description);
        }

        Assert.True(tools.IsViewTool("show_chart"));
        Assert.False(tools.IsViewTool("lookup_customer"));
        Assert.Equal("show_table", tools.ToAgentTools()[1].Name);
        Assert.Contains("\"pageSize\"", tools.ToAgentTools()[1].ParametersJson);
    }

    // Every property a schema names reads into the spec: a value of the schema's type for each one parses.
    [Theory]
    [InlineData("show_chart", """{"title":"t","dataset":"orders","x":"day","y":["revenue"],"kind":"area","unit":"€","stacked":true,"data":null}""")]
    [InlineData("show_table", """{"title":"t","dataset":"orders","columns":["region"],"sort":{"column":"revenue","descending":true},"filter":[{"column":"region","op":"notEquals","value":"x"}],"pageSize":10}""")]
    [InlineData("show_stats", """{"title":"t","stats":[{"label":"a","value":1,"unit":"€","format":"N0","delta":0.1,"deltaLabel":"vs","tone":"warning"}]}""")]
    [InlineData("show_timeline", """{"title":"t","items":[{"date":"2026-01-01","title":"a","detail":"b","tone":"info"}]}""")]
    public async Task Arguments_in_the_schemas_shape_parse_and_pass(string tool, string json)
    {
        var tools = PawtraceViewTools.Default;
        var definition = tools.Find(tool)!;
        using var schema = JsonDocument.Parse(definition.ParametersSchema);
        using var args = JsonDocument.Parse(json);
        var properties = schema.RootElement.GetProperty("properties");
        foreach (var p in args.RootElement.EnumerateObject())
        {
            Assert.True(properties.TryGetProperty(p.Name, out _), $"{tool}: \"{p.Name}\" is not in the schema");
        }

        var result = await tools.RunAsync(tool, json, Source());
        Assert.True(result.Ok, string.Join(" ", result.Problems));
        Assert.StartsWith("Shown to the person: ", result.Result);
    }

    [Fact]
    public async Task A_valid_call_becomes_a_view_update_and_a_short_result()
    {
        var result = await PawtraceViewTools.Default.RunAsync("show_chart", """{"title":"Revenue","dataset":"orders","x":"day","y":"revenue","kind":"bar"}""", Source());
        Assert.True(result.Ok);
        Assert.Equal("Shown to the person: a bar chart titled \"Revenue\" of Revenue over Day (dataset orders, 3 rows).", result.Result);
        var view = Assert.IsType<ChatViewShown>(result.View.Event);
        Assert.Equal("chart", view.ViewKind);
        Assert.Equal("Revenue", view.Title);
        Assert.Equal(ChartKind.Bar, Assert.IsType<ChartSpec>(view.Spec).Kind);
    }

    [Fact]
    public async Task An_invalid_call_becomes_the_error_card_and_tells_the_model_what_to_fix()
    {
        var result = await PawtraceViewTools.Default.RunAsync("show_chart", """{"title":"Signups","dataset":"orders","x":"day","y":["signups"]}""", Source());
        Assert.False(result.Ok);
        Assert.Equal(
            "The chart was not shown. Unknown column \"signups\" in dataset \"orders\". Its columns: region (text), revenue (number), day (date), repeat (boolean). Fix the arguments and call the tool again.",
            result.Result);
        var view = Assert.IsType<ChatViewShown>(result.View.Event);
        Assert.Equal(ViewKinds.Error, view.ViewKind);
        var error = Assert.IsType<ViewErrorSpec>(view.Spec);
        Assert.Equal(("chart", "Signups"), (error.ViewKind, error.Title));
        Assert.Equal(result.Problems, error.Problems);
    }

    [Fact]
    public async Task Arguments_that_do_not_parse_are_reported_too()
    {
        var result = await PawtraceViewTools.Default.RunAsync("show_stats", """{"title":"KPIs","stats":"lots"}""", Source());
        Assert.False(result.Ok);
        Assert.Null(result.Spec);
        Assert.StartsWith("The stats view was not shown. The arguments are not valid: stats:", result.Result);
        Assert.Equal("KPIs", Assert.IsType<ViewErrorSpec>(Assert.IsType<ChatViewShown>(result.View.Event).Spec).Title);

        var five = await PawtraceViewTools.Default.RunAsync("show_stats", """{"stats":[{"label":"a","value":1},{"label":"b","value":1},{"label":"c","value":1},{"label":"d","value":1},{"label":"e","value":1}]}""", null);
        Assert.Contains("at most 4 figures; got 5", five.Result);
        await Assert.ThrowsAsync<ArgumentException>(() => PawtraceViewTools.Default.RunAsync("lookup_customer", "{}", null));
    }

    [Fact]
    public async Task A_custom_view_kind_can_be_added()
    {
        var tools = PawtraceViewTools.Default.Add(new ViewToolDefinition("show_map", "map", "Shows a map.", "{\"type\":\"object\"}", json => json,
            (spec, _, _) => Task.FromResult(new ViewCheck(spec, null, []))));
        var result = await tools.RunAsync("show_map", "{\"city\":\"Oslo\"}", null);
        Assert.True(result.Ok);
        Assert.Equal("map", Assert.IsType<ChatViewShown>(result.View.Event).ViewKind);
    }
}
