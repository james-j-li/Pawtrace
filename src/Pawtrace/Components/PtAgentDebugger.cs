// The agent debugger: the flow and the waterfall of the same run, as two tabs.
using System;
using BlaizioNw.Ui;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using static NetWasm.UI.Html;

namespace Pawtrace;

/// <summary>
/// <see cref="PtAgentFlow"/> and <see cref="PtRunInspector"/> of one run, as the tabs "Flow" and
/// "Waterfall". Give it a <see cref="Blueprint"/> and a <see cref="Run"/> or a <see cref="Session"/>.
/// </summary>
public sealed class PtAgentDebugger : Component
{
    /// <summary>The agent to draw. Required.</summary>
    public AgentBlueprint? Blueprint { get; set; }

    /// <summary>The run to show (may be reactive). When it is null, the <see cref="Session"/>'s latest run.</summary>
    public Prop<ChatRun?> Run { get; set; }

    /// <summary>A session whose latest reply's run both tabs follow while <see cref="Run"/> is null.</summary>
    public ChatSession? Session { get; set; }

    /// <summary>
    /// A stored run to show instead of <see cref="Run"/> and the session's (may be reactive): a run from a
    /// run store, <c>ChatRunRecord.ToFlowRun()</c>.
    /// </summary>
    public Prop<FlowRun?> Snapshot { get; set; }

    /// <summary>Below this viewport width a flow node's details open in a bottom sheet (see <see cref="PtAgentFlow.SheetBelow"/>).</summary>
    public double SheetBelow { get; set; } = 1024;

    /// <summary>Called with the node selected in the flow, or null.</summary>
    public Action<string?>? OnNodeSelect { get; set; }

    /// <summary>A fixed width for the flow's canvas, in pixels; 0 (the default) follows the element.</summary>
    public double CanvasWidth { get; set; }

    /// <summary>The open tab ("flow" or "waterfall"); optional.</summary>
    public Signal<string?>? Tab { get; set; }

    internal const string RootClasses = "pt-agent-debugger flex min-w-0 flex-col gap-3";

    // A touch screen's tabs are at least 40px tall.
    internal const string TriggerClasses = "pointer-coarse:min-h-11 pointer-coarse:px-3";

    protected override Node Build()
    {
        var blueprint = Blueprint ?? throw new InvalidOperationException("PtAgentDebugger needs a Blueprint.");
        var (run, session, onSelect, width, stored, sheetBelow) = (Run, Session, OnNodeSelect, CanvasWidth, Snapshot, SheetBelow);
        var tab = Tab ?? new Signal<string?>("flow");

        return Div(
            Attr("data-slot", "agent-debugger"),
            Splat(Attributes, RootClasses),
            new BzTabs
            {
                Value = tab,
                ChildContent = new Slot(() => new Content[]
                {
                    new BzTabsList
                    {
                        AriaLabel = "Debugger views",
                        Attributes = [Attr("data-slot", "debugger-tabs"), Class("max-sm:w-full pointer-coarse:h-auto")],
                        ChildContent = new Slot(() => new Content[]
                        {
                            new BzTabsTrigger
                            {
                                Value = "flow",
                                Attributes = [Attr("data-tab", "flow"), Class(TriggerClasses)],
                                ChildContent = new Slot(() => new Content[] { PtAgentFlow.Icon(PtIcons.Flow, "size-4"), "Flow" }),
                            },
                            new BzTabsTrigger
                            {
                                Value = "waterfall",
                                Attributes = [Attr("data-tab", "waterfall"), Class(TriggerClasses)],
                                ChildContent = new Slot(() => new Content[] { PtAgentFlow.Icon(PtIcons.Timeline, "size-4"), "Waterfall" }),
                            },
                        }),
                    },
                    new BzTabsContent
                    {
                        Value = "flow",
                        Attributes = [Class("pt-3")],
                        ChildContent = new Slot(() => new PtAgentFlow { Blueprint = blueprint, Run = run, Session = session, Snapshot = stored, OnNodeSelect = onSelect, CanvasWidth = width, SheetBelow = sheetBelow }),
                    },
                    new BzTabsContent
                    {
                        Value = "waterfall",
                        Attributes = [Class("pt-3")],
                        ChildContent = new Slot(() => new PtRunInspector { Run = run, Session = session, Snapshot = stored }),
                    },
                }),
            });
    }
}
