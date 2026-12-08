// The agent flow view: how an agent is built (its blueprint, as a layered graph) and, with a run,
// where the agent is now and what each layer returned, live or replayed.
using System;
using System.Collections.Generic;
using System.Globalization;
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

    /// <summary>Called with the selected node's id (see <see cref="FlowIds"/>), or null when cleared.</summary>
    public Action<string?>? OnNodeSelect { get; set; }

    /// <summary>A fixed canvas width in pixels. 0 (the default) follows the element's width.</summary>
    public double CanvasWidth { get; set; }

    /// <summary>The accessible name of the canvas.</summary>
    public string AriaLabel { get; set; } = "Agent flow";

    internal const string RootClasses = "pt-agent-flow @container flex min-w-0 flex-col gap-4";

    protected override Node Build()
    {
        var blueprint = Blueprint ?? throw new InvalidOperationException("PtAgentFlow needs a Blueprint.");
        var view = new FlowView(blueprint, Run, Session, CanvasWidth, OnNodeSelect);

        return Div(
            Attr("data-slot", "agent-flow"),
            Attr("data-state", () => view.State.Value.Run is null ? "blueprint" : view.State.Value.Finished ? "finished" : "live"),
            Splat(Attributes, RootClasses),
            Div(Class("grid min-w-0 gap-4 @5xl:grid-cols-[minmax(0,1fr)_22rem] @5xl:items-start"),
                Div(Class("flex min-w-0 flex-col gap-3"),
                    StatusBar(view),
                    Replay(view),
                    Canvas(view, AriaLabel),
                    Steps(view)),
                Detail(view)));
    }

    // ---- the status line --------------------------------------------------------------------------

    private static Node StatusBar(FlowView view)
    {
        string Tone()
        {
            var state = view.State.Value;
            if (state.Run is null)
            {
                return "blueprint";
            }

            if (!state.Finished)
            {
                return state.CurrentStep?.Kind == ChatRunStepKind.Approval ? "waiting" : "active";
            }

            return state.Run.Error is { Length: > 0 } ? "error" : state.BlockedBy is not null ? "blocked" : "done";
        }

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

        return Div(
            Attr("data-slot", "flow-status-bar"),
            Class("flex min-w-0 flex-wrap items-center gap-x-3 gap-y-1"),
            Div(
                Attr("data-slot", "flow-status"),
                Attr("role", "status"),
                Attr("aria-live", "polite"),
                Attr("data-tone", Tone),
                Class("flex min-w-0 items-center gap-2 text-sm font-medium"),
                Swap(Tone, tone => tone switch
                {
                    "active" => Icon(BzGlyphs.Loader2, "size-4 shrink-0 animate-spin text-primary motion-reduce:animate-none"),
                    "waiting" => Icon(PtIcons.Hand, "size-4 shrink-0 text-primary"),
                    "done" => Icon(BzGlyphs.CircleCheck, "size-4 shrink-0 text-muted-foreground"),
                    "blocked" => Icon(PtIcons.ShieldX, "size-4 shrink-0 text-destructive"),
                    "error" => Icon(BzGlyphs.AlertCircle, "size-4 shrink-0 text-destructive"),
                    _ => Icon(PtIcons.Flow, "size-4 shrink-0 text-muted-foreground"),
                }),
                Span(Attr("data-slot", "flow-status-text"), Class("min-w-0 truncate"), Text(() => view.State.Value.Status))),
            Span(Attr("data-slot", "flow-status-meta"), Class("ms-auto min-w-0 truncate text-xs tabular-nums text-muted-foreground"), Text(Meta)));
    }

    // ---- replay -----------------------------------------------------------------------------------

    private static readonly Segment[] Speeds = [new("0.5", "0.5×"), new("1", "1×"), new("2", "2×"), new("4", "4×")];

    private static Content Replay(FlowView view) => When(
        () => view.Snapshot.Value is not null,
        () => Div(
            Attr("data-slot", "flow-replay"),
            Attr("data-replaying", () => view.ReplayAt.Value is null ? null : "true"),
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
                    Attributes = [Attr("data-slot", "flow-replay-slider")],
                }),
            Span(Attr("data-slot", "flow-replay-time"), Class("shrink-0 text-xs tabular-nums text-muted-foreground"),
                Text(() => view.Snapshot.Value is { IsLive: true } ? "Live" : FlowText.Seconds(view.PositionMs()) + " / " + FlowText.Seconds(view.DurationMs()))),
            new BzSegmentedControl
            {
                Options = Speeds,
                Value = view.Speed,
                Small = true,
                Label = "Replay speed",
                Attributes = [Attr("data-slot", "flow-replay-speed")],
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
    public const double SliderMax = 1000;
    private const int Tick = 50;
    private readonly Func<ChatRun?> _source;
    private readonly Action<string?>? _onSelect;

    public FlowView(AgentBlueprint blueprint, Prop<ChatRun?> run, ChatSession? session, double fixedWidth, Action<string?>? onSelect)
    {
        Blueprint = blueprint;
        _onSelect = onSelect;
        _source = () => run.Value ?? PtRuns.Latest(session);
        Width = new Signal<double>(fixedWidth);
        FixedWidth = fixedWidth > 0;

        Snapshot = new Computed<FlowRun?>(() => _source() is { } r ? FlowRun.From(r) : null);
        State = new Computed<AgentFlowState>(() =>
        {
            var snapshot = Snapshot.Value;
            DateTimeOffset? at = snapshot is not null && ReplayAt.Value is { } ms ? snapshot.StartedAt.AddMilliseconds(ms) : null;
            return AgentFlowState.Compute(blueprint, snapshot, at, Now.Value);
        });
        var layoutKey = new Computed<(double, bool, bool)>(() => (Width.Value, State.Value.HasGenericApproval, State.Value.HasOther));
        Layout = new Computed<FlowLayout?>(() => layoutKey.Value is var (w, approval, other) && w > 0 ? FlowLayout.Compute(blueprint, w, approval, other) : null);

        // A new run: back to following it, nothing picked in it.
        var runId = new Computed<string?>(() => _source()?.Id);
        _ = new Effect(() =>
        {
            _ = runId.Value;
            ReplayAt.Value = null;
            Playing.Value = false;
            SelectedStep.Value = null;
        });

        // The slider follows the replay (the end while following).
        _ = new Effect(() =>
        {
            var duration = DurationMs();
            var at = ReplayAt.Value;
            var value = at is { } ms && duration > 0 ? Math.Round(ms / duration * SliderMax) : SliderMax;
            if (Math.Abs(Slider.Peek() - value) > 0.5)
            {
                Slider.Value = value;
            }
        });

        // The clock while the run is live, and the replay while it plays.
        SetInterval(OnTick, Tick);
    }

    public AgentBlueprint Blueprint { get; }

    public bool FixedWidth { get; }

    public Signal<double> Width { get; }

    public Signal<DateTimeOffset> Now { get; } = new(DateTimeOffset.UtcNow);

    /// <summary>The replay's position in milliseconds from the run's start; null follows the run (live, or its end).</summary>
    public Signal<double?> ReplayAt { get; } = new(null);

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

    public double PositionMs() => ReplayAt.Value ?? DurationMs();

    public void Select(string? node, string? step = null)
    {
        Selected.Value = node;
        SelectedStep.Value = step;
        _onSelect?.Invoke(node);
    }

    public void TogglePlay()
    {
        if (Playing.Peek())
        {
            Playing.Value = false;
            return;
        }

        if (ReplayAt.Peek() is null)
        {
            ReplayAt.Value = 0;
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
        ReplayAt.Value = value >= SliderMax ? null : value / SliderMax * duration;
    }

    private void OnTick()
    {
        if (Snapshot.Value is { IsLive: true })
        {
            Now.Value = DateTimeOffset.UtcNow;
        }

        if (!Playing.Peek())
        {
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
