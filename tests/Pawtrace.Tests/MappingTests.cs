using BlaizioNw.Ui;
using static Pawtrace.Tests.Samples;

namespace Pawtrace.Tests;

public class MappingTests
{
    [Fact]
    public void Every_kind_maps_to_its_node()
    {
        var map = AgentFlowState.Map(Support(), FullRun().Steps);

        Assert.Equal(FlowIds.Guardrail("PII filter"), map["g1"]);
        Assert.Equal(FlowIds.Guardrail("Prompt-injection check"), map["g2"]);
        Assert.Equal(FlowIds.Agent, map["m1"]);
        Assert.Equal(FlowIds.Tool("lookup_customer"), map["t1"]);
        Assert.Equal(FlowIds.SubAgent("Billing specialist"), map["a1"]);
        Assert.Equal(FlowIds.Tool("issue_refund"), map["ap"]);
        Assert.Equal(FlowIds.Tool("issue_refund"), map["t3"]);
        Assert.Equal(FlowIds.Guardrail("Policy and tone check"), map["g3"]);
    }

    [Fact]
    public void Steps_under_a_sub_agent_map_inside_it()
    {
        var map = AgentFlowState.Map(Support(), FullRun().Steps);

        Assert.Equal(FlowIds.SubAgentTool("Billing specialist", "get_invoice"), map["s1"]);
        Assert.Equal(FlowIds.SubAgent("Billing specialist"), map["s2"]);
        Assert.Equal(FlowIds.SubAgentTool("Billing specialist", "calculate_refund"), map["s3"]);

        var state = AgentFlowState.Compute(Support(), FullRun());
        var billing = state.Node(FlowIds.SubAgent("Billing specialist"));
        Assert.Equal(1, billing.CallCount);
        Assert.Equal(4, billing.Calls.Count);
        Assert.Equal(3, billing.Calls.Count(c => c.Role == FlowCallRole.Child));
        Assert.Equal(1, state.Node(FlowIds.SubAgentTool("Billing specialist", "get_invoice")).CallCount);
    }

    [Fact]
    public void Steps_matching_nothing_go_to_Other_and_are_kept()
    {
        var run = new FlowRun(T0,
        [
            Step("x1", ChatRunStepKind.Tool, "delete_everything", 0, 1),
            Step("x2", ChatRunStepKind.Custom, "Cache warmup", 1, 2),
            Step("x3", ChatRunStepKind.Agent, "Unknown helper", 2, 3),
        ], At(3));

        var state = AgentFlowState.Compute(Support(), run);

        Assert.All(run.Steps, s => Assert.Equal(FlowIds.Other, state.NodeOf(s.Id)));
        Assert.True(state.HasOther);
        Assert.Equal(3, state.Node(FlowIds.Other).CallCount);
        Assert.Equal(3, state.VisibleSteps.Count);
    }

    [Fact]
    public void A_waiting_approval_finds_its_tool_by_name_or_as_the_only_gate()
    {
        var named = new FlowRun(T0, [Step("ap", ChatRunStepKind.Approval, "Run issue refund?", 0)]);
        Assert.Equal(FlowIds.Tool("issue_refund"), AgentFlowState.Map(Support(), named.Steps)["ap"]);

        var vague = new FlowRun(T0, [Step("ap", ChatRunStepKind.Approval, "May I go on?", 0)]);
        Assert.Equal(FlowIds.Tool("issue_refund"), AgentFlowState.Map(Support(), vague.Steps)["ap"]);
    }

    [Fact]
    public void An_approval_no_tool_claims_gets_the_generic_node()
    {
        var blueprint = new AgentBlueprint("Plain") { Tools = [new AgentTool("search")] };
        var run = new FlowRun(T0, [Step("ap", ChatRunStepKind.Approval, "Proceed?", 0, 1)], At(1));

        var state = AgentFlowState.Compute(blueprint, run);

        Assert.Equal(FlowIds.Approval, state.NodeOf("ap"));
        Assert.True(state.HasGenericApproval);
    }

    [Fact]
    public void Guardrails_pass_or_block()
    {
        var run = new FlowRun(T0,
        [
            Step("g1", ChatRunStepKind.Custom, "PII filter", 0, 0.2),
            Step("g2", ChatRunStepKind.Custom, "Prompt-injection check", 0.2, 0.5, ChatRunStepStatus.Error, output: "Hidden instructions found"),
        ], At(0.7), FirstTextAt: At(0.6));

        var state = AgentFlowState.Compute(Support(), run);

        Assert.Equal(FlowState.Done, state.Node(FlowIds.Guardrail("PII filter")).State);
        Assert.Equal("passed", state.Node(FlowIds.Guardrail("PII filter")).LastResult);
        Assert.Equal(FlowState.Error, state.Node(FlowIds.Guardrail("Prompt-injection check")).State);
        Assert.Equal("blocked: Hidden instructions found", state.Node(FlowIds.Guardrail("Prompt-injection check")).LastResult);
        Assert.Equal("Blocked by Prompt-injection check in 700 ms", state.Status);
        Assert.Equal(FlowState.Idle, state.Node(FlowIds.Tool("query_orders")).State);
        Assert.Equal(FlowState.Idle, state.Node(FlowIds.Agent).State);
    }

    [Fact]
    public void A_failed_tool_stays_failed_while_the_agent_recovers()
    {
        var run = new FlowRun(T0,
        [
            Step("t1", ChatRunStepKind.Tool, "track_shipment", 0, 1, ChatRunStepStatus.Error, output: "Carrier API timed out"),
            Step("t2", ChatRunStepKind.Tool, "query_orders", 1, 2, output: "ok"),
        ], At(2.5));

        var state = AgentFlowState.Compute(Support(), run);

        Assert.Equal(FlowState.Error, state.Node(FlowIds.Tool("track_shipment")).State);
        Assert.Equal("Carrier API timed out", state.Node(FlowIds.Tool("track_shipment")).LastResult);
        Assert.Equal(FlowState.Done, state.Node(FlowIds.Tool("query_orders")).State);
        Assert.Equal("Done in 2.5 s", state.Status);
    }

    [Fact]
    public void Counts_durations_tokens_and_last_results()
    {
        var state = AgentFlowState.Compute(Support(), FullRun());

        var agent = state.Node(FlowIds.Agent);
        Assert.Equal(2, agent.CallCount);
        Assert.Equal(2100, agent.InputTokens);
        Assert.Equal(200, agent.OutputTokens);
        Assert.Equal(TimeSpan.FromSeconds(1.0), agent.TotalDuration);
        Assert.Equal("2 orders", state.Node(FlowIds.Tool("query_orders")).LastResult);
        Assert.Equal(FlowState.Done, state.Node(FlowIds.Reply).State);
        Assert.Equal(FlowState.Done, state.Node(FlowIds.Input).State);
        Assert.Equal("Done in 5.6 s", state.Status);
    }

    [Fact]
    public async Task A_run_from_a_real_session_maps_too()
    {
        async IAsyncEnumerable<ChatUpdate> Respond(ChatRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            yield return ChatUpdate.StepStarted("g1", ChatRunStepKind.Custom, "PII filter");
            yield return ChatUpdate.StepEnded("g1", "clean");
            yield return ChatUpdate.ToolStarted("c1", "query_orders", "{}");
            await Task.Yield();
            yield return ChatUpdate.ToolEnded("c1", "[]");
            yield return "No orders.";
        }

        var session = new ChatSession(Respond);
        await session.SendAsync("Where is my order?");
        var run = FlowRun.From(session.Messages.Peek()[1].Run!);

        var state = AgentFlowState.Compute(Support(), run);

        Assert.Equal(FlowIds.Guardrail("PII filter"), state.NodeOf("g1"));
        Assert.Equal(FlowState.Done, state.Node(FlowIds.Tool("query_orders")).State);
        Assert.True(state.Finished);
    }
}
