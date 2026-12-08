// The canvas: the edges (SVG, under) and the node cards (HTML, over), placed by FlowLayout.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BlaizioNw.Ui;
using NetWasm.UI;
using static NetWasm.UI.Html;

namespace Pawtrace;

public sealed partial class PtAgentFlow
{
    internal const string NodeClasses =
        "pt-node absolute flex min-w-0 cursor-pointer flex-col overflow-hidden rounded-lg border text-start text-[13px] leading-snug " +
        "outline-none transition-[border-color,background-color,box-shadow] duration-200 hover:border-ring/60 " +
        "focus-visible:ring-[3px] focus-visible:ring-ring/50 scroll-my-16";

    // The look of each state. Without a run every node reads as built (no state).
    private static string StateClasses(FlowState state, bool hasRun, bool selected)
    {
        var look = !hasRun ? "border-border bg-card text-card-foreground" : state switch
        {
            FlowState.Active => "pt-pulse border-primary bg-primary/5 text-card-foreground",
            FlowState.Done => "border-border bg-card text-card-foreground",
            FlowState.Error => "border-destructive/60 bg-destructive/5 text-card-foreground",
            FlowState.Stopped => "border-dashed border-muted-foreground/50 bg-muted/40 text-card-foreground",
            FlowState.Rejected => "border-warning/60 bg-warning/5 text-card-foreground",
            _ => "border-border bg-card text-muted-foreground",
        };
        return selected ? look + " ring-2 ring-ring/40" : look;
    }

    private static Node Canvas(FlowView view, string ariaLabel)
    {
        var canvas = Div(
            Attr("data-slot", "flow-canvas"),
            Attr("role", "group"),
            Attr("aria-label", ariaLabel),
            Attr("data-layout", () => view.Layout.Value?.Mode ?? "horizontal"),
            Class("relative w-full min-w-0"),
            Style(() => "height:" + Px(view.Layout.Value?.Height ?? 320)),
            Edges(view),
            Each(() => (IReadOnlyList<FlowLayoutGroup>?)view.Layout.Value?.Groups ?? Array.Empty<FlowLayoutGroup>(), g => g.Id + "|" + g.Box, g => GroupFrame(g)),
            Each(() => (IReadOnlyList<FlowLayoutNode>?)view.Layout.Value?.Nodes ?? Array.Empty<FlowLayoutNode>(), n => n.Id, n => NodeCard(view, n.Id, n.Kind)));

        var hidden = true;
        OnResize(canvas, rect =>
        {
            var width = Math.Floor(rect.Width);
            if (!view.FixedWidth && width > 0 && Math.Abs(width - view.Width.Peek()) >= 1)
            {
                view.Width.Value = width;
            }

            // Back in view (its pane was hidden): catch up with the node the agent is in.
            if (hidden && width > 0)
            {
                view.Shown();
            }

            hidden = width <= 0;
        });

        return canvas;
    }

    // ---- edges ------------------------------------------------------------------------------------

    private static Node Edges(FlowView view)
    {
        FlowLayoutEdge? ActiveEdge()
        {
            if (view.State.Value.ActiveNodeId is not { } active || view.Layout.Value is not { } layout)
            {
                return null;
            }

            foreach (var edge in layout.Edges)
            {
                if (edge.To == active)
                {
                    return edge;
                }
            }

            return null;
        }

        return SvgEl("svg",
            Attr("xmlns", "http://www.w3.org/2000/svg"),
            Attr("data-slot", "flow-edges"),
            Attr("aria-hidden", "true"),
            Attr("focusable", "false"),
            Attr("width", () => Num(view.Layout.Value?.Width ?? 0)),
            Attr("height", () => Num(view.Layout.Value?.Height ?? 0)),
            Class("pointer-events-none absolute inset-0 overflow-visible"),
            Each(
                () => (IReadOnlyList<FlowLayoutEdge>?)view.Layout.Value?.Edges ?? Array.Empty<FlowLayoutEdge>(),
                e => e.From + ">" + e.To + "|" + e.Path,
                e => SvgEl("g",
                    Attr("data-slot", "flow-edge"),
                    Attr("data-from", e.From),
                    Attr("data-to", e.To),
                    SvgEl("path", Attr("d", e.Path), Attr("fill", "none"), Attr("stroke-width", "1.25"), Attr("stroke-linecap", "round"), Class("stroke-border")),
                    SvgEl("path", Attr("d", e.ArrowPath), Attr("fill", "none"), Attr("stroke-width", "1.25"), Attr("stroke-linecap", "round"), Attr("stroke-linejoin", "round"), Class("stroke-border")))),
            // The edge into the node the agent is in, over the others: primary, its dashes flowing.
            Swap(
                () => ActiveEdge() is { } e ? e.From + ">" + e.To + "|" + e.Path : "",
                key => ActiveEdge() is { } e && key.Length > 0
                    ? SvgEl("g",
                        Attr("data-slot", "flow-edge-active"),
                        Attr("data-to", e.To),
                        SvgEl("path", Attr("d", e.Path), Attr("fill", "none"), Attr("stroke-width", "1.75"), Attr("stroke-linecap", "round"), Class("pt-edge-flow stroke-primary")),
                        SvgEl("path", Attr("d", e.ArrowPath), Attr("fill", "none"), Attr("stroke-width", "1.75"), Attr("stroke-linecap", "round"), Attr("stroke-linejoin", "round"), Class("stroke-primary")))
                    : SvgEl("g", Attr("data-slot", "flow-edge-none"))));
    }

    private static string Num(double v) => Math.Round(v, 1).ToString("0.#", CultureInfo.InvariantCulture);

    private static Node GroupFrame(FlowLayoutGroup group) => Div(
        Attr("data-slot", "flow-group"),
        Attr("data-group", group.Id),
        Class("pointer-events-none absolute rounded-xl border border-dashed border-border bg-muted/30"),
        Style("left:" + Px(group.Box.X) + ";top:" + Px(group.Box.Y) + ";width:" + Px(group.Box.Width) + ";height:" + Px(group.Box.Height)),
        Div(Class("truncate px-2.5 pt-1.5 text-[11px] font-medium text-muted-foreground uppercase"), group.Label));

    // ---- nodes ------------------------------------------------------------------------------------

    private static Node NodeCard(FlowView view, string id, FlowNodeKind kind)
    {
        var info = NodeInfo.Of(view.Blueprint, id, kind);
        FlowNodeState Node() => view.State.Value.Node(id);
        bool HasRun() => view.State.Value.Run is not null;

        string Label()
        {
            var node = Node();
            var parts = new List<string> { info.KindLabel + " " + info.Title };
            if (HasRun())
            {
                parts.Add(StateWords(node.State, kind));
                if (node.CallCount > 0)
                {
                    parts.Add(node.CallCount == 1 ? "called once" : "called " + node.CallCount.ToString(CultureInfo.InvariantCulture) + " times");
                }
            }

            return string.Join(", ", parts);
        }

        Content body = kind switch
        {
            FlowNodeKind.Input or FlowNodeKind.Reply => Terminal(info, Node, HasRun),
            FlowNodeKind.Guardrail => Guard(info, Node, HasRun),
            FlowNodeKind.Agent => Agent(view, info),
            FlowNodeKind.SubAgent => SubAgent(view, info, id, Node, HasRun),
            _ => ToolLike(view, info, id, Node, HasRun),
        };

        var card = Button(
            Attr("type", "button"),
            Attr("data-slot", "flow-node"),
            Attr("data-node", id),
            Attr("data-kind", KindName(kind)),
            Attr("data-state", () => HasRun() ? PtFormat.StateName(Node().State) : "none"),
            Attr("data-count", () => Node().CallCount.ToString(CultureInfo.InvariantCulture)),
            Attr("aria-label", Label),
            Attr("aria-pressed", () => view.Selected.Value == id ? "true" : "false"),
            Class(() => NodeClasses + " " + StateClasses(Node().State, HasRun(), view.Selected.Value == id)),
            Style(() => view.Layout.Value?.Find(id) is { } n
                ? "left:" + Px(n.Box.X) + ";top:" + Px(n.Box.Y) + ";width:" + Px(n.Box.Width) + ";height:" + Px(n.Box.Height)
                : "display:none"),
            OnClick(() => view.Select(view.Selected.Peek() == id ? null : id)),
            body);
        view.NodeElements[id] = card;
        return card;
    }

    internal static string StateWords(FlowState state, FlowNodeKind kind) => state switch
    {
        FlowState.Active => kind == FlowNodeKind.Guardrail ? "checking" : "running now",
        FlowState.Done => kind == FlowNodeKind.Guardrail ? "passed" : "done",
        FlowState.Error => kind == FlowNodeKind.Guardrail ? "blocked" : "failed",
        FlowState.Stopped => "stopped",
        FlowState.Rejected => "rejected, not run",
        _ => "not reached",
    };

    private static string KindName(FlowNodeKind kind) => kind switch
    {
        FlowNodeKind.SubAgent => "sub-agent",
        FlowNodeKind.SubAgentTool => "sub-agent-tool",
        FlowNodeKind.DataSource => "data-source",
        _ => kind.ToString().ToLowerInvariant(),
    };

    // The marker in a card's corner: a spinner while active, a check when done, an alert on error.
    private static Content StateMark(Func<FlowNodeState> node, Func<bool> hasRun) => Swap(
        () => hasRun() ? PtFormat.StateName(node().State) : "none",
        state => state switch
        {
            "active" => Icon(BzGlyphs.Loader2, "size-3.5 shrink-0 animate-spin text-primary motion-reduce:animate-none"),
            "done" => Icon(BzGlyphs.Check, "size-3.5 shrink-0 text-muted-foreground"),
            "error" => Icon(BzGlyphs.AlertCircle, "size-3.5 shrink-0 text-destructive"),
            "stopped" => Icon(PtIcons.StopCircle, "size-3.5 shrink-0 text-muted-foreground"),
            "rejected" => Icon(PtIcons.Ban, "size-3.5 shrink-0 text-warning"),
            _ => Span(Class("hidden")),
        });

    /// <summary>
    /// A name that wraps rather than being cut: a code name breaks after '_', '.', '-' and '/' (each part
    /// an inline block, so the text copies as it is), a part too long for the line anywhere.
    /// </summary>
    internal static Content Name(string name, bool code) => code
        ? Spread(FlowLayout.BreakParts(name, words: false).Select(p => (Content)Span(Class("inline-block max-w-full [overflow-wrap:anywhere]"), p)).ToArray())
        : Text(name);

    private static Content CountBadge(Func<FlowNodeState> node) => When(
        () => node().CallCount > 0,
        () => Span(Attr("data-slot", "flow-node-count"), Class("shrink-0 rounded-full bg-muted px-1.5 text-[11px] leading-4 font-medium tabular-nums text-muted-foreground"),
            Text(() => "×" + node().CallCount.ToString(CultureInfo.InvariantCulture))));

    private static Node IconTile(Icon icon) =>
        Span(Class("flex size-6 shrink-0 items-center justify-center rounded-md bg-muted text-muted-foreground"), Icon(icon, "size-3.5"));

    private static Node Terminal(NodeInfo info, Func<FlowNodeState> node, Func<bool> hasRun) =>
        Div(Class("flex h-full min-w-0 items-center justify-center gap-1.5 px-2"),
            Swap(
                () => hasRun() ? PtFormat.StateName(node().State) : "none",
                state => Span(
                    Class(state == "done" ? "flex size-6 shrink-0 items-center justify-center rounded-md bg-muted text-foreground"
                        : state == "active" ? "flex size-6 shrink-0 items-center justify-center rounded-md bg-primary/10 text-primary"
                        : state == "error" ? "flex size-6 shrink-0 items-center justify-center rounded-md bg-destructive/10 text-destructive"
                        : "flex size-6 shrink-0 items-center justify-center rounded-md bg-muted text-muted-foreground"),
                    Icon(state == "done" ? BzGlyphs.Check : state == "error" ? BzGlyphs.AlertCircle : state == "stopped" ? PtIcons.StopCircle : info.Icon, "size-3.5"))),
            Span(Class("min-w-0 truncate font-medium"), info.Title));

    private static Node Guard(NodeInfo info, Func<FlowNodeState> node, Func<bool> hasRun) =>
        Div(Class("flex h-full min-w-0 items-center gap-2 px-2.5"),
            Swap(
                () => hasRun() && node().State == FlowState.Error ? "x" : hasRun() && node().State == FlowState.Done ? "check" : "plain",
                k => Icon(k == "x" ? PtIcons.ShieldX : k == "check" ? PtIcons.ShieldCheck : BzGlyphs.Shield,
                    k == "x" ? "size-4 shrink-0 text-destructive" : "size-4 shrink-0 text-muted-foreground")),
            Div(Class("flex min-w-0 flex-1 flex-col"),
                Span(Class("line-clamp-2 font-medium break-words"), Attr("title", info.Title), info.Title),
                When(() => hasRun() && node().State is FlowState.Done or FlowState.Error or FlowState.Stopped, () => Span(
                    Attr("data-slot", "flow-guard-result"),
                    Class(() => node().State == FlowState.Error ? "text-xs font-medium text-destructive" : "text-xs text-muted-foreground"),
                    Text(() => node().State switch { FlowState.Error => "blocked", FlowState.Stopped => "stopped", _ => "passed" })))),
            When(() => hasRun() && node().State == FlowState.Active, () => Icon(BzGlyphs.Loader2, "size-3.5 shrink-0 animate-spin text-primary motion-reduce:animate-none")));

    private static Node Agent(FlowView view, NodeInfo info)
    {
        var blueprint = view.Blueprint;
        FlowNodeState Node() => view.State.Value.Node(FlowIds.Agent);

        string Counters()
        {
            var state = view.State.Value;
            if (state.Run is null)
            {
                var parts = new List<string> { Plural(blueprint.Tools.Count, "tool") };
                if (blueprint.SubAgents.Count > 0)
                {
                    parts.Add(Plural(blueprint.SubAgents.Count, "sub-agent"));
                }

                parts.Add(Plural(blueprint.Guardrails.Count, "guardrail"));
                return string.Join(" · ", parts);
            }

            var node = Node();
            var text = Plural(node.CallCount, "call");
            if (node.InputTokens + node.OutputTokens > 0)
            {
                text += " · " + FlowText.Count(node.InputTokens) + " in · " + FlowText.Count(node.OutputTokens) + " out";
            }

            return text;
        }

        return Div(Class("flex h-full min-w-0 flex-col gap-2 p-3"),
            Div(Class("flex min-w-0 items-center gap-2"),
                Span(Class("flex size-7 shrink-0 items-center justify-center rounded-md bg-primary/10 text-primary"), Icon(BzGlyphs.Sparkles, "size-4")),
                Span(Class("min-w-0 flex-1 truncate text-sm font-semibold text-foreground"), info.Title),
                StateMark(Node, () => view.State.Value.Run is not null)),
            blueprint.Model is { Length: > 0 } model
                ? Div(Class("flex min-w-0 items-center gap-1.5"),
                    new BzBadge
                    {
                        Variant = BadgeVariant.Outline,
                        Attributes = [Attr("data-slot", "flow-agent-model"), Class("max-w-full font-mono text-[11px] font-normal")],
                        ChildContent = new Slot(() => model),
                    })
                : Spread(),
            blueprint.Instructions is { Length: > 0 } instructions
                ? Div(Attr("data-slot", "flow-agent-instructions"), Class("line-clamp-2 text-xs leading-relaxed text-muted-foreground"), instructions)
                : blueprint.Description is { Length: > 0 } description
                    ? Div(Class("line-clamp-2 text-xs leading-relaxed text-muted-foreground"), description)
                    : Spread(),
            Div(Attr("data-slot", "flow-agent-counters"), Class("mt-auto truncate border-t border-border pt-2 text-xs tabular-nums text-muted-foreground"), Text(Counters)));
    }

    private static Node ToolLike(FlowView view, NodeInfo info, string id, Func<FlowNodeState> node, Func<bool> hasRun)
    {
        bool Waiting()
        {
            var state = view.State.Value;
            return state.CurrentStep is { Kind: ChatRunStepKind.Approval } step && state.NodeOf(step.Id) == id;
        }

        bool Rejected() => hasRun() && node().State == FlowState.Rejected;

        return Div(Class("flex h-full min-w-0 flex-col gap-1 px-3 py-2.5"),
            Div(Class("flex min-w-0 items-start gap-2"),
                Icon(info.Icon, info.Mono ? "mt-px size-3.5 shrink-0 text-muted-foreground" : "mt-0.5 size-3.5 shrink-0 text-muted-foreground"),
                Span(Attr("data-slot", "flow-node-name"), Class(info.Mono ? "min-w-0 flex-1 line-clamp-3 font-mono text-xs leading-4 font-medium" : "min-w-0 flex-1 line-clamp-3 font-medium break-words"),
                    Attr("title", info.Title), Name(info.Title, info.Mono)),
                StateMark(node, hasRun)),
            Div(Class("truncate text-xs text-muted-foreground"), Attr("title", info.Subtitle), info.Subtitle),
            Div(Class("mt-auto flex min-w-0 items-center gap-1.5"),
                info.AsksFirst
                    ? Span(Attr("data-slot", "flow-asks-first"),
                        Class(() => Rejected()
                            ? "inline-flex min-w-0 items-center gap-1 rounded-full border border-warning/60 bg-warning/10 px-1.5 text-[11px] leading-4 font-medium text-foreground"
                            : "inline-flex min-w-0 items-center gap-1 rounded-full border border-border px-1.5 text-[11px] leading-4 text-muted-foreground"),
                        Icon(PtIcons.ShieldLock, "size-3 shrink-0"),
                        Span(Class("truncate"), Text(() => Waiting() ? "waiting for you" : Rejected() ? "rejected, not run" : "asks first")))
                    : Spread(),
                CountBadge(node),
                Span(Class("ms-auto shrink-0 text-[11px] tabular-nums text-muted-foreground"),
                    Text(() => node().CallCount > 0 ? FlowText.Duration(node().TotalDuration) : ""))));
    }

    private static Node SubAgent(FlowView view, NodeInfo info, string id, Func<FlowNodeState> node, Func<bool> hasRun)
    {
        var agent = view.Blueprint.FindSubAgent(info.Title);
        var tools = agent?.Tools ?? Array.Empty<AgentTool>();
        return Div(Class("flex h-full min-w-0 flex-col gap-1 px-3 py-2.5"),
            Div(Class("flex min-w-0 items-start gap-2"),
                Icon(PtIcons.Robot, "mt-0.5 size-3.5 shrink-0 text-muted-foreground"),
                Span(Attr("data-slot", "flow-node-name"), Class("min-w-0 flex-1 line-clamp-3 font-medium break-words"), Attr("title", info.Title), info.Title),
                StateMark(node, hasRun)),
            // The count on the second line, so it never cuts the name short.
            Div(Class("flex min-w-0 items-center gap-1.5"),
                Span(Class("min-w-0 flex-1 truncate text-xs text-muted-foreground"), Attr("title", info.Subtitle), info.Subtitle),
                CountBadge(node)),
            Ul(Class("mt-1.5 flex min-w-0 flex-col gap-0.5"), Attr("aria-label", "Its tools"),
                Spread(tools.Select(t => (Content)SubTool(view, info.Title, t)).ToArray())));
    }

    private static Node SubTool(FlowView view, string agent, AgentTool tool)
    {
        var id = FlowIds.SubAgentTool(agent, tool.Name);
        FlowNodeState Node() => view.State.Value.Node(id);
        bool HasRun() => view.State.Value.Run is not null;
        return Li(
            Attr("data-slot", "flow-sub-tool"),
            Attr("data-node", id),
            Attr("data-state", () => HasRun() ? PtFormat.StateName(Node().State) : "none"),
            Class(() => "flex min-h-[22px] min-w-0 items-center gap-1.5 rounded-md px-1.5 py-0.5 text-xs transition-colors " +
                (HasRun() && Node().State == FlowState.Active ? "bg-primary/10 text-foreground" : HasRun() && Node().State == FlowState.Idle ? "bg-muted/50 text-muted-foreground" : "bg-muted/50 text-foreground")),
            Icon(BzGlyphs.Tool, "size-3 shrink-0 text-muted-foreground"),
            Span(Attr("data-slot", "flow-node-name"), Class("min-w-0 flex-1 font-mono text-[11px] leading-[14px]"), Attr("title", tool.Name), Name(tool.Name, code: true)),
            StateMark(Node, HasRun));
    }

    /// <summary>What a node card and the detail pane say about a node.</summary>
    internal sealed record NodeInfo(string Title, string Subtitle, string KindLabel, Icon Icon, bool Mono, bool AsksFirst)
    {
        public static NodeInfo Of(AgentBlueprint blueprint, string id, FlowNodeKind kind)
        {
            switch (kind)
            {
                case FlowNodeKind.Input:
                    return new("Input", "The person's message", "Start:", PtIcons.Message, false, false);
                case FlowNodeKind.Reply:
                    return new("Reply", "What the person sees", "End:", PtIcons.Send, false, false);
                case FlowNodeKind.Agent:
                    return new(blueprint.Name, blueprint.Model ?? blueprint.Description ?? "Agent", "Agent", BzGlyphs.Sparkles, false, false);
                case FlowNodeKind.Guardrail:
                {
                    var name = id.Substring("guard:".Length);
                    var stage = blueprint.FindGuardrail(name)?.Stage ?? GuardrailStage.Input;
                    var label = stage switch { GuardrailStage.Output => "Output check", GuardrailStage.Tool => "Tool check", _ => "Input check" };
                    return new(name, label, label.Replace("check", "guardrail"), BzGlyphs.Shield, false, false);
                }

                case FlowNodeKind.Tool:
                {
                    var name = id.Substring("tool:".Length);
                    var tool = blueprint.FindTool(name);
                    return new(name, tool?.Description ?? "Tool", "Tool", BzGlyphs.Tool, true, tool?.RequiresApproval == true);
                }

                case FlowNodeKind.SubAgent:
                {
                    var name = id.Substring("sub:".Length);
                    var agent = blueprint.FindSubAgent(name);
                    return new(name, agent?.Description ?? agent?.Model ?? "Sub-agent", "Sub-agent", PtIcons.Robot, false, false);
                }

                case FlowNodeKind.DataSource:
                {
                    var name = id.Substring("data:".Length);
                    var source = blueprint.DataSources.FirstOrDefault(d => d.Name == name);
                    return new(name, source?.Description ?? "Data source", "Data source", PtIcons.Database, false, false);
                }

                case FlowNodeKind.Approval:
                    return new("Approval", "Asked the person", "Approval", PtIcons.Hand, false, false);
                default:
                    return new("Other steps", "Not in the blueprint", "Other", PtIcons.Puzzle, false, false);
            }
        }
    }
}
