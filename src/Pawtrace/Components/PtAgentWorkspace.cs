// The agent workspace: a chat and the agent debugger together. On a wide screen they sit side by side
// in a resizable split; on a narrow one a "Chat | Flow" switch shows one pane at a time, each at full
// height and scrolling on its own, with a status pill above the prompt box that says where the agent
// is and opens the flow.
using System;
using BlaizioNw.Ui;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using static NetWasm.UI.Html;

namespace Pawtrace;

/// <summary>
/// What a <see cref="PtAgentWorkspace"/> shares with the views inside it: which pane shows and whether
/// the panes are side by side. The flow uses it to offer a way back to the chat while an approval waits.
/// </summary>
public sealed class PtWorkspace
{
    internal static readonly Context<PtWorkspace?> Context = new("Pawtrace.Workspace", null);

    internal PtWorkspace(Signal<string> pane) => Pane = pane;

    /// <summary>The pane shown on a narrow screen: <see cref="ChatPane"/> or <see cref="FlowPane"/>.</summary>
    public Signal<string> Pane { get; }

    /// <summary>True for the side-by-side split, false for the pane switch, null until measured.</summary>
    public Signal<bool?> Wide { get; } = new(null);

    /// <summary>The panes switch (a narrow screen): one shows at a time. Tracked.</summary>
    public bool Switching => Wide.Value == false;

    public const string ChatPane = "chat";

    public const string FlowPane = "flow";

    public void ShowChat() => Pane.Value = ChatPane;

    public void ShowFlow() => Pane.Value = FlowPane;

    /// <summary>
    /// The element the flow pane scrolls in, once built: the flow follows the node the agent is in by
    /// scrolling it, and nothing around it (see <c>FlowView.Follow</c>).
    /// </summary>
    internal Element? FlowScroller { get; set; }

    /// <summary>The workspace around the component being built, or null. Call it while building.</summary>
    public static PtWorkspace? Current => Use(Context);
}

/// <summary>
/// A chat and an agent debugger in one screen. At <see cref="Breakpoint"/> and wider: side by side in a
/// resizable split. Narrower: a "Chat | Flow" switch under which one pane shows at full height; in the
/// chat pane a status pill above the prompt box follows the run (tap it for the flow). Give it the
/// <see cref="Chat"/> (a <c>BzChat</c>) and the <see cref="Debugger"/> (a <see cref="PtAgentDebugger"/>),
/// and the <see cref="Blueprint"/> and <see cref="Session"/> they show, for the pill. Size it with its
/// parent: it fills the height it is given.
/// </summary>
public sealed class PtAgentWorkspace : Component
{
    /// <summary>The agent, for the pill's words. Required.</summary>
    public AgentBlueprint? Blueprint { get; set; }

    /// <summary>The session whose latest run the pill follows (while <see cref="Run"/> is null).</summary>
    public ChatSession? Session { get; set; }

    /// <summary>The run the pill follows; null follows the session's latest.</summary>
    public Prop<ChatRun?> Run { get; set; }

    /// <summary>The chat pane's content. The pill sits above a <c>BzChat</c>'s prompt box.</summary>
    public Slot? Chat { get; set; }

    /// <summary>The flow pane's content: the debugger, with any heading.</summary>
    public Slot? Debugger { get; set; }

    /// <summary>
    /// A band between the chat's transcript and its prompt box, in both layouts: quick prompts, say.
    /// Like the status pill, it needs the chat to be a <c>BzChat</c>. Hide it with your own condition
    /// inside the slot (for example while the chat is empty and shows its own suggestions). It hides on
    /// a screen under 24rem tall (the chat's header under 30rem), so the transcript keeps its room.
    /// </summary>
    public Slot? AbovePrompt { get; set; }

    /// <summary>The pane shown on a narrow screen ("chat" or "flow"); optional.</summary>
    public Signal<string>? Pane { get; set; }

    /// <summary>
    /// Called with the pane just shown when the narrow screen's panes switch (by the switch, the status
    /// pill or <see cref="PtWorkspace.ShowChat"/>), after the focus has left the pane that hid. A page
    /// that must not scroll resets its scroll here: Safari on an iPhone can leave the page offset once
    /// its keyboard has closed, so that taps land beside what they aim at. Runs inside an effect: read
    /// no signals in it.
    /// </summary>
    public Action<string>? OnPaneChange { get; set; }

    /// <summary>The viewport width, in CSS pixels, from which the panes sit side by side. 1024 (lg) by default.</summary>
    public double Breakpoint { get; set; } = 1024;

    /// <summary>The chat's share of a wide screen, in percent.</summary>
    public double ChatSize { get; set; } = 32;

    /// <summary>
    /// The widest the chat starts, in CSS pixels (480 by default): on a very wide screen its share
    /// shrinks below <see cref="ChatSize"/> so the flow gets the room. 0 keeps <see cref="ChatSize"/>.
    /// </summary>
    public double ChatMaxWidth { get; set; } = 480;

    public string ChatLabel { get; set; } = "Chat";

    public string FlowLabel { get; set; } = "Flow";

    internal const string RootClasses = "pt-agent-workspace flex min-h-0 min-w-0 flex-1 flex-col";

    // The chat pane: a BzChat's own box steps aside (display: contents) so the pill can sit between its
    // transcript and its prompt box. Its welcome scrolls when the screen is short (a phone held
    // sideways), so the prompt box stays on screen.
    //
    // On a short screen (under 30rem tall: a phone held sideways, or upright with its keyboard up) the
    // transcript keeps its room: the chat's header row hides, the prompt box is one line with its send
    // button beside it, and the transcript never gets less than 7.5rem; under 24rem the band above the
    // prompt box hides too, and where even that does not fit, the pane scrolls rather than the transcript
    // collapsing.
    internal const string ChatPaneClasses =
        "flex min-h-0 min-w-0 flex-1 flex-col [&>[data-slot=chat]]:contents [&>[data-slot=chat]>[data-slot=chat-composer]]:order-2 " +
        "[&_[data-slot=chat-empty]]:min-h-0 [&_[data-slot=chat-empty]]:justify-center-safe [&_[data-slot=chat-empty]]:overflow-y-auto " +
        "[@media(max-height:30rem)]:overflow-y-auto [@media(max-height:30rem)]:overscroll-contain " +
        "[@media(max-height:30rem)]:[&_[data-slot=chat-header]]:hidden [@media(max-height:24rem)]:[&>[data-slot=workspace-above-prompt]]:hidden " +
        "[@media(max-height:30rem)]:[&_[data-slot=chat-transcript]]:min-h-30 [@media(max-height:30rem)]:[&_[data-slot=chat-empty]]:min-h-30 " +
        "[@media(max-height:30rem)]:[&_[data-slot=chat-composer]]:pb-2 " +
        "[@media(max-height:30rem)]:[&_[data-slot=prompt-input]]:flex-row [@media(max-height:30rem)]:[&_[data-slot=prompt-input]]:items-end " +
        "[@media(max-height:30rem)]:[&_[data-slot=prompt-input-field]]:min-h-9 [@media(max-height:30rem)]:[&_[data-slot=prompt-input-field]]:min-w-0 " +
        "[@media(max-height:30rem)]:[&_[data-slot=prompt-input-field]]:flex-1 [@media(max-height:30rem)]:[&_[data-slot=prompt-input-toolbar]]:shrink-0";

    internal const string FlowPaneClasses =
        "min-h-0 min-w-0 flex-1 overflow-y-auto overscroll-contain scroll-smooth motion-reduce:scroll-auto";

    protected override Node Build()
    {
        var blueprint = Blueprint ?? throw new InvalidOperationException("PtAgentWorkspace needs a Blueprint.");
        var (runProp, session, chat, debugger, breakpoint, chatSize) = (Run, Session, Chat, Debugger, Breakpoint, ChatSize);
        var (abovePrompt, chatMaxWidth, onPaneChange) = (AbovePrompt, ChatMaxWidth, OnPaneChange);
        var viewportWidth = 0d;
        var workspace = new PtWorkspace(Pane ?? new Signal<string>(PtWorkspace.ChatPane));
        Provide(PtWorkspace.Context, workspace);

        void Measure()
        {
            try
            {
                viewportWidth = Viewport().Width;
                workspace.Wide.Value = viewportWidth >= breakpoint;
            }
            catch (NotSupportedException)
            {
                workspace.Wide.Value = true;
            }
        }

        OnMount(Measure);
        OnWindow("resize", _ => Measure());

        // The pill's run and clock: ticking while the run is live or the pill lingers after it.
        var now = new Signal<DateTimeOffset>(DateTimeOffset.UtcNow);
        var snapshot = new Computed<FlowRun?>(() => PtRuns.Snapshot(runProp.Value, session));
        var state = new Computed<AgentFlowState>(() => AgentFlowState.Compute(blueprint, snapshot.Value, null, now.Value));
        var shows = new Computed<bool>(() => FlowFollow.ShowsStatus(snapshot.Value, now.Value));
        SetInterval(() =>
        {
            var t = DateTimeOffset.UtcNow;
            if (FlowFollow.ShowsStatus(snapshot.Value, t) || shows.Value)
            {
                now.Value = t;
            }
        }, 250);

        // The chat's starting share: ChatSize, less on a screen so wide that it would pass ChatMaxWidth.
        double ChatShare() => chatMaxWidth > 0 && viewportWidth > 0
            ? Math.Max(20, Math.Min(chatSize, chatMaxWidth / viewportWidth * 100))
            : chatSize;

        Node Split()
        {
            var share = ChatShare();
            return Div(Class("flex min-h-0 min-w-0 flex-1"),
            new BzResizablePanelGroup
            {
                Attributes = [Class("min-h-0 flex-1")],
                ChildContent = new Slot(() => new Content[]
                {
                    new BzResizablePanel
                    {
                        DefaultSize = share,
                        MinSize = 20,
                        MaxSize = 50,
                        Attributes = [Attr("data-slot", "workspace-chat"), Class("flex min-h-0 min-w-0 flex-col")],
                        ChildContent = new Slot(() => Div(Class(ChatPaneClasses),
                            chat is null ? Spread() : chat,
                            abovePrompt is null ? Spread() : Div(Attr("data-slot", "workspace-above-prompt"), Class("order-1 flex min-w-0 shrink-0 flex-col empty:hidden"), abovePrompt))),
                    },
                    new BzResizableHandle { Handle = ResizableHandleVariant.Line, AriaLabel = "Resize the chat" },
                    new BzResizablePanel
                    {
                        DefaultSize = 100 - share,
                        MinSize = 40,
                        Attributes = [Class("flex min-h-0 min-w-0 flex-col")],
                        ChildContent = new Slot(() => workspace.FlowScroller = Div(Attr("data-slot", "workspace-flow"), Class(FlowPaneClasses), debugger is null ? Spread() : debugger)),
                    },
                }),
            });
        }

        Node Panes()
        {
            // The pane that holds the focus, if one does (the prompt box, the pill...). Pressing the switch
            // or the pill on a touch screen does not move the focus, so it would stay in a pane that hides:
            // on an iPhone the keyboard then stays up for a field no one sees, and once it closes the page
            // can be left offset. The bar takes the focus instead (the next Tab reaches the switch).
            string? focused = null;
            void FocusIn(string pane) => focused = pane;
            void FocusOut(string pane)
            {
                if (focused == pane)
                {
                    focused = null;
                }
            }

            var bar = Div(
                Attr("data-slot", "workspace-bar"),
                Attr("tabindex", "-1"),
                Class("flex shrink-0 justify-center border-b border-border bg-background px-3 py-2 outline-none [@media(max-height:30rem)]:py-1"),
                new BzSegmentedControl
                {
                    Options = [new Segment(PtWorkspace.ChatPane, ChatLabel, PtIcons.Message), new Segment(PtWorkspace.FlowPane, FlowLabel, PtIcons.Flow)],
                    Value = workspace.Pane,
                    Label = "Workspace pane",
                    Attributes =
                    [
                        Attr("data-slot", "workspace-switch"),
                        Class("h-10 w-full max-w-sm *:h-9 *:flex-1 pointer-coarse:h-12 pointer-coarse:*:h-11"),
                    ],
                });

            var flowPane = Div(
                Attr("data-slot", "workspace-flow"),
                Attr("data-active", () => workspace.Pane.Value == PtWorkspace.FlowPane ? "true" : null),
                Class(() => workspace.Pane.Value == PtWorkspace.FlowPane ? FlowPaneClasses : "hidden"),
                On("focusin", () => FocusIn(PtWorkspace.FlowPane)),
                On("focusout", () => FocusOut(PtWorkspace.FlowPane)),
                debugger is null ? Spread() : debugger);
            workspace.FlowScroller = flowPane;

            // A pane switch (from anywhere): the focus leaves the pane that hides, then the host may reset
            // the page's scroll (OnPaneChange). The bar is always shown, so the order of the DOM updates
            // does not matter.
            var first = true;
            _ = new Effect(() =>
            {
                var pane = workspace.Pane.Value;
                if (first)
                {
                    first = false;
                    return;
                }

                if (focused is { } holder && holder != pane)
                {
                    focused = null;
                    bar.Focus();
                }

                onPaneChange?.Invoke(pane);
            });

            return Div(Class("flex min-h-0 min-w-0 flex-1 flex-col"),
                bar,
                Div(
                    Attr("data-slot", "workspace-chat"),
                    Attr("data-active", () => workspace.Pane.Value == PtWorkspace.ChatPane ? "true" : null),
                    Class(() => workspace.Pane.Value == PtWorkspace.ChatPane ? ChatPaneClasses : "hidden"),
                    On("focusin", () => FocusIn(PtWorkspace.ChatPane)),
                    On("focusout", () => FocusOut(PtWorkspace.ChatPane)),
                    chat is null ? Spread() : chat,
                    Div(Attr("role", "status"), Class("order-1 flex shrink-0 justify-center px-3 empty:hidden"),
                        When(() => shows.Value, () => Pill(workspace, state))),
                    abovePrompt is null ? Spread() : Div(Attr("data-slot", "workspace-above-prompt"), Class("order-1 flex min-w-0 shrink-0 flex-col empty:hidden"), abovePrompt)),
                flowPane);
        }

        return Div(
            Attr("data-slot", "agent-workspace"),
            Attr("data-layout", () => workspace.Wide.Value switch { true => "split", false => "panes", _ => null }),
            Splat(Attributes, RootClasses),
            PtAgentFlow.Swap(() => workspace.Wide.Value switch { true => "split", false => "panes", _ => "" }, key => key switch
            {
                "split" => Split(),
                "panes" => Panes(),
                _ => Div(Class("flex-1")),
            }));
    }

    // The status pill: where the agent is, in the flow's words; a press opens the flow.
    private static Node Pill(PtWorkspace workspace, Computed<AgentFlowState> state) => Button(
        Attr("type", "button"),
        Attr("data-slot", "workspace-status"),
        Attr("data-tone", () => state.Value.Tone),
        Attr("aria-label", () => state.Value.Status + ". Show the flow"),
        Class("mb-2 inline-flex h-10 pointer-coarse:h-11 max-w-full min-w-0 items-center gap-2 rounded-full border border-border bg-card ps-3.5 pe-2.5 text-xs font-medium text-card-foreground shadow-sm outline-none " +
            "transition-colors hover:bg-muted focus-visible:ring-[3px] focus-visible:ring-ring/50"),
        OnClick(workspace.ShowFlow),
        PtAgentFlow.Swap(() => state.Value.Tone, tone => tone switch
        {
            "active" or "waiting" => Span(Attr("data-slot", "workspace-status-live"), Class("relative flex size-2 shrink-0"), Attr("aria-hidden", "true"),
                Span(Class("absolute inline-flex size-full animate-ping rounded-full bg-primary opacity-60 motion-reduce:hidden")),
                Span(Class("relative inline-flex size-2 rounded-full bg-primary"))),
            "blocked" => PtAgentFlow.Icon(PtIcons.ShieldX, "size-4 shrink-0 text-destructive"),
            "error" => PtAgentFlow.Icon(BzGlyphs.AlertCircle, "size-4 shrink-0 text-destructive"),
            "stopped" => PtAgentFlow.Icon(PtIcons.StopCircle, "size-4 shrink-0 text-muted-foreground"),
            _ => PtAgentFlow.Icon(BzGlyphs.CircleCheck, "size-4 shrink-0 text-muted-foreground"),
        }),
        Span(Attr("data-slot", "workspace-status-text"), Class("min-w-0 truncate"), Text(() => state.Value.Status)),
        Span(Class("ms-0.5 flex shrink-0 items-center gap-0.5 border-s border-border ps-2 text-muted-foreground"), Attr("aria-hidden", "true"),
            "Flow", PtAgentFlow.Icon(BzGlyphs.ChevronRight, "size-3.5")));
}
