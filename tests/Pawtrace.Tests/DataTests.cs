using Pawtrace.Data;

namespace Pawtrace.Tests;

public class DataTests
{
    internal static ChatDataset Orders() => new("orders",
    [
        ChatColumn.Text("region", ["North", "South, East", "West \"Coast\""], "Region"),
        ChatColumn.Number("revenue", [1200.5, 980, double.NaN], "Revenue", "€", "N0"),
        ChatColumn.Date("day", [Ms(2026, 1, 1), Ms(2026, 1, 2, 8, 30), double.NaN], "Day"),
        ChatColumn.Boolean("repeat", [true, false, null], "Repeat"),
    ], "Orders");

    internal static double Ms(int y, int m, int d, int h = 0, int min = 0) =>
        new DateTimeOffset(y, m, d, h, min, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();

    [Fact]
    public void A_dataset_keeps_typed_columns_and_finds_them_by_name()
    {
        var ds = Orders();
        Assert.Equal(3, ds.RowCount);
        Assert.Equal(ChatColumnType.Number, ds.Column("revenue")!.Type);
        Assert.Null(ds.Column("Revenue"));
        Assert.Equal("Revenue", ds.Column("revenue")!.Label);
        Assert.Equal("€", ds.Column("revenue")!.Unit);
        Assert.Equal("1,200", ds.Column("revenue")!.Display(0)[..5]);
        Assert.Equal("2026-01-02 08:30", ds.Column("day")!.Display(1));
        Assert.True(ds.Column("revenue")!.IsMissing(2));
        Assert.Equal("region (text), revenue (number), day (date), repeat (boolean)", ds.Describe());
    }

    [Fact]
    public void Columns_of_different_lengths_or_twice_the_same_name_are_refused()
    {
        Assert.Throws<ArgumentException>(() => new ChatDataset("x", [ChatColumn.Number("a", [1, 2]), ChatColumn.Number("b", [1])]));
        Assert.Throws<ArgumentException>(() => new ChatDataset("x", [ChatColumn.Number("a", [1]), ChatColumn.Text("a", ["x"])]));
    }

    [Fact]
    public void A_million_numeric_rows_are_one_array_per_column()
    {
        var x = new double[1_000_000];
        var y = new double[1_000_000];
        for (var i = 0; i < x.Length; i++)
        {
            x[i] = i;
            y[i] = Math.Sin(i / 1000.0);
        }

        var ds = new ChatDataset("big", [ChatColumn.Date("t", x), ChatColumn.Number("v", y)]);
        Assert.Equal(1_000_000, ds.RowCount);
        Assert.Same(y, ds.Column("v")!.NumberArray);
    }

    [Fact]
    public async Task The_in_memory_source_resolves_ids_and_runs_a_factory_once()
    {
        var runs = 0;
        var source = new InMemoryChatDataSource()
            .Add(Orders())
            .Add("lazy", async _ =>
            {
                Interlocked.Increment(ref runs);
                await Task.Delay(10);
                return new ChatDataset("lazy", [ChatColumn.Number("v", [1, 2, 3])]);
            });

        Assert.Equal(["orders", "lazy"], source.Ids);
        Assert.Equal(0, runs);
        Assert.Same(await source.GetAsync("orders", default), await source.GetAsync("orders", default));
        var both = await Task.WhenAll(source.GetAsync("lazy", default), source.GetAsync("lazy", default));
        Assert.Same(both[0], both[1]);
        Assert.Equal(1, runs);
    }

    [Fact]
    public async Task A_missing_id_names_the_known_datasets()
    {
        var source = new InMemoryChatDataSource().Add(Orders());
        var ex = await Assert.ThrowsAsync<ChatDatasetNotFoundException>(() => source.GetAsync("sales", default));
        Assert.Equal("Unknown dataset \"sales\". Known datasets: orders.", ex.Message);

        var data = await Assert.ThrowsAsync<ChatDataException>(() => ChatData.ResolveAsync("sales", null, source));
        Assert.Equal("Unknown dataset \"sales\". Known datasets: orders.", data.Message);
        await Assert.ThrowsAsync<ChatDataException>(() => ChatData.ResolveAsync(null, null, source));
        await Assert.ThrowsAsync<ChatDataException>(() => ChatData.ResolveAsync("orders", null, null));
    }

    [Fact]
    public async Task Inline_data_is_capped_at_500_rows()
    {
        var ok = new ChatDataset(ChatDataset.InlineId, [ChatColumn.Number("v", new double[500])]);
        Assert.Same(ok, await ChatData.ResolveAsync(null, ok, null));

        var big = new ChatDataset(ChatDataset.InlineId, [ChatColumn.Number("v", new double[812])]);
        var ex = await Assert.ThrowsAsync<ChatDataException>(() => ChatData.ResolveAsync(null, big, null));
        Assert.Equal("Inline data has 812 rows; the limit is 500. Store the rows as a dataset and give its id instead.", ex.Message);
        await Assert.ThrowsAsync<ChatDataException>(() => ChatData.ResolveAsync("orders", ok, null));
    }

    [Fact]
    public void Csv_follows_rfc_4180_in_the_invariant_culture()
    {
        var previous = Thread.CurrentThread.CurrentCulture;
        Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
        try
        {
            var csv = Orders().ToCsv();
            Assert.Equal(
                "Region,Revenue (€),Day,Repeat\r\n" +
                "North,1200.5,2026-01-01,true\r\n" +
                "\"South, East\",980,2026-01-02T08:30:00Z,false\r\n" +
                "\"West \"\"Coast\"\"\",,,\r\n",
                csv.Text);
            Assert.False(csv.Truncated);
            Assert.Null(csv.Note);
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Csv_picks_columns_and_rows_and_caps_huge_sets_with_a_note()
    {
        var ds = new ChatDataset("n", [ChatColumn.Number("v", Enumerable.Range(0, 250_000).Select(i => (double)i).ToArray())]);
        var csv = ds.ToCsv(maxRows: 10_000);
        Assert.True(csv.Truncated);
        Assert.Equal(10_000, csv.Rows);
        Assert.Equal("The first 10,000 of 250,000 rows.", csv.Note);
        Assert.Equal(10_001, csv.Text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length);

        var picked = ChatCsv.Write(Orders(), ["revenue", "nope", "region"], [1, 0]);
        Assert.Equal("Revenue (€),Region\r\n980,\"South, East\"\r\n1200.5,North\r\n", picked.Text);
        Assert.Equal("a,\"b\nc\"\r\n1,\r\n", ChatCsv.Write(["a", "b\nc"], [new[] { "1", null }]));
    }

    [Fact]
    public void Typed_column_json_round_trips()
    {
        var json = ChatDatasetJson.Write(Orders());
        Assert.Contains("\"type\":\"date\"", json);
        Assert.Contains("\"2026-01-02T08:30:00Z\"", json);
        var back = ChatDatasetJson.Read(json);
        Assert.Equal("orders", back.Id);
        Assert.Equal("Orders", back.Title);
        Assert.Equal(Orders().ToCsv().Text, back.ToCsv().Text);
        Assert.Equal("N0", back.Column("revenue")!.Format);
    }

    [Fact]
    public void Bad_json_says_what_is_wrong()
    {
        Assert.Equal("Column \"t\" has type \"money\"; use number, date, text or boolean.",
            Assert.Throws<FormatException>(() => ChatDatasetJson.Read("""{"columns":[{"name":"t","type":"money","values":[]}]}""")).Message);
        Assert.Contains("expected a number",
            Assert.Throws<FormatException>(() => ChatDatasetJson.Read("""{"columns":[{"name":"v","type":"number","values":[1,"x"]}]}""")).Message);
        Assert.Contains("one value per row",
            Assert.Throws<FormatException>(() => ChatDatasetJson.Read("""{"columns":[{"name":"a","type":"number","values":[1]},{"name":"b","type":"number","values":[]}]}""")).Message);
        Assert.Equal(ChatDataset.InlineId, ChatDatasetJson.Read("""{"columns":[{"name":"d","type":"date","values":[1767225600000,"2026-01-01"]}]}""").Id);
    }
}
