using BlaizioNw.Ui;
using static Pawtrace.Tests.Samples;

namespace Pawtrace.Tests;

public class ReplayTests
{
    [Fact]
    public void Before_a_step_starts_its_node_is_idle()
    {
        var state = AgentFlowState.Compute(Support(), FullRun(), asOf: At(1.0));

        Assert.Equal(FlowState.Idle, state.Node(FlowIds.Tool("query_orders")).State);
        Assert.Equal(0, state.Node(FlowIds.Tool("query_orders")).CallCount);
        Assert.Equal(FlowState.Active, state.Node(FlowIds.Agent).State);
        Assert.Equal(FlowIds.Agent, state.ActiveNodeId);
        Assert.Equal("Thinking", state.Status);
        Assert.Equal(3, state.VisibleSteps.Count);
    }

    [Fact]
    public void A_step_running_at_the_moment_is_active_with_its_duration_so_far()
    {
        var state = AgentFlowState.Compute(Support(), FullRun(), asOf: At(1.9));

        var orders = state.Node(FlowIds.Tool("query_orders"));
        Assert.Equal(FlowState.Active, orders.State);
        Assert.Equal(1, orders.CallCount);
        Assert.Equal(300, orders.TotalDuration.TotalMilliseconds, 3);
        Assert.Null(orders.LastResult);
        Assert.Equal("Calling query_orders", state.Status);
        Assert.Equal(FlowState.Done, state.Node(FlowIds.Tool("lookup_customer")).State);
    }

    [Fact]
    public void Waiting_for_an_approval_is_said_and_shown_on_the_tool()
    {
        var state = AgentFlowState.Compute(Support(), FullRun(), asOf: At(3.8));

        Assert.Equal("Waiting for approval", state.Status);
        Assert.Equal(FlowState.Active, state.Node(FlowIds.Tool("issue_refund")).State);
        Assert.Equal(0, state.Node(FlowIds.Tool("issue_refund")).CallCount);
        Assert.Equal(FlowIds.Tool("issue_refund"), state.ActiveNodeId);
    }

    [Fact]
    public void Inside_a_hand_off_the_sub_agent_is_active_and_says_so()
    {
        var state = AgentFlowState.Compute(Support(), FullRun(), asOf: At(2.5));

        Assert.Equal(FlowIds.SubAgent("Billing specialist"), state.ActiveNodeId);
        Assert.Equal("Billing specialist: calling get_invoice", state.Status);
        Assert.Equal(FlowState.Active, state.Node(FlowIds.SubAgentTool("Billing specialist", "get_invoice")).State);
        Assert.Equal(FlowState.Idle, state.Node(FlowIds.SubAgentTool("Billing specialist", "calculate_refund")).State);
    }

    [Fact]
    public void Output_checks_are_named_and_the_reply_streams_last()
    {
        var run = FullRun();
        Assert.Equal("Checking output: Policy and tone check", AgentFlowState.Compute(Support(), run, asOf: At(5.3)).Status);

        var writing = AgentFlowState.Compute(Support(), run, asOf: At(5.5));
        Assert.Equal("Writing the reply", writing.Status);
        Assert.Equal(FlowState.Active, writing.Node(FlowIds.Reply).State);
        Assert.False(writing.Finished);
    }

    [Fact]
    public void A_live_run_uses_now()
    {
        var live = FullRun(ended: false) with { Steps = FullRun().Steps.Take(4).Select(s => s.Id == "t1" ? s with { EndedAt = null, Status = ChatRunStepStatus.Running } : s).ToArray() };

        var state = AgentFlowState.Compute(Support(), live, now: At(1.4));

        Assert.False(state.Finished);
        Assert.Equal("Calling lookup_customer", state.Status);
        Assert.Equal(200, state.Node(FlowIds.Tool("lookup_customer")).TotalDuration.TotalMilliseconds, 3);
    }

    [Fact]
    public void No_run_is_the_blueprint_alone()
    {
        var state = AgentFlowState.Compute(Support(), null);

        Assert.Null(state.Run);
        Assert.Equal(FlowState.Idle, state.Node(FlowIds.Agent).State);
        Assert.Null(state.ActiveNodeId);
        Assert.Equal("Blueprint: no run yet", state.Status);
    }

    [Fact]
    public void Durations_read_well()
    {
        Assert.Equal("380 ms", FlowText.Duration(TimeSpan.FromMilliseconds(380)));
        Assert.Equal("4.6 s", FlowText.Duration(TimeSpan.FromMilliseconds(4600)));
        Assert.Equal("1 min 3 s", FlowText.Duration(TimeSpan.FromSeconds(63)));
        Assert.Equal("1.2k", FlowText.Count(1240));
    }
}
