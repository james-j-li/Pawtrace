using System.Net;
using System.Text;
using BlaizioNw.Ui;

namespace Pawtrace.AgUi.Tests;

/// <summary>The server-sent-events reader and the event mapping, against canned streams.</summary>
public class ResponderTests
{
    // A fake AG-UI server: one canned stream per request, and the request bodies it got.
    internal sealed class FakeServer(params string[] legs) : HttpMessageHandler
    {
        public List<string> Bodies { get; } = [];

        public List<HttpRequestMessage> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            Bodies.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct));
            var events = legs[Math.Min(Bodies.Count, legs.Length) - 1];
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(events, Encoding.UTF8, "text/event-stream") };
        }
    }

    internal static string Sse(params string[] json) => string.Concat(json.Select(j => "data: " + j + "\n\n"));

    private static async Task<List<string>> Read(string text, int chunk)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        using var stream = new ChunkedStream(bytes, chunk);
        var list = new List<string>();
        await foreach (var e in SseReader.ReadAsync(stream, CancellationToken.None))
        {
            list.Add(e);
        }

        return list;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(4096)]
    public async Task The_reader_handles_comments_line_ends_multi_line_data_and_chunk_boundaries(int chunk)
    {
        var text = "﻿: keepalive\r\n\r\nevent: message\nid: 1\ndata: {\"a\":\r\ndata:  \"é\"}\n\ndata:x\rretry: 5\r\rdata: tail";
        Assert.Equal(["{\"a\":\n \"é\"}", "x", "tail"], await Read(text, chunk));
    }

    [Fact]
    public async Task Unknown_events_and_fields_are_ignored_and_text_tools_reasoning_and_steps_map()
    {
        var server = new FakeServer(Sse(
            """{"type":"RUN_STARTED","threadId":"t","runId":"r1","protocolVersion":"1.0","future":{"x":1}}""",
            """{"type":"SOMETHING_NEW","payload":[1,2]}""",
            "not json",
            """{"type":"REASONING_MESSAGE_CONTENT","messageId":"rm","delta":"Look it up."}""",
            """{"type":"THINKING_TEXT_MESSAGE_CONTENT","delta":" Then answer."}""",
            """{"type":"STEP_STARTED","stepName":"plan"}""",
            """{"type":"TOOL_CALL_START","toolCallId":"c1","toolCallName":"lookup_customer","parentMessageId":"m0"}""",
            """{"type":"TOOL_CALL_ARGS","toolCallId":"c1","delta":"{\"account_id\":"}""",
            """{"type":"TOOL_CALL_ARGS","toolCallId":"c1","delta":"\"a1\"}"}""",
            """{"type":"TOOL_CALL_END","toolCallId":"c1"}""",
            """{"type":"TOOL_CALL_RESULT","messageId":"c1","toolCallId":"c1","content":"\"{\\\"customer_id\\\":\\\"cus_1\\\"}\"","rawEvent":{"big":true}}""",
            """{"type":"TOOL_CALL_START","toolCallId":"c2","toolCallName":"track_shipment"}""",
            """{"type":"TOOL_CALL_RESULT","toolCallId":"c2","content":"Error: Function failed."}""",
            """{"type":"STEP_FINISHED","stepName":"plan"}""",
            """{"type":"TEXT_MESSAGE_START","messageId":"m1","role":"assistant"}""",
            """{"type":"TEXT_MESSAGE_CONTENT","messageId":"m1","delta":"Hello "}""",
            """{"type":"TEXT_MESSAGE_CHUNK","messageId":"m1","delta":"there."}""",
            """{"type":"TEXT_MESSAGE_END","messageId":"m1"}""",
            """{"type":"RUN_FINISHED","threadId":"t","runId":"r1","outcome":{"type":"success"},"usage":[{"model":"m","inputTokens":10,"outputTokens":4,"cachedInputTokens":2}]}"""));

        var session = new ChatSession(AgUiResponder.Create(new HttpClient(server), "https://agent.example/agent"));
        await session.SendAsync("Hi");

        var reply = session.Messages.Peek()[1];
        Assert.Equal(ChatMessageState.Done, reply.State.Peek());
        Assert.Equal("Hello there.", reply.Content);
        Assert.Equal("Look it up. Then answer.", reply.Thinking.Peek());
        var tools = reply.Parts.Peek().OfType<ToolCallPart>().ToList();
        Assert.Equal(["lookup_customer", "track_shipment"], tools.Select(t => t.Name));
        Assert.Equal("{\"account_id\":\"a1\"}", tools[0].Arguments.Peek());
        Assert.Equal("{\"customer_id\":\"cus_1\"}", tools[0].Result.Peek());
        Assert.Equal(ToolCallStatus.Done, tools[0].Status.Peek());
        Assert.Equal(ToolCallStatus.Error, tools[1].Status.Peek());
        var run = reply.Run!;
        Assert.Contains(run.Steps, s => s.Kind == ChatRunStepKind.Custom && s.Name == "plan" && s.Status == ChatRunStepStatus.Done);
        Assert.Equal(10, run.InputTokens);
        Assert.Equal(4, run.OutputTokens);
        Assert.Equal("m", run.Model);
    }

    [Fact]
    public async Task Pawtrace_usage_replaces_the_run_totals_and_guardrails_become_custom_steps()
    {
        var server = new FakeServer(Sse(
            """{"type":"CUSTOM","name":"pawtrace.guardrail","value":{"id":"g1","name":"PII filter","stage":"input","phase":"start","detail":"Hi"}}""",
            """{"type":"CUSTOM","name":"pawtrace.guardrail","value":{"id":"g1","name":"PII filter","stage":"input","phase":"end","passed":true,"detail":"Nothing to mask."}}""",
            """{"type":"CUSTOM","name":"pawtrace.guardrail","value":{"id":"g2","name":"Prompt-injection check","stage":"input","phase":"end","passed":false,"detail":"Blocked"}}""",
            """{"type":"CUSTOM","name":"pawtrace.usage","value":{"model":"gpt","inputTokens":100,"outputTokens":7}}""",
            """{"type":"CUSTOM","name":"pawtrace.usage","value":{"model":"gpt","inputTokens":"50","outputTokens":3,"cachedInputTokens":20}}""",
            """{"type":"CUSTOM","name":"other.event","value":{"n":1}}""",
            """{"type":"CUSTOM","name":"pawtrace.usage","value":"not an object"}""",
            """{"type":"RUN_FINISHED","threadId":"t","runId":"r","usage":[{"model":"gpt","inputTokens":150,"outputTokens":10}]}"""));

        var seen = new List<string>();
        var options = new AgUiOptions { CustomEvent = (name, value) => { seen.Add(name + "=" + value); return []; } };
        var session = new ChatSession(AgUiResponder.Create(new HttpClient(server), "https://agent.example/agent", options));
        await session.SendAsync("Hi");

        var run = session.Messages.Peek()[1].Run!;
        Assert.Equal(150, run.InputTokens);
        Assert.Equal(10, run.OutputTokens);
        Assert.Equal(20, run.CachedInputTokens);
        var models = run.Steps.Where(s => s.Kind == ChatRunStepKind.Model).ToList();
        Assert.Equal(2, models.Count);
        Assert.All(models, m => Assert.Equal((ChatRunStepStatus.Done, "gpt"), (m.Status, m.Name)));
        Assert.Equal((100L, 7L), (models[0].InputTokens, models[0].OutputTokens));
        var pii = Assert.Single(run.Steps, s => s.Name == "PII filter");
        Assert.Equal((ChatRunStepKind.Custom, ChatRunStepStatus.Done, "Hi", "Nothing to mask."), (pii.Kind, pii.Status, pii.Input, pii.Output));
        Assert.Equal(ChatRunStepStatus.Error, Assert.Single(run.Steps, s => s.Name == "Prompt-injection check").Status);
        Assert.Equal(["other.event={\"n\":1}"], seen);
    }

    [Fact]
    public async Task Sub_agent_events_nest_their_steps()
    {
        var server = new FakeServer(Sse(
            """{"type":"SUBAGENT_STARTED","subagentRunId":"s1","name":"Billing specialist","parentToolCallId":"c0"}""",
            """{"type":"TOOL_CALL_START","subagentRunId":"s1","toolCallId":"b1","toolCallName":"get_invoice"}""",
            """{"type":"TOOL_CALL_RESULT","subagentRunId":"s1","toolCallId":"b1","content":"INV-1"}""",
            """{"type":"TEXT_MESSAGE_CONTENT","subagentRunId":"s1","messageId":"x","delta":"inner text"}""",
            """{"type":"SUBAGENT_FINISHED","subagentRunId":"s1","outcome":{"type":"success"}}""",
            """{"type":"TEXT_MESSAGE_CONTENT","messageId":"m","delta":"Done."}""",
            """{"type":"RUN_FINISHED"}"""));

        var session = new ChatSession(AgUiResponder.Create(new HttpClient(server), "https://agent.example/agent"));
        await session.SendAsync("Hi");

        var reply = session.Messages.Peek()[1];
        Assert.Equal("Done.", reply.Content);
        var agent = Assert.Single(reply.Run!.Steps, s => s.Kind == ChatRunStepKind.Agent);
        Assert.Equal(("Billing specialist", ChatRunStepStatus.Done), (agent.Name, agent.Status));
        Assert.Equal("s1", Assert.Single(reply.Run.Steps, s => s.Name == "get_invoice").ParentId);
    }

    [Fact]
    public async Task An_approval_resumes_the_run_with_the_answer_and_the_tool_call()
    {
        var server = new FakeServer(
            ": keepalive\n\n" + Sse(
                """{"type":"RUN_STARTED","threadId":"t","runId":"r1"}""",
                """{"type":"TOOL_CALL_START","toolCallId":"c1","toolCallName":"lookup_customer"}""",
                """{"type":"TOOL_CALL_ARGS","toolCallId":"c1","delta":"{}"}""",
                """{"type":"TOOL_CALL_RESULT","toolCallId":"c1","content":"\"cus_1\""}""",
                """{"type":"TOOL_CALL_START","toolCallId":"c2","toolCallName":"issue_refund"}""",
                """{"type":"TOOL_CALL_ARGS","toolCallId":"c2","delta":"{\"order_id\":\"1042\"}"}""",
                """{"type":"TOOL_CALL_END","toolCallId":"c2"}""",
                """{"type":"RUN_FINISHED","threadId":"t","runId":"r1","outcome":{"type":"interrupt","interrupts":[{"id":"ficc_c2","reason":"tool_call","message":"Approval required for tool call: issue_refund","toolCallId":"c2"}]}}"""),
            Sse(
                """{"type":"TOOL_CALL_START","toolCallId":"c2","toolCallName":"issue_refund"}""",
                """{"type":"TOOL_CALL_ARGS","toolCallId":"c2","delta":"{\"order_id\":\"1042\"}"}""",
                """{"type":"TOOL_CALL_END","toolCallId":"c2"}""",
                """{"type":"TOOL_CALL_RESULT","toolCallId":"c2","content":"\"refunded\""}""",
                """{"type":"TEXT_MESSAGE_CONTENT","messageId":"m2","delta":"Refunded."}""",
                """{"type":"RUN_FINISHED","threadId":"t","runId":"r2"}"""));

        var blueprint = new AgentBlueprint("Support agent") { Tools = [new AgentTool("lookup_customer"), new AgentTool("issue_refund") { RequiresApproval = true }] };
        var session = new ChatSession(AgUiResponder.Create(new HttpClient(server), "https://agent.example/agent", new AgUiOptions { Blueprint = blueprint }));
        var sending = session.SendAsync("Refund order 1042");
        for (var i = 0; i < 200; i++)
        {
            if (session.Messages.Peek().Count > 1 && session.Messages.Peek()[1].Parts.Peek().OfType<ApprovalPart>().Any())
            {
                // While the approval waits, the tool that asks first is not shown as running.
                Assert.DoesNotContain(session.Messages.Peek()[1].Parts.Peek().OfType<ToolCallPart>(), t => t.Name == "issue_refund");
                Assert.True(session.Approve("ficc_c2"));
                break;
            }

            await Task.Delay(10);
        }

        await sending;

        var reply = session.Messages.Peek()[1];
        Assert.Equal("Refunded.", reply.Content);
        Assert.Equal("Approval required for tool call: issue_refund", reply.Parts.Peek().OfType<ApprovalPart>().Single().Title);
        var refund = reply.Parts.Peek().OfType<ToolCallPart>().Single(t => t.Name == "issue_refund");
        Assert.Equal(("{\"order_id\":\"1042\"}", "refunded", ToolCallStatus.Done), (refund.Arguments.Peek(), refund.Result.Peek(), refund.Status.Peek()));
        Assert.Contains("\"messages\":[{\"id\":", server.Bodies[0]);
        Assert.Contains("\"resume\":[{\"interruptId\":\"ficc_c2\",\"status\":\"resolved\",\"payload\":{\"approved\":true,\"accepted\":true,\"toolCall\":{\"callId\":\"c2\",\"name\":\"issue_refund\",\"arguments\":{\"order_id\":\"1042\"}}}}]", server.Bodies[1]);
        Assert.Contains("\"parentRunId\":", server.Bodies[1]);

        // The resumed request carries the finished call and its result, not the one being answered.
        Assert.Contains("\"role\":\"tool\",\"content\":\"\\u0022cus_1\\u0022\",\"toolCallId\":\"c1\"", server.Bodies[1]);
        Assert.DoesNotContain("\"id\":\"c2\"", server.Bodies[1]);
    }

    [Fact]
    public async Task A_run_error_fails_the_reply_and_an_error_status_says_what_to_check()
    {
        var server = new FakeServer(Sse("""{"type":"RUN_ERROR","message":"Model unavailable","code":"x"}"""));
        var session = new ChatSession(AgUiResponder.Create(new HttpClient(server), "https://agent.example/agent"));
        await session.SendAsync("Hi");
        Assert.Equal("Model unavailable", session.Messages.Peek()[1].Error.Peek());

        var missing = new ChatSession(AgUiResponder.Create(new HttpClient(new Status(HttpStatusCode.NotFound)), "https://agent.example/agent"));
        await missing.SendAsync("Hi");
        Assert.Equal("The agent at https://agent.example/agent answered 404 Not Found. Check the address and the server's log.", missing.Messages.Peek()[1].Error.Peek());

        var down = new ChatSession(AgUiResponder.Create(new HttpClient(new Unreachable()), "http://localhost:1/agent"));
        await down.SendAsync("Hi");
        Assert.StartsWith("Can't reach the agent at http://localhost:1/agent. Check that the server is running", down.Messages.Peek()[1].Error.Peek());
    }

    [Fact]
    public async Task Frontend_view_tools_are_declared_drawn_answered_in_a_second_leg_and_a_bad_spec_shows_an_error_card()
    {
        var chartArgs = """{"title":"Revenue","dataset":"orders","x":"day","y":"revenue","kind":"bar"}""".Replace("\"", "\\\"");
        var badArgs = """{"title":"Oops","dataset":"orders","x":"day","y":"profit"}""".Replace("\"", "\\\"");
        var server = new FakeServer(
            Sse(
                """{"type":"RUN_STARTED","threadId":"t","runId":"r1"}""",
                """{"type":"TOOL_CALL_START","toolCallId":"v1","toolCallName":"show_chart"}""",
                $$"""{"type":"TOOL_CALL_ARGS","toolCallId":"v1","delta":"{{chartArgs}}"}""",
                """{"type":"TOOL_CALL_END","toolCallId":"v1"}""",
                """{"type":"TOOL_CALL_START","toolCallId":"v2","toolCallName":"show_chart"}""",
                $$"""{"type":"TOOL_CALL_ARGS","toolCallId":"v2","delta":"{{badArgs}}"}""",
                """{"type":"TOOL_CALL_END","toolCallId":"v2"}""",
                """{"type":"RUN_FINISHED","threadId":"t","runId":"r1"}"""),
            Sse(
                """{"type":"TEXT_MESSAGE_CONTENT","messageId":"m","delta":"Here it is."}""",
                """{"type":"RUN_FINISHED","threadId":"t","runId":"r2"}"""));
        var source = new Pawtrace.Data.InMemoryChatDataSource();
        source.Add(new Pawtrace.Data.ChatDataset("orders", [
            Pawtrace.Data.ChatColumn.Date("day", [0d, 86_400_000d]),
            Pawtrace.Data.ChatColumn.Number("revenue", [1d, 2d]),
        ]));
        var options = new AgUiOptions { ViewTools = Pawtrace.Views.PawtraceViewTools.Default, DataSource = source, DeclareViewTools = true };
        var session = new ChatSession(AgUiResponder.Create(new HttpClient(server), "https://agent.example/agent", options));

        await session.SendAsync("Chart it");

        var reply = session.Messages.Peek()[1];
        Assert.Equal(ChatMessageState.Done, reply.State.Peek());
        Assert.Equal("Here it is.", reply.Content);
        var views = reply.Parts.Peek().OfType<ViewPart>().ToList();
        Assert.Equal(["chart", "view-error"], views.Select(v => v.ViewKind));
        var error = Assert.IsType<Pawtrace.Views.ViewErrorSpec>(views[1].Spec);
        Assert.Contains(error.Problems, p => p.Contains("\"profit\""));
        Assert.Empty(reply.Parts.Peek().OfType<ToolCallPart>());
        Assert.Equal(2, server.Bodies.Count);
        Assert.Contains("\"name\":\"show_chart\"", server.Bodies[0]);
        Assert.Contains("\"toolCallId\":\"v1\"", server.Bodies[1]);
        Assert.Contains("Shown to the person", server.Bodies[1]);
        Assert.Contains("was not shown", server.Bodies[1]);
        var steps = reply.Run!.Steps.ToList();
        Assert.Equal([ChatRunStepStatus.Done, ChatRunStepStatus.Error], steps.Where(s => s.Name == "show_chart").Select(s => s.Status));
    }

    [Fact]
    public async Task Headers_and_the_access_token_are_sent_and_the_thread_is_kept_until_the_chat_starts_over()
    {
        var server = new FakeServer(Sse("""{"type":"TEXT_MESSAGE_CONTENT","messageId":"m","delta":"ok"}""", """{"type":"RUN_FINISHED"}"""));
        var options = new AgUiOptions { AccessToken = _ => new ValueTask<string?>("tok") };
        options.Headers["X-Tenant"] = "larkspur";
        var session = new ChatSession(AgUiResponder.Create(new HttpClient(server), "https://agent.example/agent", options));

        await session.SendAsync("One");
        var first = options.ThreadId;
        await session.SendAsync("Two");
        session.Clear();
        await session.SendAsync("Three");

        Assert.NotNull(first);
        Assert.Contains($"\"threadId\":\"{first}\"", server.Bodies[0]);
        Assert.Contains($"\"threadId\":\"{first}\"", server.Bodies[1]);
        Assert.DoesNotContain($"\"threadId\":\"{first}\"", server.Bodies[2]);
        Assert.Contains("\"content\":\"One\"", server.Bodies[1]);
        Assert.Equal("Bearer tok", server.Requests[0].Headers.Authorization!.ToString());
        Assert.Equal("larkspur", server.Requests[0].Headers.GetValues("X-Tenant").Single());
    }

    private sealed class Status(HttpStatusCode code) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(code));
    }

    private sealed class Unreachable : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            throw new HttpRequestException("Connection refused");
    }

    // Hands the bytes out a few at a time, as a network stream does.
    private sealed class ChunkedStream(byte[] bytes, int chunk) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) =>
            base.ReadAsync(buffer[..Math.Min(chunk, buffer.Length)], ct);
    }
}
