using System.Net;
using Pawtrace.Usage;

namespace Pawtrace.AgUi.Tests;

/// <summary>HttpChatRunStore against the server sample's /runs endpoints (an in-memory store behind them).</summary>
public class RunStoreTests(SampleServerFixture server) : IClassFixture<SampleServerFixture>
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    private static ChatRunRecord Rec(string id, DateTimeOffset at, string model, RunRecordOutcome outcome = RunRecordOutcome.Done) => new()
    {
        Id = id,
        StartedAt = at,
        DurationMs = 1500,
        Agent = "Support agent",
        Model = model,
        Models = [new ChatModelUsage { Model = model, InputTokens = 1000, OutputTokens = 100, Cost = 0.01m }],
        InputTokens = 1000,
        OutputTokens = 100,
        Cost = 0.01m,
        Outcome = outcome,
        Title = "Question " + id,
        Steps = [new ChatRunStepRecord { Id = "m1", Kind = BlaizioNw.Ui.ChatRunStepKind.Model, Name = model, StartMs = 0, DurationMs = 1400, Output = "Hi" }],
    };

    [Fact]
    public async Task Saves_queries_summarises_and_loads_runs_over_HTTP()
    {
        var http = new HttpClient();
        var store = new HttpChatRunStore(http, server.BaseUrl + "/runs/");
        var changed = 0;
        store.Changed += () => changed++;
        var prefix = Guid.NewGuid().ToString("N")[..8];
        await store.SaveAsync(Rec(prefix + "-a", T0, "large"));
        await store.SaveAsync(Rec(prefix + "-b", T0.AddHours(1), "small", RunRecordOutcome.Error));
        await store.SaveAsync(Rec(prefix + "-c", T0.AddHours(26), "large"));
        Assert.Equal(3, changed);

        var page = await store.QueryAsync(new ChatRunQuery { Text = prefix, Take = 2 });
        Assert.Equal(3, page.Total);
        Assert.Equal([prefix + "-c", prefix + "-b"], page.Items.Select(r => r.Id));
        // A page leaves the steps out; the run by id has them.
        Assert.All(page.Items, r => Assert.Null(r.Steps));
        var one = await store.GetAsync(prefix + "-b");
        Assert.Equal("Hi", Assert.Single(one!.Steps!).Output);
        Assert.Equal(RunRecordOutcome.Error, one.Outcome);
        Assert.Null(await store.GetAsync("no-such-run"));

        var errors = await store.QueryAsync(new ChatRunQuery { Text = prefix, Outcome = RunRecordOutcome.Error });
        Assert.Equal(prefix + "-b", Assert.Single(errors.Items).Id);

        var summary = await store.SummarizeAsync(new ChatRunQuery { Text = prefix, From = T0, To = T0.AddDays(2) }, ChatUsageBucket.Day, TimeSpan.FromHours(2));
        Assert.Equal(120, summary.OffsetMinutes);
        Assert.Equal(3, summary.Totals.Runs);
        Assert.Equal(1, summary.Totals.Errors);
        Assert.Equal(["large", "small"], summary.Models.Select(m => m.Model));
        Assert.Equal(TimeSpan.FromHours(2), summary.Points[0].Start.Offset);

        var facets = await store.FacetsAsync();
        Assert.Contains("large", facets.Models);
        Assert.Contains("Support agent", facets.Agents);
    }

    [Fact]
    public async Task A_bad_request_answers_400_with_the_reason()
    {
        var http = new HttpClient();
        var response = await http.GetAsync(server.BaseUrl + "/runs?sort=price");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("sort", await response.Content.ReadAsStringAsync());

        response = await http.GetAsync(server.BaseUrl + "/runs/summary?bucket=hour&from=2020-01-01&to=2026-01-01");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        response = await http.PostAsync(server.BaseUrl + "/runs", new StringContent("{\"id\":\"\"}", System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var store = new HttpChatRunStore(http, server.BaseUrl + "/runs");
        await Assert.ThrowsAsync<AgUiConnectionException>(() => store.QueryAsync(new ChatRunQuery { Take = -1, Sort = (ChatRunSort)99 }));
    }
}
