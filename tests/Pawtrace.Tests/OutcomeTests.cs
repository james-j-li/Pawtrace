using System.Runtime.CompilerServices;
using BlaizioNw.Ui;
using static Pawtrace.Tests.Samples;

namespace Pawtrace.Tests;

/// <summary>How a run ended beyond done or failed: stopped by the person, or an approval rejected.</summary>
public class OutcomeTests
{
    [Fact]
    public void A_stopped_run_says_stopped_and_its_running_steps_are_cut_short_not_failed()
    {
        var run = new FlowRun(T0,
        [
            Step("g1", ChatRunStepKind.Custom, "PII filter", 0, 0.3),
            Step("m1", ChatRunStepKind.Model, "demo-model", 0.3, 0.9),
            Step("t1", ChatRunStepKind.Tool, "lookup_customer", 0.9, 1.6, ChatRunStepStatus.Error) with { Outcome = FlowStepOutcome.Stopped },
        ], At(1.6), Stopped: true);

        var state = AgentFlowState.Compute(Support(), run);

        Assert.Equal("Stopped after 1.6 s", state.Status);
        Assert.Equal("stopped", state.Tone);
        Assert.True(state.Stopped);
        Assert.Equal(FlowState.Stopped, state.Node(FlowIds.Tool("lookup_customer")).State);
        Assert.Equal(FlowState.Stopped, state.Node(FlowIds.Reply).State);
        Assert.Equal(FlowState.Done, state.Node(FlowIds.Guardrail("PII filter")).State);
        Assert.Equal(FlowState.Done, state.Node(FlowIds.Agent).State);
    }

    [Fact]
    public async Task Stop_on_a_real_session_is_read_as_stopped()
    {
        var gate = new TaskCompletionSource();
        async IAsyncEnumerable<ChatUpdate> Respond(ChatRequest request, [EnumeratorCancellation] CancellationToken ct)
        {
            yield return ChatUpdate.StepStarted("m1", ChatRunStepKind.Model, "demo-model");
            yield return ChatUpdate.StepEnded("m1", "Look it up.");
            yield return ChatUpdate.ToolStarted("c1", "lookup_customer", "{}");
            gate.SetResult();
            await Task.Delay(Timeout.Infinite, ct);
            yield return "never";
        }

        var session = new ChatSession(Respond);
        var sending = session.SendAsync("Refund?");
        await gate.Task;
        session.Stop();
        await sending;
        var reply = session.Messages.Peek()[1];

        // From the reply's state, and from the run alone (how Stop leaves the running steps).
        foreach (var run in new[] { FlowRun.From(reply.Run!, stopped: reply.State.Peek() == ChatMessageState.Stopped), FlowRun.From(reply.Run!) })
        {
            Assert.True(run.Stopped);
            Assert.Equal(FlowStepOutcome.Stopped, run.Find("c1")!.Outcome);
            Assert.Equal(FlowStepOutcome.Ran, run.Find("m1")!.Outcome);
            var state = AgentFlowState.Compute(Support(), run);
            Assert.StartsWith("Stopped after ", state.Status);
            Assert.Equal(FlowState.Stopped, state.Node(FlowIds.Tool("lookup_customer")).State);
            Assert.NotEqual(FlowState.Done, state.Node(FlowIds.Reply).State);
        }
    }

    [Fact]
    public void A_failed_run_is_not_read_as_stopped()
    {
        var run = new FlowRun(T0, [Step("t1", ChatRunStepKind.Tool, "lookup_customer", 0, 1, ChatRunStepStatus.Error)], At(1), Error: "Server error");

        var state = AgentFlowState.Compute(Support(), run);

        Assert.Equal("error", state.Tone);
        Assert.Equal(FlowState.Error, state.Node(FlowIds.Tool("lookup_customer")).State);
        Assert.Equal(FlowState.Error, state.Node(FlowIds.Reply).State);
    }

    [Fact]
    public void A_rejected_approval_shows_its_tool_as_rejected_and_not_run()
    {
        var run = new FlowRun(T0,
        [
            Step("m1", ChatRunStepKind.Model, "demo-model", 0, 0.5),
            Step("ap", ChatRunStepKind.Approval, "Refund $42.00?", 0.5, 2, input: "Order #1042 · issue_refund", output: "Rejected") with { Outcome = FlowStepOutcome.Rejected },
            Step("m2", ChatRunStepKind.Model, "demo-model", 2, 2.4),
        ], At(2.6), FirstTextAt: At(2.4));

        var state = AgentFlowState.Compute(Support(), run);

        var tool = state.Node(FlowIds.Tool("issue_refund"));
        Assert.Equal(FlowState.Rejected, tool.State);
        Assert.Equal(0, tool.CallCount);
        Assert.Equal("rejected: not run", tool.LastResult);
        Assert.Equal([FlowIds.Tool("issue_refund")], state.RejectedNodes);
        Assert.Equal(FlowState.Done, state.Node(FlowIds.Reply).State);
        Assert.Equal("Done in 2.6 s", state.Status);
    }

    [Fact]
    public async Task Reject_on_a_real_session_is_read_as_rejected()
    {
        async IAsyncEnumerable<ChatUpdate> Respond(ChatRequest request, [EnumeratorCancellation] CancellationToken ct)
        {
            yield return ChatUpdate.ApprovalAsked("ap", "Refund $42.00?", "issue_refund");
            var approved = await request.WaitForApprovalAsync("ap", ct);
            yield return approved ? "Refunded." : "Not refunded.";
        }

        var session = new ChatSession(Respond);
        var sending = session.SendAsync("Refund?");
        Assert.True(session.Reject("ap"));
        await sending;

        var run = FlowRun.From(session.Messages.Peek()[1].Run!);

        Assert.False(run.Stopped);
        Assert.Equal(FlowStepOutcome.Rejected, run.Find("ap")!.Outcome);
        Assert.Equal(FlowState.Rejected, AgentFlowState.Compute(Support(), run).Node(FlowIds.Tool("issue_refund")).State);
    }

    [Fact]
    public void A_rejected_approval_does_not_claim_a_later_call_of_the_tool()
    {
        // Rejected first, then asked again and approved: the call belongs to the second approval.
        var run = new FlowRun(T0,
        [
            Step("ap1", ChatRunStepKind.Approval, "May I?", 0, 1, output: "Rejected") with { Outcome = FlowStepOutcome.Rejected },
            Step("ap2", ChatRunStepKind.Approval, "May I now?", 1, 2, output: "Approved"),
            Step("t1", ChatRunStepKind.Tool, "issue_refund", 2, 2.5),
        ], At(3));

        var map = AgentFlowState.Map(Support(), run.Steps);
        var state = AgentFlowState.Compute(Support(), run);

        Assert.Equal(FlowIds.Tool("issue_refund"), map["ap1"]);
        Assert.Equal(FlowIds.Tool("issue_refund"), map["ap2"]);
        Assert.Equal(FlowState.Done, state.Node(FlowIds.Tool("issue_refund")).State);
        Assert.Equal(1, state.Node(FlowIds.Tool("issue_refund")).CallCount);
    }

    [Fact]
    public void A_run_with_no_steps_finishes_cleanly()
    {
        var run = new FlowRun(T0, [], At(0.4), FirstTextAt: At(0.2));

        var state = AgentFlowState.Compute(Support(), run);

        Assert.Equal("Done in 400 ms", state.Status);
        Assert.Empty(state.VisibleSteps);
        Assert.Equal(FlowState.Done, state.Node(FlowIds.Agent).State);
        Assert.Equal(FlowState.Done, state.Node(FlowIds.Reply).State);

        var instant = AgentFlowState.Compute(Support(), new FlowRun(T0, [], T0));
        Assert.Equal("Done in 0 ms", instant.Status);
    }

    [Fact]
    public void Huge_outputs_are_clipped_for_display_with_a_note()
    {
        var text = new string('x', PtFormat.MaxShown + 5000);

        var clipped = PtFormat.Clip(text)!;

        Assert.True(clipped.Length < text.Length);
        Assert.EndsWith("5,000 more characters not shown", clipped);
        Assert.Equal("short", PtFormat.Clip("short"));
        Assert.Equal("first", FlowText.FirstLine("first\n" + text));
    }
}
