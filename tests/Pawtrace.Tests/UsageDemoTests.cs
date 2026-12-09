using Pawtrace.Demos;
using Pawtrace.Usage;

namespace Pawtrace.Tests;

/// <summary>The AI usage demo's made-up runs: their number, their pattern, the spike and the burst.</summary>
public class UsageDemoTests
{
    private static readonly DateTimeOffset End = new(2026, 12, 9, 15, 30, 0, TimeSpan.Zero);

    [Fact]
    public async Task The_demo_makes_a_quarter_of_runs_with_a_cost_spike_and_an_error_burst()
    {
        var runs = UsageData.Generate(End).ToArray();
        Assert.Equal(UsageData.RunCount, runs.Length);
        Assert.Equal(runs.Length, runs.Select(r => r.Id).Distinct().Count());
        Assert.True(runs.Zip(runs.Skip(1), (a, b) => a.StartedAt <= b.StartedAt).All(x => x), "oldest first");
        Assert.True(runs[0].StartedAt >= End.AddDays(-UsageData.Days));
        Assert.True(runs[^1].StartedAt < End);
        Assert.Equal(3, runs.Select(r => r.Model).Distinct().Count());
        Assert.Equal(2, runs.Select(r => r.Agent).Distinct().Count());

        // The same seed: the same runs.
        Assert.Equal(runs.Take(50).Select(r => (r.Id, r.StartedAt, r.Cost)), UsageData.Generate(End).Take(50).Select(r => (r.Id, r.StartedAt, r.Cost)));

        var store = new InMemoryChatRunStore();
        store.AddRange(runs);
        var days = await store.SummarizeAsync(new ChatRunQuery { From = End.AddDays(-90), To = End }, ChatUsageBucket.Day);
        var costs = days.Points.Select(p => p.Cost).ToArray();
        var median = costs.OrderBy(c => c).ElementAt(costs.Length / 2);
        var spikeDay = days.Points.OrderByDescending(p => p.Cost).First().Start;
        Assert.InRange((End - spikeDay).TotalDays, 11, 14);
        Assert.True(days.Points.Max(p => p.Cost) > 1.6 * median, "a cost spike");

        var hours = await store.SummarizeAsync(new ChatRunQuery { From = End.AddDays(-7), To = End }, ChatUsageBucket.Hour);
        var worst = hours.Points.Where(p => p.Runs > 20).OrderByDescending(p => p.ErrorRate).First();
        Assert.InRange((End - worst.Start).TotalHours, 70, 80);
        Assert.True(worst.ErrorRate > 0.15, $"an error burst ({worst.ErrorRate:P0})");
        Assert.True(days.Totals.ErrorRate < 0.03);

        // Weekdays are busier than weekends.
        var weekday = days.Points.Where(p => p.Start.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)).Average(p => p.Runs);
        var weekend = days.Points.Where(p => p.Start.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday).Average(p => p.Runs);
        Assert.True(weekday > 1.8 * weekend);
    }

    [Fact]
    public async Task The_demo_store_makes_up_a_run_s_steps_when_it_is_opened()
    {
        var store = new DemoRunStore();
        var runs = UsageData.Generate(End, 3000).ToArray();
        foreach (var r in runs)
        {
            await store.SaveAsync(r);
        }

        foreach (var outcome in Enum.GetValues<RunRecordOutcome>())
        {
            var run = runs.First(r => r.Outcome == outcome);
            var full = await store.GetAsync(run.Id);
            Assert.NotNull(full!.Steps);
            var flow = full.ToFlowRun();
            Assert.All(flow.Steps, s => Assert.True(s.EndedAt <= flow.EndedAt!.Value.AddMilliseconds(5), $"{outcome}: {s.Name} ends after the run"));
            var again = ChatRunRecord.From(flow, full.CachedInputTokens, null, full.Agent, false, End);
            Assert.Equal(outcome, again.Outcome);
            var blueprint = AiUsageDemo.Blueprint(full.Agent)!;
            Assert.NotNull(blueprint);
            Assert.All(full.Steps!.Where(s => s.Kind == BlaizioNw.Ui.ChatRunStepKind.Tool), s => Assert.Contains(s.Name, blueprint.Tools.Select(t => t.Name)));
        }
    }
}

public class UsageDemoMakeTests
{
    [Fact]
    public async Task Making_the_runs_fills_the_shared_store_once()
    {
        await UsageData.EnsureAsync();
        Assert.NotNull(UsageData.Milliseconds.Peek());
        Assert.Equal(UsageData.RunCount, UsageData.Made.Peek());
        Assert.Same(UsageData.EnsureAsync(), UsageData.EnsureAsync());
        Assert.True((await UsageData.Store.FacetsAsync()).Count >= UsageData.RunCount);
    }
}
