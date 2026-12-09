// The /data demo's scripted analyst: no network, no model. It answers four questions with the view
// tools (show_chart, show_table, show_stats, show_timeline) the way a real agent would call them: the
// arguments are JSON, PawtraceViewTools checks them against the datasets, the view or the error card goes
// into the reply, and the text a model would get back is the step's output. One question has a bad
// first call (a column that does not exist): the error card shows, and the agent corrects itself.
using System.Globalization;
using System.Runtime.CompilerServices;
using BlaizioNw.Ui;
using Pawtrace;
using Pawtrace.Data;
using Pawtrace.Views;

namespace Pawtrace.Demos;

public static class DataAnalyst
{
    public const string Model = "demo-model-large";

    public const string SensorPrompt = "Plot the cold-room temperature for the whole year";
    public const string RegionsPrompt = "Compare revenue by region and list the largest orders";
    public const string TimelinePrompt = "What happened in the cold room this year?";
    public const string ProfitPrompt = "Chart profit by region";

    public static readonly string[] Suggestions = [SensorPrompt, RegionsPrompt, TimelinePrompt, ProfitPrompt];

    /// <summary>The scenarios, with the short label of the quick prompts above the prompt box.</summary>
    public static readonly (string Key, string Label, string Prompt)[] Scenarios =
    [
        ("sensor", "1M-row chart", SensorPrompt),
        ("regions", "Bar chart + table", RegionsPrompt),
        ("timeline", "Timeline", TimelinePrompt),
        ("profit", "Bad spec, fixed", ProfitPrompt),
    ];

    private static readonly PawtraceViewTools Views = PawtraceViewTools.Default;

    public static AgentBlueprint Blueprint { get; } = new("Data analyst")
    {
        Description = "Answers questions about the shop's numbers with charts, tables, figures and timelines.",
        Model = Model,
        Instructions =
            "You are the analyst of Larkspur Home, an online shop. Answer with a view when numbers help, " +
            "and keep the text short.\n\n" +
            "- Look a dataset up with describe_dataset before you name its columns.\n" +
            "- Show data with show_chart, show_table, show_stats or show_timeline. Name the dataset by id; " +
            "never copy its rows.\n" +
            "- If a view tool says the view was not shown, fix the arguments and call it again.\n\n" +
            "Datasets: " + string.Join("; ", DemoData.Catalogue.Select(d => d.Id + " (" + d.Columns + ")")) + ".",
        Tools =
        [
            new AgentTool("describe_dataset", "Lists a dataset's columns, their types and its row count.")
            {
                ParametersJson = "{\n  \"type\": \"object\",\n  \"properties\": {\n    \"dataset\": { \"type\": \"string\" }\n  },\n  \"required\": [\"dataset\"]\n}",
            },
            .. Views.ToAgentTools(),
        ],
    };

    /// <summary>The responder. <paramref name="fast"/> shortens every wait (the browser checks).</summary>
    public static ChatResponder Responder(bool fast) => (request, ct) => Respond(request, fast, ct);

    private static async IAsyncEnumerable<ChatUpdate> Respond(ChatRequest request, bool fast, [EnumeratorCancellation] CancellationToken ct)
    {
        var prompt = request.Prompt?.Content ?? "";
        var lower = prompt.ToLowerInvariant();
        Task Wait(int ms) => Task.Delay(fast ? Math.Max(1, ms / 12) : ms, ct);
        var run = new Run(Wait, ct);

        IAsyncEnumerable<ChatUpdate> script =
            lower.Contains("profit") || lower.Contains("margin") ? Profit(prompt, run)
            : lower.Contains("happened") || lower.Contains("timeline") || lower.Contains("incident") ? Timeline(prompt, run)
            : lower.Contains("region") || lower.Contains("order") || lower.Contains("revenue") ? Regions(prompt, run)
            : lower.Contains("temperature") || lower.Contains("sensor") || lower.Contains("cold") || lower.Contains("plot") ? Sensor(prompt, run)
            : General(prompt, run);

        await foreach (var update in script.WithCancellation(ct))
        {
            yield return update;
        }
    }

    // What one reply needs: the waits, the cancellation, and ids for its steps.
    private sealed class Run(Func<int, Task> wait, CancellationToken ct)
    {
        private int _next;

        public Func<int, Task> Wait { get; } = wait;

        public CancellationToken Token { get; } = ct;

        public string Id(string prefix) => prefix + (++_next).ToString(CultureInfo.InvariantCulture);
    }

    private static async IAsyncEnumerable<ChatUpdate> ModelCall(Run run, string input, string output, long inTokens, long outTokens, int ms)
    {
        var id = run.Id("m");
        yield return new ChatUpdate(Status: "Thinking");
        yield return ChatUpdate.StepStarted(id, ChatRunStepKind.Model, Model, input);
        await run.Wait(ms);
        yield return ChatUpdate.StepEnded(id, output, inputTokens: inTokens, outputTokens: outTokens);
        yield return ChatUpdate.Usage(Model, inTokens, outTokens);
    }

    private static async IAsyncEnumerable<ChatUpdate> Describe(Run run, string dataset)
    {
        var id = run.Id("c");
        yield return new ChatUpdate(Status: "Calling describe_dataset");
        yield return ChatUpdate.ToolStarted(id, "describe_dataset", "{\"dataset\": \"" + dataset + "\"}");
        var data = await DemoData.Source.GetAsync(dataset, run.Token);
        await run.Wait(260);
        yield return ChatUpdate.ToolEnded(id, "{\"rows\": " + data.RowCount.ToString(CultureInfo.InvariantCulture) + ", \"columns\": \"" + data.Describe() + "\"}");
    }

    // One view tool call: the step (a blueprint tool in the flow) with the arguments as its input, the
    // view or the error card, and what the model gets back as its output.
    private static async IAsyncEnumerable<ChatUpdate> Show(Run run, string tool, string arguments, int ms = 280)
    {
        var id = run.Id("v");
        yield return new ChatUpdate(Status: "Preparing the " + (tool == PawtraceViewTools.ShowStats ? "figures" : tool.Substring(5)));
        yield return ChatUpdate.StepStarted(id, ChatRunStepKind.Tool, tool, arguments);
        var result = await Views.RunAsync(tool, arguments, DemoData.Source, run.Token);
        await run.Wait(ms);
        yield return result.View;
        yield return ChatUpdate.StepEnded(id, result.Result, isError: !result.Ok);
    }

    private static async IAsyncEnumerable<ChatUpdate> Stream(string text, Func<int, Task> wait)
    {
        yield return new ChatUpdate(Status: "");
        foreach (var word in text.Split(' '))
        {
            await wait(24);
            yield return word + " ";
        }
    }

    private static async IAsyncEnumerable<ChatUpdate> Concat(params IAsyncEnumerable<ChatUpdate>[] parts)
    {
        foreach (var part in parts)
        {
            await foreach (var update in part)
            {
                yield return update;
            }
        }
    }

    private static string N(double value, string format = "N1") => value.ToString(format, CultureInfo.InvariantCulture);

    // (a) A line chart over the 1,000,000 readings, then four figures worked out from them.
    private static async IAsyncEnumerable<ChatUpdate> Sensor(string prompt, Run run)
    {
        await foreach (var u in Concat(
            ModelCall(run, prompt, "Check the cold-room dataset, chart it, then sum it up in figures.", 1180, 48, 420),
            Describe(run, DemoData.Sensor),
            Show(run, PawtraceViewTools.ShowChart,
                "{\"title\": \"Cold-room temperature, 2026\", \"dataset\": \"cold_room\", \"x\": \"time\", \"y\": \"temperature\", \"kind\": \"line\", \"unit\": \"°C\"}")))
        {
            yield return u;
        }

        var data = await DemoData.Source.GetAsync(DemoData.Sensor, run.Token);
        var values = data.Column("temperature")!.GetNumbers();
        double sum = 0, min = double.MaxValue, max = double.MinValue;
        var above = 0;
        foreach (var v in values)
        {
            sum += v;
            min = Math.Min(min, v);
            max = Math.Max(max, v);
            above += v > 8 ? 1 : 0;
        }

        var mean = sum / values.Length;
        var hoursAbove = above * 30 / 3600.0;
        var stats = "{\"title\": \"Cold room at a glance\", \"stats\": [" +
            "{\"label\": \"Average\", \"value\": " + N(mean, "F2") + ", \"unit\": \"°C\", \"format\": \"N1\"}, " +
            "{\"label\": \"Highest\", \"value\": " + N(max, "F2") + ", \"unit\": \"°C\", \"format\": \"N1\", \"tone\": \"negative\", \"deltaLabel\": \"14 Jul, defrost fault\"}, " +
            "{\"label\": \"Lowest\", \"value\": " + N(min, "F2") + ", \"unit\": \"°C\", \"format\": \"N1\"}, " +
            "{\"label\": \"Hours above 8 °C\", \"value\": " + N(hoursAbove, "F1") + ", \"format\": \"N1\", \"tone\": \"warning\", \"deltaLabel\": \"limit 12 h a year\"}]}";
        var generated = DemoData.SensorMilliseconds.Peek() is { } ms ? $", generated in your browser in {ms:N0} ms" : "";
        var reply = $"That's {DemoData.SensorRows:N0} readings, one every 30 seconds{generated}. The room held {N(mean)} °C on average, " +
            $"warmer in summer. It went above 8 °C for {N(hoursAbove)} hours in all, all of them on 14 July when the defrost cycle failed.";
        await foreach (var u in Concat(
            Show(run, PawtraceViewTools.ShowStats, stats, 220),
            ModelCall(run, "Chart and figures shown.", reply, 1620, 92, 360),
            Stream(reply, run.Wait)))
        {
            yield return u;
        }
    }

    // (b) A bar chart of the regions, and a table of the largest orders.
    private static async IAsyncEnumerable<ChatUpdate> Regions(string prompt, Run run)
    {
        const string reply = "The West leads with €204,700 and the best margin; Central trails at €88,600. " +
            "The table lists the largest orders: sort it by any column, or expand it to filter and see every row.";
        await foreach (var u in Concat(
            ModelCall(run, prompt, "Bar chart of revenue per region, then the largest orders as a table.", 1240, 64, 460),
            Show(run, PawtraceViewTools.ShowChart,
                "{\"title\": \"Revenue by region, 2026\", \"dataset\": \"regions\", \"x\": \"region\", \"y\": \"revenue\", \"kind\": \"bar\"}"),
            Show(run, PawtraceViewTools.ShowTable,
                "{\"title\": \"Largest orders\", \"dataset\": \"orders\", \"columns\": [\"id\", \"date\", \"region\", \"customer\", \"total\", \"status\"], \"sort\": {\"column\": \"total\", \"descending\": true}, \"pageSize\": 50}"),
            ModelCall(run, "Chart and table shown.", reply, 1580, 70, 380),
            Stream(reply, run.Wait)))
        {
            yield return u;
        }
    }

    // (c) A timeline of the year's incidents.
    private static async IAsyncEnumerable<ChatUpdate> Timeline(string prompt, Run run)
    {
        const string items = "[" +
            "{\"date\": \"2026-02-03\", \"title\": \"New compressor fitted\", \"detail\": \"Scheduled replacement; the room was held at 3 °C throughout.\", \"tone\": \"info\"}, " +
            "{\"date\": \"2026-04-21\", \"title\": \"Sensor recalibrated\", \"detail\": \"Readings were 0.2 °C high; corrected from this date.\"}, " +
            "{\"date\": \"2026-07-14\", \"title\": \"Defrost cycle failed\", \"detail\": \"Peaked at 9.5 °C, above 8 °C for four hours; stock checked and kept.\", \"tone\": \"negative\"}, " +
            "{\"date\": \"2026-07-16\", \"title\": \"Defrost timer replaced\", \"tone\": \"positive\"}, " +
            "{\"date\": \"2026-10-02\", \"title\": \"Door left ajar overnight\", \"detail\": \"Alarm raised after 40 minutes; 5.9 °C at the worst.\", \"tone\": \"warning\"}, " +
            "{\"date\": \"2026-11-30\", \"title\": \"Annual inspection passed\", \"tone\": \"positive\"}]";
        const string reply = "Six events this year. The one that mattered was the defrost failure on 14 July; the timer was replaced two days later, " +
            "and nothing since has gone above 6 °C.";
        await foreach (var u in Concat(
            ModelCall(run, prompt, "List the year's maintenance log as a timeline.", 1320, 58, 440),
            Show(run, PawtraceViewTools.ShowTimeline, "{\"title\": \"Cold room, 2026\", \"items\": " + items + "}"),
            ModelCall(run, "Timeline shown.", reply, 1510, 54, 340),
            Stream(reply, run.Wait)))
        {
            yield return u;
        }
    }

    // (d) The first call names a column the dataset does not have: the error card shows, the model reads
    // the problem, looks the dataset up and calls again with the right column.
    private static async IAsyncEnumerable<ChatUpdate> Profit(string prompt, Run run)
    {
        const string reply = "There's no profit column, so I charted the margin instead: the West keeps the most of each sale (34.1%), Central the least (22.5%).";
        await foreach (var u in Concat(
            ModelCall(run, prompt, "Bar chart of profit per region.", 1210, 44, 420),
            Show(run, PawtraceViewTools.ShowChart,
                "{\"title\": \"Profit by region\", \"dataset\": \"regions\", \"x\": \"region\", \"y\": \"profit\", \"kind\": \"bar\"}"),
            ModelCall(run, "show_chart: the chart was not shown, \"profit\" is not a column of regions.", "Look the dataset up and use the margin column.", 1460, 38, 400),
            Describe(run, DemoData.Regions),
            Show(run, PawtraceViewTools.ShowChart,
                "{\"title\": \"Margin by region, 2026\", \"dataset\": \"regions\", \"x\": \"region\", \"y\": \"margin\", \"kind\": \"bar\", \"unit\": \"%\"}"),
            ModelCall(run, "Chart shown.", reply, 1690, 60, 360),
            Stream(reply, run.Wait)))
        {
            yield return u;
        }
    }

    private static async IAsyncEnumerable<ChatUpdate> General(string prompt, Run run)
    {
        const string reply = "I can chart the cold-room readings, compare the regions, list orders or walk through the year's incidents. Try one of the questions below.";
        await foreach (var u in Concat(
            ModelCall(run, prompt, reply, 980, 40, 420),
            Stream(reply, run.Wait)))
        {
            yield return u;
        }
    }
}
