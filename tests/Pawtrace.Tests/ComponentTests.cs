using System.Runtime.CompilerServices;
using BlaizioNw;
using BlaizioNw.Ui;
using NetWasm.UI;
using NetWasm.UI.Testing;
using static Pawtrace.Tests.Samples;

namespace Pawtrace.Tests;

[Collection("Renderer")]
public class ComponentTests
{
    private sealed class NoScripts : IBzScripts
    {
        public IBzScriptHandle Create(string module, string function, BzArgs args) => new Handle();

        public void Call(string module, string function, BzArgs args)
        {
        }

        private sealed class Handle : IBzScriptHandle
        {
            public void Invoke(string method, BzArgs? args = null)
            {
            }

            public void Dispose()
            {
            }
        }
    }

    private static TestRenderer Render(Component c) => TestRenderer.Render(c, new Services().Add<IBzScripts>(new NoScripts()));

    private static async IAsyncEnumerable<ChatUpdate> Agent(ChatRequest request, [EnumeratorCancellation] CancellationToken ct)
    {
        yield return ChatUpdate.StepStarted("g1", ChatRunStepKind.Custom, "PII filter", request.Prompt?.Content);
        yield return ChatUpdate.StepEnded("g1", "Nothing to mask.");
        yield return ChatUpdate.StepStarted("m1", ChatRunStepKind.Model, "demo-model");
        await Task.Yield();
        yield return ChatUpdate.StepEnded("m1", "Look the order up.", inputTokens: 900, outputTokens: 40);
        yield return ChatUpdate.ToolStarted("c1", "query_orders", "{\"order\": 1042}");
        yield return ChatUpdate.ToolEnded("c1", "{\"status\": \"delivered\"}");
        yield return "It was delivered.";
    }

    [Fact]
    public void The_blueprint_alone_renders_every_node_without_state()
    {
        using var r = Render(new PtAgentFlow { Blueprint = Support(), CanvasWidth = 1100 });

        Assert.Equal("blueprint", r.Find("[data-slot=agent-flow]").GetAttribute("data-state"));
        Assert.Equal("horizontal", r.Find("[data-slot=flow-canvas]").GetAttribute("data-layout"));
        Assert.Equal(13, r.FindAll("[data-slot=flow-node]").Count);
        Assert.All(r.FindAll("[data-slot=flow-node]"), n => Assert.Equal("none", n.GetAttribute("data-state")));
        Assert.Equal("Blueprint: no run yet", r.Find("[data-slot=flow-status-text]").Text);
        Assert.Empty(r.FindAll("[data-slot=flow-replay]"));
        Assert.Empty(r.FindAll("[data-slot=flow-steps]"));
        Assert.Single(r.FindAll("[data-slot=flow-summary]"));
        Assert.Single(r.FindAll("[data-slot=flow-asks-first]"));
        Assert.Equal(2, r.FindAll("[data-slot=flow-group]").Count);
        Assert.Contains("demo-model", r.Find("[data-slot=flow-agent-model]").Text);
    }

    [Fact]
    public void A_narrow_canvas_runs_top_to_bottom()
    {
        using var r = Render(new PtAgentFlow { Blueprint = Support(), CanvasWidth = 390 });

        Assert.Equal("vertical", r.Find("[data-slot=flow-canvas]").GetAttribute("data-layout"));
    }

    [Fact]
    public void Selecting_a_node_shows_how_it_is_built()
    {
        using var r = Render(new PtAgentFlow { Blueprint = Support(), CanvasWidth = 1100 });

        r.Click(r.Find("[data-node=\"tool:query_orders\"]"));

        Assert.Equal("tool:query_orders", r.Find("[data-slot=flow-detail]").GetAttribute("data-node"));
        Assert.Equal("query_orders", r.Find("[data-slot=flow-detail-title]").Text);
        Assert.Single(r.FindAll("[data-slot=flow-detail-parameters]"));
        Assert.Empty(r.FindAll("[data-slot=flow-detail-run]"));

        r.Click(r.Find("[data-node=\"tool:issue_refund\"]"));
        Assert.Single(r.FindAll("[data-slot=flow-detail-approval-rule]"));
    }

    [Fact]
    public void A_session_s_run_lights_the_flow_and_the_waterfall() => OneThread.Run(async () =>
    {
        var session = new ChatSession(Agent);
        using var r = Render(new PtAgentDebugger { Blueprint = Support(), Session = session, CanvasWidth = 1100 });
        await session.SendAsync("Where is my order?");
        NetWasm.UI.Reactive.Scheduler.Flush();

        Assert.Equal("finished", r.Find("[data-slot=agent-flow]").GetAttribute("data-state"));
        Assert.Equal("done", r.Find("[data-slot=flow-node][data-node=\"tool:query_orders\"]").GetAttribute("data-state"));
        Assert.Equal("1", r.Find("[data-slot=flow-node][data-node=\"tool:query_orders\"]").GetAttribute("data-count"));
        Assert.Equal("idle", r.Find("[data-slot=flow-node][data-node=\"tool:issue_refund\"]").GetAttribute("data-state"));
        Assert.StartsWith("Done in", r.Find("[data-slot=flow-status-text]").Text);
        Assert.Equal(3, r.FindAll("[data-slot=flow-step]").Count);

        r.Click(r.Find("[data-slot=flow-step][data-step-id=c1]"));
        Assert.Contains("delivered", r.Find("[data-slot=flow-call][data-step-id=c1] [data-slot=flow-call-output]").Text);
        Assert.Contains("1042", r.Find("[data-slot=flow-call][data-step-id=c1] [data-slot=flow-call-input]").Text);
    });

    [Fact]
    public void The_run_inspector_has_a_row_per_step() => OneThread.Run(async () =>
    {
        var session = new ChatSession(Agent);
        using var r = Render(new PtRunInspector { Session = session });
        Assert.Single(r.FindAll("[data-slot=run-inspector-empty]"));

        await session.SendAsync("Where is my order?");
        NetWasm.UI.Reactive.Scheduler.Flush();

        Assert.Equal(3, r.FindAll("[data-slot=waterfall-row]").Count);
        r.Click(r.Find("[data-slot=waterfall-row][data-step-id=m1] button"));
        Assert.Contains("Look the order up.", r.Find("[data-slot=waterfall-detail]").Text);
    });

    [Fact]
    public void Selecting_a_node_marks_its_steps_in_the_strip() => OneThread.Run(async () =>
    {
        var session = new ChatSession(Agent);
        using var r = Render(new PtAgentFlow { Blueprint = Support(), Session = session, CanvasWidth = 1100 });
        await session.SendAsync("Where is my order?");
        NetWasm.UI.Reactive.Scheduler.Flush();

        r.Click(r.Find("[data-slot=flow-node][data-node=\"tool:query_orders\"]"));

        Assert.Equal("true", r.Find("[data-slot=flow-step][data-step-id=c1]").GetAttribute("aria-pressed"));
        Assert.Equal("false", r.Find("[data-slot=flow-step][data-step-id=m1]").GetAttribute("aria-pressed"));
        Assert.Single(r.FindAll("[data-slot=flow-step-strip]"));
    });

    [Fact]
    public void The_workspace_holds_the_chat_and_the_debugger_and_its_pill_follows_the_run() => OneThread.Run(async () =>
    {
        var session = new ChatSession(Agent);
        var pane = new NetWasm.UI.Reactive.Signal<string>(PtWorkspace.FlowPane);
        using var r = Render(new PtAgentWorkspace
        {
            Blueprint = Support(),
            Session = session,
            Pane = pane,
            Breakpoint = double.MaxValue, // always the pane switch
            Chat = new Slot(() => new BzChat { Session = session }),
            Debugger = new Slot(() => new PtAgentDebugger { Blueprint = Support(), Session = session, CanvasWidth = 390 }),
        });
        NetWasm.UI.Reactive.Scheduler.Flush();

        Assert.Equal("panes", r.Find("[data-slot=agent-workspace]").GetAttribute("data-layout"));
        Assert.Single(r.FindAll("[data-slot=workspace-chat] [data-slot=chat]"));
        Assert.Single(r.FindAll("[data-slot=workspace-flow] [data-slot=agent-debugger]"));

        Assert.Equal("true", r.Find("[data-slot=workspace-flow]").GetAttribute("data-active"));
        Assert.Empty(r.FindAll("[data-slot=workspace-status]"));

        await session.SendAsync("Where is my order?");
        NetWasm.UI.Reactive.Scheduler.Flush();
        Assert.StartsWith("Done in", r.Find("[data-slot=workspace-status-text]").Text);

        pane.Value = PtWorkspace.ChatPane;
        NetWasm.UI.Reactive.Scheduler.Flush();
        r.Click(r.Find("[data-slot=workspace-status]"));
        NetWasm.UI.Reactive.Scheduler.Flush();
        Assert.Equal(PtWorkspace.FlowPane, pane.Value);
    });
}
