// The datasets the support agent can show as views (show_chart, show_table): the shop's revenue by region
// per month and its orders this year, made up and deterministic. They stay on the server: the model only
// names them, the browser loads them from GET /datasets/{id} (Pawtrace.AgUi's HttpChatDataSource).
using Pawtrace.Data;

namespace Pawtrace.Sample.Server;

public static class SampleData
{
    public const string Revenue = "revenue";
    public const string Orders = "orders";

    /// <summary>What the agent's instructions say about the datasets.</summary>
    public const string Instructions =
        "- To show numbers, call show_chart, show_table, show_stats or show_timeline. The datasets: " +
        "\"revenue\" (month: date; north, south, west: revenue in € per region) and " +
        "\"orders\" (id, date, region, customer, items, total in €, status). Name them by id; never copy their rows.";

    public static InMemoryChatDataSource Source() => new InMemoryChatDataSource().Add(RevenueByRegion()).Add(OrdersThisYear());

    public static ChatDataset RevenueByRegion()
    {
        var months = new double[12];
        var north = new double[12];
        var south = new double[12];
        var west = new double[12];
        for (var m = 0; m < 12; m++)
        {
            months[m] = new DateTimeOffset(2026, m + 1, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
            var season = Math.Sin((m - 2) / 12.0 * 2 * Math.PI);
            north[m] = Math.Round(41_000 + m * 900 + season * 4_000);
            south[m] = Math.Round(33_500 + m * 1_250 + season * 2_600);
            west[m] = Math.Round(21_000 + m * 1_700 - season * 1_800);
        }

        return new ChatDataset(Revenue,
        [
            ChatColumn.Date("month", months, "Month", "MMM yyyy"),
            ChatColumn.Number("north", north, "North", "€", "N0"),
            ChatColumn.Number("south", south, "South", "€", "N0"),
            ChatColumn.Number("west", west, "West", "€", "N0"),
        ], "Revenue by region, 2026");
    }

    public static ChatDataset OrdersThisYear()
    {
        const int n = 240;
        string[] regions = ["North", "South", "West"];
        string[] names = ["Avery Chen", "Noor Haddad", "Mateo Silva", "Ines Duarte", "Kai Novak", "Lena Fischer", "Omar Aziz", "Sofia Rossi", "Theo Martin", "Yara Costa"];
        string[] statuses = ["Delivered", "Delivered", "Delivered", "Shipped", "Processing", "Returned"];
        var id = new string?[n];
        var date = new double[n];
        var region = new string?[n];
        var customer = new string?[n];
        var items = new double[n];
        var total = new double[n];
        var status = new string?[n];
        var seed = 1042u;
        uint Next() => seed = seed * 1664525 + 1013904223;
        var start = new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero);
        for (var i = 0; i < n; i++)
        {
            id[i] = "#" + (1001 + i).ToString(System.Globalization.CultureInfo.InvariantCulture);
            date[i] = start.AddDays(i * 340.0 / n).ToUnixTimeMilliseconds();
            region[i] = regions[Next() % 3];
            customer[i] = names[Next() % (uint)names.Length];
            items[i] = 1 + Next() % 6;
            total[i] = Math.Round(items[i] * (18 + Next() % 9000 / 100.0), 2);
            status[i] = statuses[Next() % (uint)statuses.Length];
        }

        return new ChatDataset(Orders,
        [
            ChatColumn.Text("id", id, "Order"),
            ChatColumn.Date("date", date, "Date"),
            ChatColumn.Text("region", region, "Region"),
            ChatColumn.Text("customer", customer, "Customer"),
            ChatColumn.Number("items", items, "Items", null, "N0"),
            ChatColumn.Number("total", total, "Total", "€", "N2"),
            ChatColumn.Text("status", status, "Status"),
        ], "Orders, 2026");
    }
}
