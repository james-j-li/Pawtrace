using Pawtrace.Data;
using Pawtrace.Views;

namespace Pawtrace.Tests;

public class ViewSpecTests
{
    private static InMemoryChatDataSource Source() => new InMemoryChatDataSource().Add(DataTests.Orders());

    [Fact]
    public void A_chart_spec_round_trips_through_json()
    {
        var spec = new ChartSpec { Title = "Revenue", Dataset = "orders", X = "day", Y = ["revenue"], Kind = ChartKind.Area, Unit = "€", Stacked = true };
        var json = ViewSpecJson.Write(spec);
        Assert.Equal("""{"title":"Revenue","dataset":"orders","x":"day","y":["revenue"],"kind":"area","unit":"€","stacked":true}""", json.Replace("\\u20AC", "€"));
        var back = ViewSpecJson.ReadChart(json);
        Assert.Equal(spec.Title, back.Title);
        Assert.Equal(spec.Y, back.Y);
        Assert.Equal(ChartKind.Area, back.Kind);
        Assert.True(back.Stacked);
    }

    [Fact]
    public void Table_stats_and_timeline_specs_round_trip()
    {
        var table = new TableSpec
        {
            Dataset = "orders",
            Columns = ["region", "revenue"],
            Sort = new TableSort { Column = "revenue", Descending = true },
            Filter = [new TableFilter { Column = "revenue", Op = TableFilterOp.GreaterOrEqual, Value = "100" }],
            PageSize = 25,
        };
        var t = ViewSpecJson.ReadTable(ViewSpecJson.Write(table));
        Assert.Contains("\"op\":\"greaterOrEqual\"", ViewSpecJson.Write(table));
        Assert.Equal(table.Sort, t.Sort);
        Assert.Equal(table.Filter[0], t.Filter![0]);
        Assert.Equal(25, t.PageSize);

        var stats = new StatSpec { Stats = [new StatItem { Label = "Revenue", Value = 182400, Unit = "€", Delta = 0.042, Tone = ViewTone.Positive }] };
        var s = ViewSpecJson.ReadStats(ViewSpecJson.Write(stats));
        Assert.Equal(stats.Stats[0], s.Stats[0]);

        var timeline = new TimelineSpec { Items = [new TimelineItem { Date = "2026-11-03", Title = "Outage", Tone = ViewTone.Negative }] };
        Assert.Equal(timeline.Items[0], ViewSpecJson.ReadTimeline(ViewSpecJson.Write(timeline)).Items[0]);
    }

    [Fact]
    public void Inline_data_reads_typed_columns()
    {
        var spec = ViewSpecJson.ReadChart("""
            {"x":"region","y":"revenue","kind":"BAR",
             "data":{"columns":[{"name":"region","type":"text","values":["N","S"]},{"name":"revenue","type":"number","unit":"€","values":[1,"2.5"]}]}}
            """);
        Assert.Equal(["revenue"], spec.Y);
        Assert.Equal(ChartKind.Bar, spec.Kind);
        Assert.Equal(ChatDataset.InlineId, spec.Data!.Id);
        Assert.Equal(2.5, spec.Data.Column("revenue")!.NumberAt(1));
        Assert.Contains("\"data\":{\"rowCount\":2", ViewSpecJson.Write(spec));
    }

    [Fact]
    public void Models_shapes_are_accepted()
    {
        var t = ViewSpecJson.ReadTable("""{"dataset":"orders","filter":[{"column":"revenue","op":"greater_or_equal","value":100}],"pageSize":"20",}""");
        Assert.Equal("100", t.Filter![0].Value);
        Assert.Equal(TableFilterOp.GreaterOrEqual, t.Filter[0].Op);
        Assert.Equal(20, t.PageSize);
    }

    [Fact]
    public void Bad_json_names_the_field_and_the_choices()
    {
        var ex = Assert.Throws<FormatException>(() => ViewSpecJson.ReadChart("""{"x":"a","y":["b"],"kind":"pie"}"""));
        Assert.Equal("The arguments are not valid: kind: \"pie\" is not one of line, area, bar, scatter.", ex.Message);
        Assert.Throws<FormatException>(() => ViewSpecJson.ReadChart("not json"));
        Assert.Throws<FormatException>(() => ViewSpecJson.ReadChart(""));
        Assert.Contains("unknown", Assert.Throws<FormatException>(() => ViewSpecJson.ReadChart("""{"data":{"columns":[{"name":"a","type":"unknown","values":[]}]}}""")).Message);
    }

    [Fact]
    public async Task A_valid_chart_passes_with_its_data()
    {
        var check = await ViewSpecValidator.CheckAsync(new ChartSpec { Dataset = "orders", X = "day", Y = ["revenue"] }, Source());
        Assert.True(check.Ok, string.Join(" ", check.Problems));
        Assert.Equal("orders", check.Data!.Id);
        Assert.Equal("", check.Message());
    }

    [Fact]
    public async Task Unknown_datasets_and_columns_and_wrong_types_are_named()
    {
        var unknown = await ViewSpecValidator.CheckAsync(new ChartSpec { Dataset = "sales", X = "day", Y = ["revenue"] }, Source());
        Assert.Equal(["Unknown dataset \"sales\". Known datasets: orders."], unknown.Problems);

        var columns = await ViewSpecValidator.CheckAsync(new ChartSpec { Dataset = "orders", X = "day", Y = ["revenu", "region"] }, Source());
        Assert.Equal(
        [
            "Unknown column \"revenu\" in dataset \"orders\". Its columns: region (text), revenue (number), day (date), repeat (boolean).",
            "Column \"region\" is text; a chart's y needs number columns.",
        ], columns.Problems);
        Assert.StartsWith("The chart was not shown. Unknown column \"revenu\"", columns.Message());
        Assert.EndsWith("Fix the arguments and call the tool again.", columns.Message());

        var scatter = ViewSpecValidator.Validate(new ChartSpec { X = "region", Y = ["revenue"], Kind = ChartKind.Scatter }, DataTests.Orders());
        Assert.Equal(["Column \"region\" is text; a scatter chart's x needs a number or date column."], scatter);
    }

    [Fact]
    public void Structure_is_checked_without_data()
    {
        Assert.Equal(
        [
            "\"x\" is missing: name the column along the horizontal axis.",
            "\"y\" is missing: name one or more number columns to draw.",
            "\"stacked\" works with area and bar charts, not line charts.",
        ], ViewSpecValidator.Validate(new ChartSpec { Stacked = true }, null));
        Assert.Equal(["A chart draws at most 5 series; got 6."], ViewSpecValidator.Validate(new ChartSpec { X = "x", Y = ["a", "b", "c", "d", "e", "f"] }, null));
    }

    [Fact]
    public async Task Too_many_inline_rows_are_refused()
    {
        var big = new ChatDataset(ChatDataset.InlineId, [ChatColumn.Number("x", new double[501]), ChatColumn.Number("y", new double[501])]);
        var check = await ViewSpecValidator.CheckAsync(new ChartSpec { Data = big, X = "x", Y = ["y"] }, null);
        Assert.Equal(["Inline data has 501 rows; the limit is 500. Store the rows as a dataset and give its id instead."], check.Problems);
        var both = await ViewSpecValidator.CheckAsync(new ChartSpec { Data = big, Dataset = "orders", X = "x", Y = ["y"] }, Source());
        Assert.Contains("not both", both.Problems[0]);
    }

    [Fact]
    public void A_text_x_with_too_many_categories_is_refused()
    {
        var many = new ChatDataset("many", [ChatColumn.Text("name", Enumerable.Range(0, 300).Select(i => "n" + i).ToArray()), ChatColumn.Number("v", new double[300])]);
        var problems = ViewSpecValidator.Validate(new ChartSpec { X = "name", Y = ["v"], Kind = ChartKind.Bar }, many);
        Assert.Single(problems);
        Assert.Contains("at most 200 categories", problems[0]);
    }

    [Fact]
    public void Too_many_stats_and_bad_figures_are_named()
    {
        var five = new StatSpec { Stats = Enumerable.Range(1, 5).Select(i => new StatItem { Label = "F" + i, Value = i }).ToArray() };
        Assert.Equal(["A stats view shows at most 4 figures; got 5. Pick the most important, or use a table."], ViewSpecValidator.Validate(five));
        Assert.Equal(["\"stats\" is empty: give one to four figures."], ViewSpecValidator.Validate(new StatSpec()));
        Assert.Equal(["Figure 1 has no \"label\"."], ViewSpecValidator.Validate(new StatSpec { Stats = [new StatItem { Value = 1 }] }));
    }

    [Fact]
    public void Table_filters_are_checked_against_column_types()
    {
        var problems = ViewSpecValidator.Validate(new TableSpec
        {
            Columns = ["region", "nope"],
            Sort = new TableSort { Column = "revenue" },
            Filter =
            [
                new TableFilter { Column = "region", Op = TableFilterOp.Greater, Value = "a" },
                new TableFilter { Column = "revenue", Op = TableFilterOp.Contains, Value = "1" },
                new TableFilter { Column = "revenue", Op = TableFilterOp.Less, Value = "lots" },
                new TableFilter { Column = "day", Op = TableFilterOp.GreaterOrEqual, Value = "2026-01-01" },
            ],
            PageSize = 1000,
        }, DataTests.Orders());
        Assert.Equal(
        [
            "\"pageSize\" must be from 1 to 500; got 1000.",
            "Unknown column \"nope\" in dataset \"orders\". Its columns: region (text), revenue (number), day (date), repeat (boolean).",
            "Filter \"greater\" needs a number or date column; \"region\" is text.",
            "Filter \"contains\" needs a text column; \"revenue\" is number.",
            "Filter on \"revenue\" needs a number value; got \"lots\".",
        ], problems);
    }

    [Fact]
    public void Timeline_dates_must_be_iso()
    {
        Assert.Equal(
            ["Item 1 has date \"3 March\"; use ISO 8601 (2026-03-01 or 2026-03-01T14:30:00Z).", "Item 2 has no \"title\"."],
            ViewSpecValidator.Validate(new TimelineSpec { Items = [new TimelineItem { Date = "3 March", Title = "x" }, new TimelineItem { Date = "2026-03-01" }] }));
    }
}
