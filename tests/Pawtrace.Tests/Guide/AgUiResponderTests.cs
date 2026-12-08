using System.Net;
using System.Text;
using BlaizioNw.Ui;
using Pawtrace.Guide;
using static Pawtrace.Tests.Samples;

namespace Pawtrace.Tests;

/// <summary>The guide's AG-UI responder against a fake server: text, tools, and an approval that resumes.</summary>
public class AgUiResponderTests
{
    private sealed class FakeServer(params string[] legs) : HttpMessageHandler
    {
        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Bodies.Add(await request.Content!.ReadAsStringAsync(ct));
            var events = legs[Bodies.Count - 1];
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(events, Encoding.UTF8, "text/event-stream") };
        }
    }

    private static string Sse(params string[] json) => string.Concat(json.Select(j => "data: " + j + "\n\n"));

    [Fact]
    public async Task Text_tools_and_an_approval_map_onto_the_flow()
    {
        var server = new FakeServer(
            ": keepalive\n\n" + Sse(
                """{"type":"RUN_STARTED","threadId":"t","runId":"r1"}""",
                """{"type":"TOOL_CALL_START","toolCallId":"c1","toolCallName":"lookup_customer"}""",
                """{"type":"TOOL_CALL_ARGS","toolCallId":"c1","delta":"{\"account_id\":\"a1\"}"}""",
                """{"type":"TOOL_CALL_END","toolCallId":"c1"}""",
                """{"type":"TOOL_CALL_RESULT","messageId":"m","toolCallId":"c1","content":"{\"customer_id\":\"cus_1\"}","role":"tool"}""",
                """{"type":"RUN_FINISHED","threadId":"t","runId":"r1","outcome":{"type":"interrupt","interrupts":[{"id":"ap1","reason":"tool_call","message":"Approve tool call issue_refund?","toolCallId":"c2","metadata":{"agent_framework":{"type":"function_approval_request","function_call":{"call_id":"c2","name":"issue_refund"}}}}]}}"""),
            Sse(
                """{"type":"TOOL_CALL_START","toolCallId":"c2","toolCallName":"issue_refund"}""",
                """{"type":"TOOL_CALL_RESULT","toolCallId":"c2","content":"refunded"}""",
                """{"type":"TEXT_MESSAGE_START","messageId":"m2","role":"assistant"}""",
                """{"type":"TEXT_MESSAGE_CONTENT","messageId":"m2","delta":"Refunded."}""",
                """{"type":"RUN_FINISHED","threadId":"t","runId":"r2"}"""));

        var session = new ChatSession(AgUiResponder.Create(new HttpClient(server), "https://agent.example/agent"));
        var sending = session.SendAsync("Refund order 1042");
        for (var i = 0; i < 100 && !session.Approve("ap1"); i++)
        {
            await Task.Delay(10);
        }

        await sending;

        var reply = session.Messages.Peek()[1];
        Assert.Equal("Refunded.", reply.Content);
        Assert.Contains("\"messages\":[{", server.Bodies[0]);
        Assert.Contains("\"resume\":[{\"interruptId\":\"ap1\",\"status\":\"resolved\",\"payload\":{\"accepted\":true}}]", server.Bodies[1]);

        var state = AgentFlowState.Compute(Support(), FlowRun.From(reply.Run!));
        Assert.Equal(FlowState.Done, state.Node(FlowIds.Tool("lookup_customer")).State);
        Assert.Equal(FlowIds.Tool("issue_refund"), state.NodeOf("ap1"));
        Assert.Equal(FlowState.Done, state.Node(FlowIds.Tool("issue_refund")).State);
    }

    [Fact]
    public async Task A_run_error_fails_the_reply()
    {
        var server = new FakeServer(Sse("""{"type":"RUN_ERROR","message":"Model unavailable"}"""));
        var session = new ChatSession(AgUiResponder.Create(new HttpClient(server), "https://agent.example/agent"));

        await session.SendAsync("Hi");

        Assert.Equal("Model unavailable", session.Messages.Peek()[1].Error.Peek());
    }
}
