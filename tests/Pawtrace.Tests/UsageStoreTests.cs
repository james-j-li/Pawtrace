using System.Diagnostics;
using System.Runtime.CompilerServices;
using BlaizioNw.Ui;
using Pawtrace.Usage;
using static Pawtrace.Tests.Samples;

namespace Pawtrace.Tests;

/// <summary>The run record, the in-memory run store (filters, sort, paging, buckets, percentiles), its JSON and the recorder.</summary>
public class UsageStoreTests
{
    private static readonly ChatPricing Pricing = new ChatPricing()
        .Add("demo-model", 2m, 8m, 0.5m)
        .Add("small", 0.2m, 0.8m);

    private static ChatRunRecord Rec(string id, DateTimeOffset at, double ms, string model = "demo-model", string agent = "Support agent",
        RunRecordOutcome outcome = RunRecordOutcome.Done, long input = 1000, long output = 100, decimal? cost = 0.01m, string? title = null, int tools = 1) => new()
        {
            Id = id,
            StartedAt = at,
            DurationMs = ms,
            Agent = agent,
            Model = model,
            Models = [new ChatModelUsage { Model = model, InputTokens = input, OutputTokens = output, Cost = cost }],
            InputTokens = input,
            OutputTokens = output,
            Cost = cost,
            Outcome = outcome,
            ToolCalls = tools,
            StepCount = tools + 1,
            Title = title,
            Error = outcome == RunRecordOutcome.Error ? "Tool timed out" : null,
        };

    // ---- the record ---------------------------------------------------------------------------------

    [Fact]
    public void A_record_splits_tokens_and_cost_by_model_and_counts_tools()
    {
        var run = FullRun() with { Model = "demo-model", InputTokens = 2400, OutputTokens = 240 };
        // The full run's model steps: demo-model 900+300+1200 in, 60+40+140 out. The sub-agent's model call is
        // renamed "small" to have two models.
        var steps = run.Steps.Select(s => s.Id == "s2" ? s with { Name = "small" } : s).ToArray();
        run = run with { Steps = steps };

        var r = ChatRunRecord.From(run, 50, Pricing, "Support agent", includeSteps: true, now: T0);

        Assert.Equal("demo-model", r.Model);
        Assert.Equal(["demo-model", "small"], r.Models.Select(m => m.Model));
        var big = r.Models[0];
        // Steps: 2100 in / 200 out on demo-model; the run's totals hold 0 more in (2400 - 2400) and 0 out.
        Assert.Equal(2100, big.InputTokens);
        Assert.Equal(200, big.OutputTokens);
        Assert.Equal(50, big.CachedInputTokens);
        Assert.Equal((2100 * 2m + 200 * 8m + 50 * 0.5m) / 1_000_000m, big.Cost);
        Assert.Equal(300, r.Models[1].InputTokens);
        Assert.Equal((300 * 0.2m + 40 * 0.8m) / 1_000_000m, r.Models[1].Cost);
        Assert.Equal(r.Models.Sum(m => m.Cost), r.Cost);
        Assert.Equal(2400, r.InputTokens);
        Assert.Equal(240, r.OutputTokens);
        Assert.Equal(5, r.ToolCalls);
        Assert.Equal(13, r.StepCount);
        Assert.Equal(5600, r.DurationMs, 3);
        Assert.Equal(5000, r.FirstTextMs!.Value, 3);
        Assert.Equal(RunRecordOutcome.Done, r.Outcome);
        Assert.Equal("Support agent", r.Agent);
    }

    [Fact]
    public void Tokens_the_steps_do_not_carry_go_to_the_answering_model_and_unpriced_models_cost_nothing()
    {
        var run = new FlowRun(T0, [Step("m1", ChatRunStepKind.Model, "demo-model", 0, 1, inTokens: 100, outTokens: 10)], At(2),
            Model: "other", InputTokens: 500, OutputTokens: 50);
        var r = ChatRunRecord.From(run, null, Pricing, null, false, T0);

        Assert.Equal(["other", "demo-model"], r.Models.Select(m => m.Model));
        Assert.Equal(400, r.Models[0].InputTokens);
        Assert.Equal(40, r.Models[0].OutputTokens);
        Assert.Null(r.Models[0].Cost);
        Assert.Equal((100 * 2m + 10 * 8m) / 1_000_000m, r.Cost);
        Assert.Null(r.Steps);
        Assert.Null(ChatRunRecord.From(run, null, null, null, false, T0).Cost);
    }

    [Theory]
    [InlineData("error", RunRecordOutcome.Error)]
    [InlineData("stopped", RunRecordOutcome.Stopped)]
    [InlineData("blocked", RunRecordOutcome.Blocked)]
    [InlineData("tool-failed", RunRecordOutcome.Done)]
    public void The_outcome_says_error_stopped_or_blocked(string how, RunRecordOutcome expected)
    {
        var run = how switch
        {
            "error" => new FlowRun(T0, [Step("m1", ChatRunStepKind.Model, "demo-model", 0, 1, ChatRunStepStatus.Error)], At(1), Error: "Model overloaded"),
            "stopped" => new FlowRun(T0, [Step("t1", ChatRunStepKind.Tool, "lookup", 0, 1, ChatRunStepStatus.Error) with { Outcome = FlowStepOutcome.Stopped }], At(1), Stopped: true),
            "blocked" => new FlowRun(T0, [Step("g1", ChatRunStepKind.Custom, "Prompt-injection check", 0, 0.4, ChatRunStepStatus.Error, output: "Instructions in the message")], At(0.5)),
            _ => new FlowRun(T0, [Step("t1", ChatRunStepKind.Tool, "track", 0, 1, ChatRunStepStatus.Error, output: "Carrier down"), Step("m1", ChatRunStepKind.Model, "demo-model", 1, 2)], At(2)),
        };

        var r = ChatRunRecord.From(run, null, null, null, true, T0);
        Assert.Equal(expected, r.Outcome);
        Assert.Equal(how == "error" ? "Model overloaded" : null, r.Error);
    }

    [Fact]
    public void A_record_gives_back_the_run_for_the_flow_and_the_inspector()
    {
        var run = FullRun() with { Id = "run-7", Model = "demo-model" };
        var back = ChatRunRecord.From(run, null, Pricing, "Support agent", true, T0).ToFlowRun();

        Assert.Equal("run-7", back.Id);
        Assert.Equal(run.StartedAt, back.StartedAt);
        Assert.Equal(run.EndedAt, back.EndedAt);
        Assert.Equal(run.FirstTextAt, back.FirstTextAt);
        Assert.Equal(run.Steps.Select(s => (s.Id, s.ParentId, s.Kind, s.Name, s.StartedAt, s.EndedAt, s.Status, s.Output)),
            back.Steps.Select(s => (s.Id, s.ParentId, s.Kind, s.Name, s.StartedAt, s.EndedAt, s.Status, s.Output)));
        var state = AgentFlowState.Compute(Support(), back);
        Assert.StartsWith("Done in", state.Status);
    }

    // ---- the recorder on a real session -------------------------------------------------------------

    [Fact]
    public async Task The_recorder_saves_each_finished_run_with_its_question_tags_and_a_stop()
    {
        var gate = new TaskCompletionSource();
        var second = false;
        async IAsyncEnumerable<ChatUpdate> Respond(ChatRequest request, [EnumeratorCancellation] CancellationToken ct)
        {
            yield return ChatUpdate.StepStarted("m1", ChatRunStepKind.Model, "demo-model");
            yield return ChatUpdate.StepEnded("m1", "Look it up.", inputTokens: 1200, outputTokens: 80);
            yield return ChatUpdate.Usage("demo-model", 1200, 80, 300);
            yield return ChatUpdate.ToolStarted("c1", "lookup_customer", "{}");
            if (second)
            {
                gate.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct);
            }

            yield return ChatUpdate.ToolEnded("c1", "{\"id\":42}");
            yield return "Found you.";
        }

        var store = new InMemoryChatRunStore();
        var session = new ChatSession(Respond);
        var changed = 0;
        store.Changed += () => changed++;
        using (PtRunRecorder.Attach(session, store, Pricing, "Support agent", new PtRunRecorderOptions { Tags = (_, _) => new Dictionary<string, string> { ["user"] = "u-42" } }))
        {
            await session.SendAsync("Where is my order?\nIt is late.");
            second = true;
            var sending = session.SendAsync("And the refund?");
            await gate.Task;
            session.Stop();
            await sending;
            await Task.Delay(10);
        }

        second = false;
        await session.SendAsync("After detaching");
        var page = await store.QueryAsync(new ChatRunQuery { Sort = ChatRunSort.Started, Descending = false });
        Assert.Equal(2, page.Total);
        Assert.Equal(2, changed);
        var (first, stopped) = (page.Items[0], page.Items[1]);
        Assert.Equal("Where is my order?", first.Title);
        Assert.Equal(RunRecordOutcome.Done, first.Outcome);
        Assert.Equal(1200, first.InputTokens);
        Assert.Equal(300, first.CachedInputTokens);
        Assert.Equal((1200 * 2m + 80 * 8m + 300 * 0.5m) / 1_000_000m, first.Cost);
        Assert.Equal("u-42", first.Tags!["user"]);
        Assert.Equal(1, first.ToolCalls);
        Assert.NotNull(first.Steps);
        Assert.Equal(RunRecordOutcome.Stopped, stopped.Outcome);
        Assert.Equal("And the refund?", stopped.Title);
        Assert.Equal(first, await store.GetAsync(first.Id));
    }

    // ---- queries ------------------------------------------------------------------------------------

    private static InMemoryChatRunStore Store()
    {
        var store = new InMemoryChatRunStore();
        store.AddRange(
        [
            Rec("a", T0, 1200, title: "Refund for order 1042"),
            Rec("b", T0.AddMinutes(10), 300, model: "small", cost: 0.001m),
            Rec("c", T0.AddMinutes(20), 9000, outcome: RunRecordOutcome.Error, cost: 0.05m),
            Rec("d", T0.AddHours(2), 800, agent: "Data analyst", outcome: RunRecordOutcome.Blocked, cost: null),
            Rec("e", T0.AddHours(25), 2500, model: "small", outcome: RunRecordOutcome.Stopped, cost: 0.002m) with { Tags = new Dictionary<string, string> { ["conversation"] = "conv-9" } },
        ]);
        return store;
    }

    [Fact]
    public async Task Filters_narrow_by_time_model_agent_outcome_and_text()
    {
        var store = Store();
        async Task<string> Ids(ChatRunQuery q) => string.Concat((await store.QueryAsync(q with { Descending = false })).Items.Select(r => r.Id));

        Assert.Equal("abcde", await Ids(new ChatRunQuery()));
        Assert.Equal("bc", await Ids(new ChatRunQuery { From = T0.AddMinutes(10), To = T0.AddHours(2) }));
        Assert.Equal("be", await Ids(new ChatRunQuery { Model = "SMALL" }));
        Assert.Equal("d", await Ids(new ChatRunQuery { Agent = "data analyst" }));
        Assert.Equal("c", await Ids(new ChatRunQuery { Outcome = RunRecordOutcome.Error }));
        Assert.Equal("a", await Ids(new ChatRunQuery { Text = "order 1042" }));
        Assert.Equal("c", await Ids(new ChatRunQuery { Text = "timed out" }));
        Assert.Equal("e", await Ids(new ChatRunQuery { Text = "conv-9" }));
        Assert.Equal("", await Ids(new ChatRunQuery { Model = "unknown" }));
        Assert.Equal("", await Ids(new ChatRunQuery { Agent = "nobody" }));
        Assert.Equal("", await Ids(new ChatRunQuery { From = T0.AddDays(3) }));
    }

    [Fact]
    public async Task Sorts_and_pages_newest_first_by_default_ties_by_start()
    {
        var store = Store();
        async Task<string> Ids(ChatRunQuery q) => string.Concat((await store.QueryAsync(q)).Items.Select(r => r.Id));

        Assert.Equal("edcba", await Ids(new ChatRunQuery()));
        Assert.Equal("ceadb", await Ids(new ChatRunQuery { Sort = ChatRunSort.Duration }));
        Assert.Equal("adb", await Ids(new ChatRunQuery { Sort = ChatRunSort.Duration, Skip = 2, Take = 3 }));
        // Unpriced first when ascending.
        Assert.Equal("dbeac", await Ids(new ChatRunQuery { Sort = ChatRunSort.Cost, Descending = false }));
        Assert.Equal("ca", await Ids(new ChatRunQuery { Sort = ChatRunSort.Cost, Take = 2 }));
        Assert.Equal("dabce", await Ids(new ChatRunQuery { Sort = ChatRunSort.Agent, Descending = false }));
        Assert.Equal("acdbe", await Ids(new ChatRunQuery { Sort = ChatRunSort.Model, Descending = false }));
        // Equal tokens: newest first descending, oldest first ascending.
        Assert.Equal("edcba", await Ids(new ChatRunQuery { Sort = ChatRunSort.Tokens }));
        Assert.Equal("abcde", await Ids(new ChatRunQuery { Sort = ChatRunSort.Tokens, Descending = false }));

        var page = await store.QueryAsync(new ChatRunQuery { Skip = 4, Take = 10 });
        Assert.Equal(5, page.Total);
        Assert.Equal("a", Assert.Single(page.Items).Id);
        Assert.Empty((await store.QueryAsync(new ChatRunQuery { Skip = 9 })).Items);
    }

    [Fact]
    public async Task The_top_few_by_selection_agree_with_a_full_sort()
    {
        var store = new InMemoryChatRunStore();
        var rng = new Random(7);
        store.AddRange(Enumerable.Range(0, 5000).Select(i => Rec("r" + i, T0.AddSeconds(i), rng.Next(50, 400) * 10, cost: rng.Next(0, 30) / 1000m)));
        foreach (var sort in new[] { ChatRunSort.Duration, ChatRunSort.Cost, ChatRunSort.Tokens })
        {
            foreach (var desc in new[] { true, false })
            {
                var all = (await store.QueryAsync(new ChatRunQuery { Sort = sort, Descending = desc, Take = 5000 })).Items;
                var top = (await store.QueryAsync(new ChatRunQuery { Sort = sort, Descending = desc, Skip = 10, Take = 25 })).Items;
                Assert.Equal(all.Skip(10).Take(25).Select(r => r.Id), top.Select(r => r.Id));
            }
        }
    }

    [Fact]
    public async Task Runs_added_out_of_order_are_read_in_order_and_an_id_saved_again_replaces_its_run()
    {
        var store = new InMemoryChatRunStore();
        await store.SaveAsync(Rec("late", T0.AddHours(5), 100));
        await store.SaveAsync(Rec("early", T0, 100));
        await store.SaveAsync(Rec("mid", T0.AddHours(1), 100));
        await store.SaveAsync(Rec("mid", T0.AddHours(1), 777));

        var page = await store.QueryAsync(new ChatRunQuery { Descending = false });
        Assert.Equal(["early", "mid", "late"], page.Items.Select(r => r.Id));
        Assert.Equal(777, page.Items[1].DurationMs);
        var facets = await store.FacetsAsync();
        Assert.Equal(3, facets.Count);
        Assert.Equal(T0, facets.First);
        Assert.Equal(T0.AddHours(5), facets.Last);
        Assert.Equal(["demo-model"], facets.Models);
        Assert.Equal(["Support agent"], facets.Agents);
        store.Clear();
        Assert.Equal(0, store.Count);
        Assert.Null(await store.GetAsync("mid"));
    }

    // ---- summaries ----------------------------------------------------------------------------------

    [Fact]
    public async Task A_summary_has_every_bucket_with_totals_per_model_and_percentiles()
    {
        var store = Store();
        var s = await store.SummarizeAsync(new ChatRunQuery { From = T0, To = new DateTimeOffset(T0.Date.AddDays(2), TimeSpan.Zero) }, ChatUsageBucket.Day);

        Assert.Equal(2, s.Points.Count);
        Assert.Equal(T0.Date, s.Points[0].Start.UtcDateTime);
        Assert.Equal(4, s.Points[0].Runs);
        Assert.Equal(1, s.Points[1].Runs);
        Assert.Equal(1, s.Points[0].Errors);
        Assert.Equal(1, s.Points[0].Blocked);
        Assert.Equal(1, s.Points[1].Stopped);
        Assert.Equal(5, s.Totals.Runs);
        Assert.Equal(0.2, s.Totals.ErrorRate, 6);
        Assert.Equal(0.01 + 0.001 + 0.05 + 0.002, s.Totals.Cost, 9);
        Assert.Equal(5000, s.Totals.InputTokens);
        Assert.Equal(5, s.Totals.ToolCalls);
        // Durations 300, 800, 1200, 2500, 9000: median 1200, p95 between 2500 and 9000.
        Assert.Equal(1200, s.Totals.P50Ms);
        Assert.Equal(2500 + 0.8 * (9000 - 2500), s.Totals.P95Ms, 6);
        Assert.Equal(1000, s.Points[0].P50Ms);
        Assert.Equal(2500, s.Points[1].P50Ms);

        Assert.Equal(["demo-model", "small"], s.Models.Select(m => m.Model));
        Assert.Equal(3, s.Models[0].Runs);
        Assert.Equal(1, s.Models[0].Errors);
        Assert.Equal(0.06, s.Models[0].Cost, 9);
        Assert.Equal((1200 + 9000 + 800) / 3.0, s.Models[0].AverageMs, 6);
        Assert.Equal([3, 1], s.Points[0].ByModel.Select(m => m.Runs));
        Assert.Equal([0, 1], s.Points[1].ByModel.Select(m => m.Runs));
        Assert.Equal(1100, s.Points[1].ByModel[1].Tokens);
    }

    [Theory]
    [InlineData(0, "2026-12-08T00:00:00+00:00", "2026-12-09T00:00:00+00:00")]
    [InlineData(330, "2026-12-08T00:00:00+05:30", "2026-12-09T00:00:00+05:30")]
    [InlineData(-600, "2026-12-08T00:00:00-10:00", "2026-12-09T00:00:00-10:00")]
    public async Task Day_buckets_start_at_midnight_at_the_offset(int offsetMinutes, string first, string second)
    {
        // 2026-12-08 12:00 UTC is the 8th in each of these zones; 13:00 later it is the 9th in +05:30 and
        // still the 8th at -10:00.
        var store = new InMemoryChatRunStore();
        store.Add(Rec("a", T0, 100));
        store.Add(Rec("b", T0.AddHours(13), 100));
        var offset = TimeSpan.FromMinutes(offsetMinutes);
        var s = await store.SummarizeAsync(new ChatRunQuery { From = T0, To = T0.AddDays(1) }, ChatUsageBucket.Day, offset);

        Assert.Equal(DateTimeOffset.Parse(first), s.Points[0].Start);
        Assert.Equal(offset, s.Points[0].Start.Offset);
        Assert.Equal(offsetMinutes, s.OffsetMinutes);
        Assert.Equal(DateTimeOffset.Parse(second), s.Points[1].Start);
        var split = offsetMinutes == -600 ? new[] { 2, 0 } : new[] { 1, 1 };
        Assert.Equal(split, s.Points.Select(p => p.Runs).Take(2));
    }

    [Fact]
    public void Bucket_edges_hours_days_weeks_from_Monday()
    {
        var at = new DateTimeOffset(2026, 12, 10, 23, 59, 59, TimeSpan.Zero); // a Thursday
        Assert.Equal(new DateTimeOffset(2026, 12, 10, 23, 0, 0, TimeSpan.Zero), ChatUsageMath.Floor(at, ChatUsageBucket.Hour, TimeSpan.Zero));
        Assert.Equal(new DateTimeOffset(2026, 12, 10, 0, 0, 0, TimeSpan.Zero), ChatUsageMath.Floor(at, ChatUsageBucket.Day, TimeSpan.Zero));
        Assert.Equal(new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero), ChatUsageMath.Floor(at, ChatUsageBucket.Week, TimeSpan.Zero));
        // One hour ahead it is Friday already; a Sunday belongs to the week that began the Monday before.
        Assert.Equal(new DateTimeOffset(2026, 12, 11, 0, 0, 0, TimeSpan.FromHours(1)), ChatUsageMath.Floor(at, ChatUsageBucket.Day, TimeSpan.FromHours(1)));
        Assert.Equal(new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero), ChatUsageMath.Floor(new DateTimeOffset(2026, 12, 13, 22, 0, 0, TimeSpan.Zero), ChatUsageBucket.Week, TimeSpan.Zero));
        // A bucket edge belongs to the bucket it starts.
        var edge = new DateTimeOffset(2026, 12, 10, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal(edge, ChatUsageMath.Floor(edge, ChatUsageBucket.Day, TimeSpan.Zero));
        Assert.Equal(24, ChatUsageMath.Starts(edge, edge.AddDays(1), ChatUsageBucket.Hour, TimeSpan.Zero).Count);
        Assert.Equal(25, ChatUsageMath.Starts(edge, edge.AddDays(1).AddTicks(1), ChatUsageBucket.Hour, TimeSpan.Zero).Count);
        Assert.Single(ChatUsageMath.Starts(edge, edge, ChatUsageBucket.Day, TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => ChatUsageMath.Starts(edge, edge.AddYears(5), ChatUsageBucket.Hour, TimeSpan.Zero));
    }

    [Theory]
    [InlineData(new double[] { 5 }, 0.95, 5)]
    [InlineData(new double[] { 1, 2, 3, 4 }, 0.5, 2.5)]
    [InlineData(new double[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 }, 0.95, 9.55)]
    [InlineData(new double[] { 10, 20 }, 0, 10)]
    [InlineData(new double[] { 10, 20 }, 1, 20)]
    [InlineData(new double[0], 0.5, 0)]
    public void Percentiles_interpolate_between_ranks(double[] sorted, double q, double expected) =>
        Assert.Equal(expected, ChatUsageMath.Percentile(sorted, q), 9);

    [Fact]
    public async Task An_empty_store_summarises_to_one_empty_bucket()
    {
        var s = await new InMemoryChatRunStore().SummarizeAsync(new ChatRunQuery { From = T0, To = T0.AddHours(3) }, ChatUsageBucket.Hour);
        Assert.Equal(3, s.Points.Count);
        Assert.All(s.Points, p => Assert.Equal(0, p.Runs));
        Assert.Equal(0, s.Totals.P95Ms);
        Assert.Empty(s.Models);
    }

    // ---- JSON and query strings ---------------------------------------------------------------------

    [Fact]
    public async Task Records_pages_summaries_and_facets_round_trip_through_JSON()
    {
        var record = ChatRunRecord.From(FullRun() with { Id = "run-1", Model = "demo-model" }, 10, Pricing, "Support agent", true, T0) with
        {
            Title = "Refund?",
            Tags = new Dictionary<string, string> { ["user"] = "u-1" },
        };
        var json = ChatRunJson.Write(record);
        Assert.Contains("\"outcome\":\"done\"", json);
        Assert.Contains("\"kind\":\"custom\"", json);
        Assert.Contains("\"startedAt\":\"2026-12-08T12:00:00+00:00\"", json);
        Assert.DoesNotContain("\"error\"", json);
        var back = ChatRunJson.ReadRecord(json);
        Assert.Equal(ChatRunJson.Write(back), json);
        Assert.Equal(record.Steps!.Count, back.Steps!.Count);
        Assert.Equal(record.Cost, back.Cost);

        var store = Store();
        var page = await store.QueryAsync(new ChatRunQuery { Take = 2 });
        var pageBack = ChatRunJson.ReadPage(ChatRunJson.Write(page));
        Assert.Equal(5, pageBack.Total);
        Assert.Equal(page.Items.Select(r => r.Id), pageBack.Items.Select(r => r.Id));

        var summary = await store.SummarizeAsync(new ChatRunQuery(), ChatUsageBucket.Hour, TimeSpan.FromHours(1));
        var summaryJson = ChatRunJson.Write(summary);
        Assert.Contains("\"bucket\":\"hour\"", summaryJson);
        Assert.Contains("\"offsetMinutes\":60", summaryJson);
        Assert.Equal(summaryJson, ChatRunJson.Write(ChatRunJson.ReadSummary(summaryJson)));

        var facets = await store.FacetsAsync();
        Assert.Equal(facets.Models, ChatRunJson.ReadFacets(ChatRunJson.Write(facets)).Models);
        Assert.Throws<FormatException>(() => ChatRunJson.ReadRecord("{\"outcome\":\"exploded\"}"));
        Assert.Throws<FormatException>(() => ChatRunJson.ReadRecord("not json"));
    }

    [Fact]
    public void A_query_round_trips_through_a_query_string()
    {
        var query = new ChatRunQuery
        {
            From = T0,
            To = T0.AddDays(7),
            Model = "demo model",
            Agent = "Support agent",
            Outcome = RunRecordOutcome.Blocked,
            Text = "a&b=c",
            Sort = ChatRunSort.ToolCalls,
            Descending = false,
            Skip = 100,
            Take = 25,
        };
        var text = ChatRunJson.ToQueryString(query);
        Assert.Contains("outcome=blocked", text);
        Assert.Contains("sort=toolCalls", text);
        var parts = text.Split('&').Select(p => p.Split('=')).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
        Assert.Equal(query, ChatRunJson.ParseQuery(n => parts.GetValueOrDefault(n)));
        Assert.Equal(new ChatRunQuery(), ChatRunJson.ParseQuery(_ => null));
        Assert.Throws<FormatException>(() => ChatRunJson.ParseQuery(n => n == "sort" ? "price" : null));
        Assert.Throws<FormatException>(() => ChatRunJson.ParseQuery(n => n == "from" ? "yesterday" : null));
        Assert.Equal((ChatUsageBucket.Week, TimeSpan.FromMinutes(-300)), ChatRunJson.ParseBucket(n => n == "bucket" ? "week" : n == "offset" ? "-300" : null));
        Assert.Throws<FormatException>(() => ChatRunJson.ParseBucket(n => n == "offset" ? "9999" : null));
        Assert.Equal("bucket=hour&offset=330", ChatRunJson.ToQueryString(ChatUsageBucket.Hour, TimeSpan.FromMinutes(330)));
    }

    [Fact]
    public void The_previous_period_is_as_long_and_ends_where_this_one_starts()
    {
        var q = new ChatRunQuery { From = T0, To = T0.AddDays(7), Model = "x" };
        Assert.Equal(q with { From = T0.AddDays(-7), To = T0 }, q.Previous());
    }

    [Fact]
    public void Runs_export_as_CSV()
    {
        var csv = ChatRunJson.ToCsv([Rec("a", T0, 1234.4, title: "Say \"hi\", please"), Rec("b", T0, 5, outcome: RunRecordOutcome.Error, cost: null)], "USD");
        var lines = csv.Split("\r\n");
        Assert.StartsWith("id,started,duration_ms,agent,model,models,input_tokens,output_tokens,cached_input_tokens,cost_USD,outcome", lines[0]);
        Assert.Equal("a,2026-12-08T12:00:00.0000000+00:00,1234,Support agent,demo-model,demo-model,1000,100,0,0.01,done,1,2,\"Say \"\"hi\"\", please\",", lines[1]);
        Assert.EndsWith(",error,1,2,,Tool timed out", lines[2]);
    }

    // ---- 100,000 runs -------------------------------------------------------------------------------

    [Fact]
    public async Task A_hundred_thousand_runs_query_and_summarise_in_milliseconds()
    {
        var models = new[] { "large", "small", "reasoning" };
        var rng = new Random(1);
        var start = T0.AddDays(-90);
        var records = new ChatRunRecord[100_000];
        for (var i = 0; i < records.Length; i++)
        {
            var model = models[rng.Next(3)];
            records[i] = Rec("r" + i, start.AddSeconds(i * 77.76), rng.Next(200, 20_000), model: model,
                agent: i % 3 == 0 ? "Data analyst" : "Support agent", outcome: rng.Next(50) == 0 ? RunRecordOutcome.Error : RunRecordOutcome.Done,
                input: rng.Next(100, 5000), output: rng.Next(10, 800), cost: rng.Next(1, 5000) / 100_000m, title: "Question " + i);
        }

        var store = new InMemoryChatRunStore();
        var clock = Stopwatch.StartNew();
        store.AddRange(records);
        var add = clock.Elapsed.TotalMilliseconds;

        // Warm up (JIT), then time.
        var range = new ChatRunQuery { From = start, To = T0 };
        await store.QueryAsync(range);
        await store.SummarizeAsync(range, ChatUsageBucket.Day);
        await store.QueryAsync(range with { Sort = ChatRunSort.Cost, Skip = 50_000 });

        clock.Restart();
        var newest = await store.QueryAsync(range with { Take = 50 });
        var tNewest = clock.Elapsed.TotalMilliseconds;
        clock.Restart();
        var costly = await store.QueryAsync(range with { Sort = ChatRunSort.Cost, Take = 5 });
        var tTop = clock.Elapsed.TotalMilliseconds;
        clock.Restart();
        var deep = await store.QueryAsync(range with { Sort = ChatRunSort.Duration, Skip = 50_000, Take = 50 });
        var tDeep = clock.Elapsed.TotalMilliseconds;
        clock.Restart();
        var filtered = await store.QueryAsync(range with { Model = "small", Outcome = RunRecordOutcome.Error, Text = "question 9" });
        var tFiltered = clock.Elapsed.TotalMilliseconds;
        clock.Restart();
        var daily = await store.SummarizeAsync(range, ChatUsageBucket.Day);
        var tDaily = clock.Elapsed.TotalMilliseconds;
        clock.Restart();
        var hourly = await store.SummarizeAsync(range, ChatUsageBucket.Hour, TimeSpan.FromHours(1));
        var tHourly = clock.Elapsed.TotalMilliseconds;

        Assert.Equal(100_000, newest.Total);
        Assert.Equal("r99999", newest.Items[0].Id);
        Assert.Equal(records.Max(r => r.Cost), costly.Items[0].Cost);
        Assert.Equal(50, deep.Items.Count);
        Assert.True(filtered.Total > 0);
        Assert.Equal(100_000, daily.Totals.Runs);
        Assert.Equal(91, daily.Points.Count);
        Assert.Equal(100_000, hourly.Points.Sum(p => p.Runs));
        Assert.Equal(3, hourly.Models.Count);

        // Generous bounds (a shared CI machine); typical times are printed.
        Console.WriteLine($"100k: add {add:0} ms, newest {tNewest:0.0} ms, top 5 by cost {tTop:0.0} ms, page 1000 by duration {tDeep:0.0} ms, " +
            $"filtered {tFiltered:0.0} ms, daily summary {tDaily:0.0} ms, hourly {tHourly:0.0} ms");
        Assert.True(add < 2000, $"adding took {add} ms");
        Assert.True(tNewest < 20, $"newest page took {tNewest} ms");
        Assert.True(tTop < 100, $"top 5 took {tTop} ms");
        Assert.True(tDeep < 300, $"a deep page took {tDeep} ms");
        Assert.True(tFiltered < 200, $"a filtered query took {tFiltered} ms");
        Assert.True(tDaily < 300, $"the daily summary took {tDaily} ms");
        Assert.True(tHourly < 400, $"the hourly summary took {tHourly} ms");
    }
}
