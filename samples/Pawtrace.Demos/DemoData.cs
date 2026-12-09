// The /data demo's datasets, made up and deterministic, built in the browser: a year of cold-room
// readings (1,000,000 rows, one every 30 seconds, generated in chunks the first time a view asks for
// them, with the time it took), the shop's regions and its orders.
using System.Diagnostics;
using System.Globalization;
using NetWasm.UI.Reactive;
using Pawtrace.Data;

namespace Pawtrace.Demos;

public static class DemoData
{
    public const string Sensor = "cold_room";
    public const string Regions = "regions";
    public const string Orders = "orders";

    public const int SensorRows = 1_000_000;
    private const int Chunk = 50_000;
    private const double StepMs = 30_000;

    public static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>How long the sensor rows took to make, in milliseconds; null until they are made (tracked).</summary>
    public static Signal<double?> SensorMilliseconds { get; } = new(null);

    /// <summary>The datasets, one source for the whole page (the sensor rows are made once).</summary>
    public static InMemoryChatDataSource Source { get; } = new InMemoryChatDataSource()
        .Add(Sensor, ct => SensorAsync(ct))
        .Add(RegionTotals())
        .Add(OrdersThisYear());

    /// <summary>What the analyst's instructions say about them.</summary>
    public static readonly (string Id, string Columns)[] Catalogue =
    [
        (Sensor, "time (date), temperature (number, °C)"),
        (Regions, "region (text), orders (number), revenue (number, €), margin (number, %)"),
        (Orders, "id, date, region, customer, items, total (€), status"),
    ];

    // The readings: a seasonal swing, a daily cycle, door openings and noise, and the incidents of the
    // timeline. Made in chunks with a pause between them, so the page keeps drawing while they are made.
    public static async Task<ChatDataset> SensorAsync(CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        var time = new double[SensorRows];
        var temperature = new double[SensorRows];
        var start = Start.ToUnixTimeMilliseconds();
        var defrost = new DateTimeOffset(2026, 7, 14, 9, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var door = new DateTimeOffset(2026, 10, 2, 18, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var seed = 20_260_101u;
        for (var from = 0; from < SensorRows; from += Chunk)
        {
            ct.ThrowIfCancellationRequested();
            var to = Math.Min(SensorRows, from + Chunk);
            for (var i = from; i < to; i++)
            {
                seed = seed * 1664525 + 1013904223;
                var t = start + i * StepMs;
                var day = (t - start) / 86_400_000.0;
                var noise = ((seed >> 8) / 16_777_216.0 - 0.5) * 0.3;
                var value = 3.6 + 0.7 * Math.Sin((day - 100) / 365.0 * 2 * Math.PI) + 0.35 * Math.Sin(day * 2 * Math.PI) + noise;
                if ((seed & 0x3FF) == 7)
                {
                    value += 1.2; // a door opened
                }

                value += Bump(t, defrost, 9 * 3_600_000.0, 5.2) + Bump(t, door, 3 * 3_600_000.0, 2.4);
                time[i] = t;
                temperature[i] = Math.Round(value, 2);
            }

            await Task.Delay(1, ct).ConfigureAwait(false);
        }

        watch.Stop();
        SensorMilliseconds.Value = watch.Elapsed.TotalMilliseconds;
        return new ChatDataset(Sensor,
        [
            ChatColumn.Date("time", time, "Time"),
            ChatColumn.Number("temperature", temperature, "Temperature", "°C", "N1"),
        ], "Cold room, 2026");
    }

    // A rise of height over width that eases in and out.
    private static double Bump(double t, double at, double width, double height) =>
        t < at || t > at + width ? 0 : height * Math.Sin((t - at) / width * Math.PI);

    public static ChatDataset RegionTotals() => new(Regions,
    [
        ChatColumn.Text("region", ["North", "South", "East", "West", "Central"], "Region"),
        ChatColumn.Number("orders", [1_284, 1_102, 846, 1_391, 655], "Orders", null, "N0"),
        ChatColumn.Number("revenue", [182_400, 151_900, 118_300, 204_700, 88_600], "Revenue", "€", "N0"),
        ChatColumn.Number("margin", [31.2, 28.4, 26.9, 34.1, 22.5], "Margin", "%", "N1"),
    ], "Regions, 2026");

    public static ChatDataset OrdersThisYear()
    {
        const int n = 320;
        string[] regions = ["North", "South", "East", "West", "Central"];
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
            id[i] = "#" + (2001 + i).ToString(CultureInfo.InvariantCulture);
            date[i] = start.AddDays(i * 335.0 / n).ToUnixTimeMilliseconds();
            region[i] = regions[(Next() >> 8) % 5];
            customer[i] = names[(Next() >> 8) % (uint)names.Length];
            items[i] = 1 + (Next() >> 8) % 6;
            total[i] = Math.Round(items[i] * (18 + (Next() >> 8) % 9000 / 100.0), 2);
            status[i] = statuses[(Next() >> 8) % (uint)statuses.Length];
        }

        return new ChatDataset(Orders,
        [
            ChatColumn.Text("id", id, "Order"),
            ChatColumn.Date("date", date, "Date", "d MMM yyyy"),
            ChatColumn.Text("region", region, "Region"),
            ChatColumn.Text("customer", customer, "Customer"),
            ChatColumn.Number("items", items, "Items", null, "N0"),
            ChatColumn.Number("total", total, "Total", "€", "N2"),
            ChatColumn.Text("status", status, "Status"),
        ], "Orders, 2026");
    }
}
