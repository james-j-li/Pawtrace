// The agent flow view: how an agent is built (its blueprint, as a layered graph) and, with a run,
// where the agent is now and what each layer returned, live or replayed.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BlaizioNw.Ui;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using static NetWasm.UI.Html;

namespace Pawtrace;

/// <summary>
/// Shows an <see cref="AgentBlueprint"/> as a flow (input guardrails, the agent, output guardrails;
/// tools, sub-agents and data sources under the agent) and lays a run over it: the node the agent is
/// in, what each node did, a strip of the run's steps, a detail pane for the selected node, and a
/// replay of a finished run. Give it a <see cref="Run"/>, or a <see cref="Session"/> to follow its
/// latest reply live; with neither it shows the blueprint alone.
/// </summary>
public sealed partial class PtAgentFlow : Component
{
    /// <summary>The agent to draw. Required.</summary>
    public AgentBlueprint? Blueprint { get; set; }

    /// <summary>The run to show (may be reactive). When it is null, the <see cref="Session"/>'s latest run.</summary>
    public Prop<ChatRun?> Run { get; set; }

    /// <summary>A session whose latest reply's run the view follows while <see cref="Run"/> is null.</summary>
    public ChatSession? Session { get; set; }

    /// <summary>
    /// A stored run to show instead of <see cref="Run"/> and the session's (may be reactive): a run from a
    /// run store, <c>ChatRunRecord.ToFlowRun()</c>.
    /// </summary>
    public Prop<FlowRun?> Snapshot { get; set; }

    /// <summary>Called with the selected node's id (see <see cref="FlowIds"/>), or null when cleared.</summary>
    public Action<string?>? OnNodeSelect { get; set; }

    /// <summary>A fixed canvas width in pixels. 0 (the default) follows the element's width.</summary>
    public double CanvasWidth { get; set; }

    /// <summary>The accessible name of the canvas.</summary>
    public string AriaLabel { get; set; } = "Agent flow";

    /// <summary>
    /// Below this viewport width (CSS pixels) a selected node's details open in a bottom sheet instead
    /// of the pane beside or under the canvas. 1024 (lg) by default; 0 never uses the sheet.
    /// </summary>
    public double SheetBelow { get; set; } = 1024;

    internal const string RootClasses = "pt-agent-flow @container flex min-w-0 flex-col gap-4";

    protected override Node Build()
    {
        var blueprint = Blueprint ?? throw new InvalidOperationException("PtAgentFlow needs a Blueprint.");
        var workspace = PtWorkspace.Current;
        var view = new FlowView(blueprint, Run, Session, CanvasWidth, OnNodeSelect, workspace is null ? null : () => workspace.FlowScroller, Snapshot);
        var sheetBelow = SheetBelow;

        void Measure()
        {
            try
            {
                var width = Viewport().Width;
                if (width > 0)
                {
                    view.SheetMode.Value = width < sheetBelow;
                }
            }
            catch (NotSupportedException)
            {
                // A host that cannot measure keeps the pane.
            }
        }

        OnMount(Measure);
        OnWindow("resize", _ => Measure());

        // A scroll by the person pauses following the active node for a while.
        OnWindow("wheel", _ => view.LastManualScroll = DateTimeOffset.UtcNow, NetWasm.UI.Dom.ListenerFlags.Passive);
        OnWindow("touchmove", _ => view.LastManualScroll = DateTimeOffset.UtcNow, NetWasm.UI.Dom.ListenerFlags.Passive);

        return Div(
            Attr("data-slot", "agent-flow"),
            Attr("data-state", () => view.State.Value.Run is null ? "blueprint" : view.Replaying ? "replay" : view.State.Value.Finished ? "finished" : "live"),
            Splat(Attributes, RootClasses),
            Div(Class("grid min-w-0 gap-4 @5xl:grid-cols-[minmax(0,1fr)_22rem] @5xl:items-start"),
                Div(Class("flex min-w-0 flex-col gap-3"),
                    StatusBar(view, workspace),
                    Replay(view),
                    Canvas(view, AriaLabel),
                    Steps(view)),
                Detail(view)),
            DetailSheet(view));
    }

    // ---- the status line --------------------------------------------------------------------------

    private static Node StatusBar(FlowView view, PtWorkspace? workspace)
    {
        string Tone() => view.State.Value.Tone;

        string Meta()
        {
            var state = view.State.Value;
            if (state.Run is not { } run)
            {
                return Plural(state.Blueprint.Tools.Count, "tool") + " · " + Plural(state.Blueprint.Guardrails.Count, "guardrail");
            }

            var parts = new List<string>();
            if ((state.Blueprint.Model ?? run.Model) is { Length: > 0 } model)
            {
                parts.Add(model);
            }

            long input = 0, output = 0;
            foreach (var step in state.VisibleSteps)
            {
                if (step.EndedBy(state.At))
                {
                    input += step.InputTokens ?? 0;
                    output += step.OutputTokens ?? 0;
                }
            }

            if (input + output > 0)
            {
                parts.Add(FlowText.Count(input) + " in · " + FlowText.Count(output) + " out");
            }

            parts.Add(Plural(state.VisibleSteps.Count, "step"));
            return string.Join(" · ", parts);
        }

        // In a workspace whose panes switch, an approval waiting in the hidden chat: the status line
        // becomes the way back to it.
        bool Asking() => workspace is { Switching: true } && Tone() == "waiting";

        Node Plain() => Span(Class("flex min-w-0 items-center gap-2"),
            Swap(Tone, tone => tone switch
                {
                    "active" => Icon(BzGlyphs.Loader2, "size-4 shrink-0 animate-spin text-primary motion-reduce:animate-none"),
                    "waiting" => Icon(PtIcons.Hand, "size-4 shrink-0 text-primary"),
                    "done" => Icon(BzGlyphs.CircleCheck, "size-4 shrink-0 text-muted-foreground"),
                    "stopped" => Icon(PtIcons.StopCircle, "size-4 shrink-0 text-muted-foreground"),
                    "blocked" => Icon(PtIcons.ShieldX, "size-4 shrink-0 text-destructive"),
                    "error" => Icon(BzGlyphs.AlertCircle, "size-4 shrink-0 text-destructive"),
                    _ => Icon(PtIcons.Flow, "size-4 shrink-0 text-muted-foreground"),
                }),
            Span(Attr("data-slot", "flow-status-text"), Class("min-w-0 truncate"), Text(() => view.State.Value.Status)));

        Node Answer() => Button(
            Attr("type", "button"),
            Attr("data-slot", "flow-status-answer"),
            Class("inline-flex h-9 max-w-full min-w-0 items-center gap-2 rounded-full border border-primary/40 bg-primary/10 ps-2.5 pe-2 text-sm font-medium text-foreground outline-none " +
                "transition-colors hover:bg-primary/15 focus-visible:ring-[3px] focus-visible:ring-ring/50 pointer-coarse:h-11"),
            OnClick(() => workspace?.ShowChat()),
            Icon(PtIcons.Hand, "size-4 shrink-0 text-primary"),
            Span(Attr("data-slot", "flow-status-text"), Class("min-w-0 truncate"), Text(() => view.State.Value.Status)),
            Span(Class("shrink-0 font-normal text-muted-foreground"), "· answer in chat"),
            Icon(BzGlyphs.ChevronRight, "size-4 shrink-0 text-muted-foreground"));

        return Div(
            Attr("data-slot", "flow-status-bar"),
            Class("flex min-w-0 flex-wrap items-center gap-x-3 gap-y-1"),
            Div(
                Attr("data-slot", "flow-status"),
                Attr("role", "status"),
                Attr("aria-live", "polite"),
                Attr("data-tone", Tone),
                Class("flex min-w-0 items-center gap-2 text-sm font-medium"),
                Swap(() => Asking() ? "answer" : "plain", key => key == "answer" ? Answer() : Plain())),
            Span(Attr("data-slot", "flow-status-meta"), Class("ms-auto min-w-0 truncate text-xs tabular-nums text-muted-foreground"), Text(Meta)));
    }

    // ---- replay -----------------------------------------------------------------------------------

    // The slider's scale: a percent of the run. Its keys then move sensibly: an arrow 1%, PageUp and
    // PageDown 10%, Home and End to the start and the end (where it follows the run again).
    private static readonly Segment[] Speeds = [new("0.5", "0.5×"), new("1", "1×"), new("2", "2×"), new("4", "4×")];

    private static Content Replay(FlowView view) => When(
        () => view.Snapshot.Value is not null,
        () => Div(
            Attr("data-slot", "flow-replay"),
            Attr("data-replaying", () => view.Replaying ? "true" : null),
            Class("flex min-w-0 flex-wrap items-center gap-x-3 gap-y-2 rounded-lg border border-border bg-card px-2.5 py-2"),
            new BzButton
            {
                Variant = ButtonVariant.Ghost,
                Size = ButtonSize.IconSm,
                Disabled = new Prop<bool>(() => !view.Replayable),
                OnClick = view.TogglePlay,
                Attributes =
                [
                    Attr("data-slot", "flow-replay-play"),
                    Attr("aria-label", () => view.Playing.Value ? "Pause replay" : "Play replay"),
                    Class("pointer-coarse:size-11"),
                ],
                ChildContent = new Slot(() => Swap(
                    () => view.Playing.Value ? "pause" : "play",
                    key => Icon(key == "pause" ? BzGlyphs.PlayerPause : BzGlyphs.PlayerPlay, "size-4"))),
            },
            Div(Class("min-w-32 flex-1"),
                new BzSlider
                {
                    Value = view.Slider,
                    Min = 0,
                    Max = FlowView.SliderMax,
                    Step = 1,
                    Disabled = new Prop<bool>(() => !view.Replayable),
                    AriaLabel = "Replay position",
                    AriaValueText = v => FlowText.Seconds(v / FlowView.SliderMax * view.DurationMs()) + " of " + FlowText.Seconds(view.DurationMs()),
                    OnValueChange = view.Scrub,
                    Attributes = [Attr("data-slot", "flow-replay-slider"), Class("pt-replay-slider")],
                }),
            Span(Attr("data-slot", "flow-replay-time"), Class("shrink-0 text-xs tabular-nums text-muted-foreground"),
                Text(() => view.Snapshot.Value is { IsLive: true } ? "Live" : FlowText.Seconds(view.PositionMs()) + " / " + FlowText.Seconds(view.DurationMs()))),
            new BzSegmentedControl
            {
                Options = Speeds,
                Value = view.Speed,
                Small = true,
                Label = "Replay speed",
                Attributes = [Attr("data-slot", "flow-replay-speed"), Class("pointer-coarse:h-12 pointer-coarse:*:h-11 pointer-coarse:*:min-w-11")],
            }),
        () => Div(Class("hidden")));

    // ---- helpers ----------------------------------------------------------------------------------

    internal static Node Icon(Icon icon, string classes) => new BzIcon { Icon = icon, Attributes = [Class(classes)] }.Render();

    // Renders the node for the current key, and again only when the key changes.
    internal static Content Swap(Func<string> key, Func<string, Node> render) => Each(() => new[] { key() }, k => k, render);

    internal static string Plural(int count, string noun) =>
        count.ToString(CultureInfo.InvariantCulture) + " " + noun + (count == 1 ? "" : "s");

    internal static string Px(double v) => Math.Round(v, 1).ToString("0.#", CultureInfo.InvariantCulture) + "px";
}

/// <summary>The state one <see cref="PtAgentFlow"/> keeps: the run, the clock, the replay, the selection.</summary>
internal sealed class FlowView
{
    public const double SliderMax = 100;
    private const int Tick = 50;
    private readonly Func<ChatRun?> _source;
    private readonly Action<string?>? _onSelect;
    private readonly Func<Element?>? _scroller;
    private string? _followNext;

    /// <param name="scroller">
    /// The element the view scrolls in (a workspace's flow pane), or null outside a workspace, where the
    /// page around the view is the host's and following scrolls whatever holds it.
    /// </param>
    public FlowView(AgentBlueprint blueprint, Prop<ChatRun?> run, ChatSession? session, double fixedWidth, Action<string?>? onSelect, Func<Element?>? scroller = null, Prop<FlowRun?> stored = default)
    {
        Blueprint = blueprint;
        _onSelect = onSelect;
        _scroller = scroller;
        _source = () => run.Value ?? PtRuns.Latest(session);
        Width = new Signal<double>(fixedWidth);
        FixedWidth = fixedWidth > 0;

        Snapshot = new Computed<FlowRun?>(() => stored.Value ?? PtRuns.Snapshot(run.Value, session));

        // A replay position belongs to the run it was set on, and a live run is never replayed: a new
        // run (or another one picked) shows live whatever the slider said, even before the effect
        // below has reset it.
        State = new Computed<AgentFlowState>(() =>
        {
            var snapshot = Snapshot.Value;
            DateTimeOffset? at = snapshot is { IsLive: false } && ReplayAt.Value is { } ms && ReplayRun.Value == RunKey(snapshot)
                ? snapshot.StartedAt.AddMilliseconds(ms)
                : null;
            return AgentFlowState.Compute(blueprint, snapshot, at, Now.Value);
        });
        var layoutKey = new Computed<(double, bool, bool)>(() => (Width.Value, State.Value.HasGenericApproval, State.Value.HasOther));
        Layout = new Computed<FlowLayout?>(() => layoutKey.Value is var (w, approval, other) && w > 0 ? FlowLayout.Compute(blueprint, w, approval, other) : null);

        // A new run: back to following it, nothing picked in it.
        var runId = new Computed<string?>(() => stored.Value?.Id ?? _source()?.Id);
        _ = new Effect(() =>
        {
            _ = runId.Value;
            ReplayAt.Value = null;
            ReplayRun.Value = null;
            Playing.Value = false;
            SelectedStep.Value = null;
            ChipElements.Clear();
        });

        // The slider follows the replay (the end while following).
        _ = new Effect(() =>
        {
            var duration = DurationMs();
            var value = Replaying && duration > 0 ? Math.Round(ReplayAt.Value!.Value / duration * SliderMax) : SliderMax;
            if (Math.Abs(Slider.Peek() - value) > 0.5)
            {
                Slider.Value = value;
            }
        });

        // A phone's details: the sheet is open while a node is selected, and keeps showing the last one
        // while it slides away.
        _ = new Effect(() =>
        {
            var selected = Selected.Value;
            if (selected is not null)
            {
                SheetNode.Value = selected;
            }

            SheetOpen.Value = SheetMode.Value && selected is not null;
        });

        // While a run is live on a top-to-bottom layout, the node the agent is in scrolls into view
        // (smoothly where the scroller says so, see PtAgentWorkspace), unless the person just scrolled.
        // Measuring is not allowed in an effect, so the next tick does it.
        var follow = new Computed<string?>(() =>
            Snapshot.Value is { IsLive: true } && Layout.Value is { Vertical: true } ? State.Value.ActiveNodeId : null);
        _ = new Effect(() =>
        {
            if (follow.Value is { } id)
            {
                _followNext = id;
            }
        });

        // The clock while the run is live, and the replay while it plays.
        SetInterval(OnTick, Tick);
    }

    /// <summary>The node cards by id, and the step chips by step id, as rendered.</summary>
    public Dictionary<string, Element> NodeElements { get; } = new();

    public Dictionary<string, Element> ChipElements { get; } = new();

    /// <summary>The step strip (a horizontal scroller on a phone).</summary>
    public Element? Strip { get; set; }

    /// <summary>When the person last scrolled by hand (wheel or touch).</summary>
    public DateTimeOffset? LastManualScroll { get; set; }

    /// <summary>The details open in a bottom sheet (a narrow viewport).</summary>
    public Signal<bool> SheetMode { get; } = new(false);

    public Signal<bool> SheetOpen { get; } = new(false);

    /// <summary>The node the sheet shows: the selected one, or the last one while the sheet closes.</summary>
    public Signal<string?> SheetNode { get; } = new(null);

    /// <summary>
    /// Scrolls the active node into view if the rules say so (see <see cref="FlowFollow.ShouldScroll"/>).
    /// In a workspace only its flow pane scrolls, by the distance measured here: scrollIntoView would also
    /// scroll every ancestor, the page included, which a page that does not scroll (and an iPhone with its
    /// keyboard up) can be left stuck with.
    /// </summary>
    public void Follow(string id, bool live, bool vertical)
    {
        if (!FlowFollow.ShouldScroll(live, vertical, id, DateTimeOffset.UtcNow, LastManualScroll) ||
            !NodeElements.TryGetValue(id, out var element))
        {
            return;
        }

        if (_scroller is null)
        {
            element.ScrollIntoView("nearest");
            return;
        }

        if (_scroller() is not { } scroller)
        {
            return;
        }

        try
        {
            var view = scroller.GetRect();
            var item = element.GetRect();
            if (view.Height <= 0 || item.Height <= 0)
            {
                return;
            }

            var delta = FlowFollow.RevealDelta(view.Top, view.Bottom, item.Top, item.Bottom, FollowPad, FollowPad);
            if (delta != 0)
            {
                scroller.Call("scrollBy", "0", delta.ToString(CultureInfo.InvariantCulture));
            }
        }
        catch (NotSupportedException)
        {
            // A host that cannot measure: nothing to scroll.
        }
    }

    // The room kept above and below the followed node.
    private const double FollowPad = 16;

    /// <summary>Follows again when the canvas comes back into view (a pane switched to it).</summary>
    public void Shown()
    {
        if (ReplayAt.Peek() is null && State.Value is { Finished: false, ActiveNodeId: { } id })
        {
            Follow(id, Snapshot.Value is { IsLive: true }, Layout.Value is { Vertical: true });
        }
    }

    /// <summary>The selected step's chip, or the selected node's first, is in the strip's view (call from an event).</summary>
    public void RevealChip()
    {
        var state = State.Value;
        var step = SelectedStep.Peek();
        if (step is null && Selected.Peek() is { } node)
        {
            step = state.VisibleSteps.FirstOrDefault(s => state.NodeOf(s.Id) == node || (state.NodeOf(s.Id)?.StartsWith(node + "/", StringComparison.Ordinal) ?? false))?.Id;
        }

        if (Strip is null || step is null || !ChipElements.TryGetValue(step, out var chip))
        {
            return;
        }

        try
        {
            var view = Strip.GetRect();
            var item = chip.GetRect();
            if (view.Width <= 0 || item.Width <= 0)
            {
                return;
            }

            var delta = FlowFollow.RevealDelta(view.Left, view.Right, item.Left, item.Right);
            if (delta != 0)
            {
                Strip.Call("scrollBy", delta.ToString(CultureInfo.InvariantCulture), "0");
            }
        }
        catch (NotSupportedException)
        {
            // A host that cannot measure: nothing to scroll.
        }
    }

    public AgentBlueprint Blueprint { get; }

    public bool FixedWidth { get; }

    public Signal<double> Width { get; }

    public Signal<DateTimeOffset> Now { get; } = new(DateTimeOffset.UtcNow);

    /// <summary>The replay's position in milliseconds from the run's start; null follows the run (live, or its end).</summary>
    public Signal<double?> ReplayAt { get; } = new(null);

    /// <summary>The run <see cref="ReplayAt"/> was set on (see <see cref="RunKey"/>).</summary>
    public Signal<string?> ReplayRun { get; } = new(null);

    /// <summary>A run's identity for the replay and for keying its steps' elements (runs reuse step ids).</summary>
    public static string RunKey(FlowRun? run) => run is null ? "" : run.Id ?? run.StartedAt.UtcTicks.ToString(CultureInfo.InvariantCulture);

    public Signal<bool> Playing { get; } = new(false);

    public Signal<string> Speed { get; } = new("1");

    public Signal<double> Slider { get; } = new(SliderMax);

    public Signal<string?> Selected { get; } = new(null);

    public Signal<string?> SelectedStep { get; } = new(null);

    public Computed<FlowRun?> Snapshot { get; }

    public Computed<AgentFlowState> State { get; }

    public Computed<FlowLayout?> Layout { get; }

    /// <summary>A finished run can be replayed.</summary>
    public bool Replayable => Snapshot.Value is { IsLive: false } run && run.EndedAt > run.StartedAt;

    public double DurationMs() => Snapshot.Value is { EndedAt: { } end } run ? (end - run.StartedAt).TotalMilliseconds : 0;

    public double PositionMs() => Replaying ? ReplayAt.Value!.Value : DurationMs();

    /// <summary>A finished run is shown as of a moment of its replay (tracked).</summary>
    public bool Replaying => ReplayAt.Value is not null && Snapshot.Value is { IsLive: false } run && ReplayRun.Value == RunKey(run);

    public void Select(string? node, string? step = null)
    {
        Selected.Value = node;
        SelectedStep.Value = step;
        _onSelect?.Invoke(node);
        if (node is not null)
        {
            RevealChip();
        }
    }

    public void TogglePlay()
    {
        if (Playing.Peek())
        {
            Playing.Value = false;
            return;
        }

        if (!Replayable)
        {
            return;
        }

        if (ReplayAt.Peek() is null || ReplayRun.Peek() != RunKey(Snapshot.Value))
        {
            ReplayAt.Value = 0;
            ReplayRun.Value = RunKey(Snapshot.Value);
        }

        Playing.Value = true;
    }

    public void Scrub(double value)
    {
        if (!Replayable)
        {
            return;
        }

        Playing.Value = false;
        var duration = DurationMs();
        ReplayAt.Value = value >= SliderMax ? null : Math.Max(0, value) / SliderMax * duration;
        ReplayRun.Value = RunKey(Snapshot.Value);
    }

    private void OnTick()
    {
        if (_followNext is { } follow)
        {
            _followNext = null;
            Follow(follow, Snapshot.Value is { IsLive: true }, Layout.Value is { Vertical: true });
        }

        if (Snapshot.Value is { IsLive: true })
        {
            Now.Value = DateTimeOffset.UtcNow;
        }

        if (!Playing.Peek())
        {
            return;
        }

        if (!Replayable)
        {
            Playing.Value = false;
            return;
        }

        var speed = double.TryParse(Speed.Peek(), NumberStyles.Float, CultureInfo.InvariantCulture, out var s) ? s : 1;
        var next = (ReplayAt.Peek() ?? 0) + Tick * speed;
        if (next >= DurationMs())
        {
            ReplayAt.Value = null;
            Playing.Value = false;
        }
        else
        {
            ReplayAt.Value = next;
        }
    }
}
