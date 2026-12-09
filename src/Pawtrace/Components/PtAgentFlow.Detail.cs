// The step strip under the canvas and the detail pane beside it (below it on a narrow screen).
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
    // ---- the step strip ---------------------------------------------------------------------------

    internal const string ChipClasses =
        "inline-flex h-7 max-w-full min-w-0 cursor-pointer items-center gap-1.5 rounded-md border px-2 text-xs outline-none " +
        "transition-colors focus-visible:ring-[3px] focus-visible:ring-ring/50 max-sm:snap-start pointer-coarse:h-10 pointer-coarse:px-2.5";

    // Below sm the strip is one row that scrolls sideways inside itself (snapping to the chips, the
    // end fading out, see .pt-step-strip); wider, the chips wrap.
    internal const string StripClasses =
        "pt-step-strip flex min-w-0 flex-wrap items-center gap-1.5 " +
        "max-sm:flex-nowrap max-sm:snap-x max-sm:snap-proximity max-sm:overflow-x-auto max-sm:overscroll-x-contain max-sm:scroll-smooth max-sm:scroll-ps-1 " +
        "max-sm:py-1 max-sm:ps-1 max-sm:pe-10 max-sm:-mx-1 max-sm:motion-reduce:scroll-auto";

    private static string ChipState(string state, bool selected) =>
        (state switch
        {
            "running" => "border-primary/60 bg-primary/5 text-foreground",
            "failed" => "border-destructive/50 bg-destructive/5 text-foreground",
            "stopped" => "border-dashed border-muted-foreground/50 bg-muted/40 text-foreground hover:bg-muted/70",
            "rejected" => "border-warning/60 bg-warning/5 text-foreground hover:bg-warning/10",
            _ => "border-border bg-card text-foreground hover:bg-muted/60",
        }) + (selected ? " ring-2 ring-ring/40" : "");

    private static Content Steps(FlowView view)
    {
        // The started steps in order; a step's descendants with it, in a group.
        IReadOnlyList<(string Key, string Top, IReadOnlyList<string> Children)> Groups()
        {
            var state = view.State.Value;
            if (state.Run is not { } run)
            {
                return Array.Empty<(string, string, IReadOnlyList<string>)>();
            }

            var visible = state.VisibleSteps;
            var ids = new HashSet<string>(visible.Select(s => s.Id));
            string TopOf(FlowStep step)
            {
                var current = step;
                for (var guard = 0; current.ParentId is { } parent && ids.Contains(parent) && guard < 32; guard++)
                {
                    current = run.Find(parent)!;
                }

                return current.Id;
            }

            var groups = new List<(string Top, List<string> Children)>();
            var index = new Dictionary<string, int>();
            foreach (var step in visible)
            {
                var top = TopOf(step);
                if (top == step.Id)
                {
                    index[top] = groups.Count;
                    groups.Add((top, new List<string>()));
                }
                else if (index.TryGetValue(top, out var i))
                {
                    groups[i].Children.Add(step.Id);
                }
            }

            // Keyed by the run too: runs reuse step ids ("c1"), and a chip reads its kind and name once.
            var runKey = FlowView.RunKey(run);
            return groups.Select(g => (runKey + "|" + g.Top + "|" + string.Join(",", g.Children), g.Top, (IReadOnlyList<string>)g.Children)).ToArray();
        }

        return When(
            () => view.Snapshot.Value is not null,
            () => Div(Attr("data-slot", "flow-steps"), Class("flex min-w-0 flex-col gap-2"),
                Div(Class("flex items-baseline justify-between gap-2"),
                    H3(Class("text-xs font-medium tracking-wide text-muted-foreground uppercase"), "Steps"),
                    Span(Class("text-xs text-muted-foreground"), Text(() => view.State.Value.VisibleSteps.Count == 0 ? (view.State.Value.Finished ? "None" : "None yet") : "In the order they started"))),
                Strip(view,
                    Each(Groups, g => g.Key, g => g.Children.Count == 0
                        ? Li(Class("max-w-full min-w-0 max-sm:shrink-0"), Chip(view, g.Top))
                        : Li(Attr("data-slot", "flow-step-group"), Class("flex max-w-full min-w-0 flex-wrap items-center gap-1 rounded-lg border border-dashed border-border p-1 max-sm:shrink-0 max-sm:flex-nowrap max-sm:snap-start"),
                            Chip(view, g.Top),
                            Icon(BzGlyphs.ChevronRight, "size-3 shrink-0 text-muted-foreground"),
                            Spread(g.Children.Select(c => (Content)Chip(view, c)).ToArray()))))),
            () => Div(Class("hidden")));
    }

    private static Node Strip(FlowView view, Content items)
    {
        var strip = Ul(Attr("data-slot", "flow-step-strip"), Attr("aria-label", "Steps of the run"), Class(StripClasses), items);
        view.Strip = strip;
        return strip;
    }

    private static Node Chip(FlowView view, string stepId)
    {
        FlowStep? Step() => view.State.Value.Run?.Find(stepId);
        string Status() => Step() is { } s ? PtFormat.StepState(s, view.State.Value.At) : "running";
        var first = Step()!;
        var mono = first.Kind == ChatRunStepKind.Tool;

        // Marked when it is the selected step, or a step of the selected node while no step is.
        bool Selected() => view.SelectedStep.Value is { } step
            ? step == stepId
            : view.Selected.Value is { } node && view.State.Value.NodeOf(stepId) is { } own && (own == node || own.StartsWith(node + "/", StringComparison.Ordinal));

        var chip = Button(
            Attr("type", "button"),
            Attr("data-slot", "flow-step"),
            Attr("data-step-id", stepId),
            Attr("data-kind", first.Kind.ToString().ToLowerInvariant()),
            Attr("data-status", Status),
            Attr("aria-pressed", () => Selected() ? "true" : "false"),
            Attr("aria-label", () => PtFormat.KindName(first.Kind) + " " + first.Name + ", " + Status() +
                (Step() is { } s && s.EndedBy(view.State.Value.At) ? ", " + FlowText.Duration(s.DurationAt(view.State.Value.At)) : "")),
            Class(() => ChipClasses + " " + ChipState(Status(), Selected())),
            OnClick(() => view.Select(view.State.Value.NodeOf(stepId) ?? FlowIds.Other, stepId)),
            Icon(PtFormat.KindIcon(first.Kind), "size-3.5 shrink-0 text-muted-foreground"),
            Span(Class(mono ? "min-w-0 max-w-56 truncate font-mono text-[11px]" : "min-w-0 max-w-56 truncate"), Attr("title", first.Name), first.Name),
            Span(Class("shrink-0 tabular-nums text-muted-foreground"), Text(() => Step() is { } s ? FlowText.Duration(s.DurationAt(view.State.Value.At)) : "")),
            Swap(Status, status => status switch
            {
                "running" => Icon(BzGlyphs.Loader2, "size-3 shrink-0 animate-spin text-primary motion-reduce:animate-none"),
                "failed" => Icon(BzGlyphs.AlertCircle, "size-3 shrink-0 text-destructive"),
                "stopped" => Icon(PtIcons.StopCircle, "size-3 shrink-0 text-muted-foreground"),
                "rejected" => Icon(PtIcons.Ban, "size-3 shrink-0 text-warning"),
                _ => Icon(BzGlyphs.Check, "size-3 shrink-0 text-muted-foreground"),
            }));
        view.ChipElements[stepId] = chip;
        return chip;
    }

    // ---- the detail pane --------------------------------------------------------------------------

    // Beside the canvas (under it on a narrow element); while details open in the sheet, it keeps the summary.
    private static Node Detail(FlowView view) => Div(
        Attr("data-slot", "flow-detail"),
        Attr("data-node", () => view.SheetMode.Value ? null : view.Selected.Value),
        Class("flex min-w-0 flex-col gap-4 rounded-xl border border-border bg-card p-4 text-sm text-card-foreground"),
        Swap(() => view.SheetMode.Value ? "" : view.Selected.Value ?? "", id => id.Length == 0 ? Summary(view) : NodeDetail(view, id)));

    // On a narrow viewport: the selected node's details in a bottom sheet, dismissed by its close
    // button, the overlay, Escape or a swipe down. Its header (the node, its state and the close button)
    // stays put while the details scroll under it.
    private static Node DetailSheet(FlowView view)
    {
        string Id() => view.SheetNode.Value ?? "";
        NodeInfo Info() => InfoOf(view.Blueprint, Id());

        return new BzDrawer
        {
            Open = view.SheetOpen,
            OnOpenChange = open =>
            {
                if (!open && view.Selected.Peek() is not null)
                {
                    view.Select(null);
                }
            },
            ChildContent = new Slot(() => new BzDrawerContent
            {
                Side = PanelSide.Bottom,
                ShowCloseButton = false,
                Attributes = [Attr("data-slot", "flow-detail-sheet"), Class("pt-detail-sheet max-h-[85dvh]! gap-0 text-card-foreground sm:mx-auto sm:max-w-2xl")],
                ChildContent = new Slot(() => new Content[]
                {
                    Div(
                        Attr("data-slot", "flow-detail-sheet-header"),
                        Class("flex min-w-0 shrink-0 items-center gap-3 border-b border-border ps-4 pe-2 pt-2 pb-2"),
                        Swap(() => Id(), id => id.Length == 0
                            ? Span(Class("hidden"))
                            : Span(Class("flex size-9 shrink-0 items-center justify-center rounded-lg bg-muted text-muted-foreground"), Icon(InfoOf(view.Blueprint, id).Icon, "size-4.5"))),
                        Div(Class("flex min-w-0 flex-1 flex-col gap-0.5"),
                            new BzDrawerTitle
                            {
                                Attributes =
                                [
                                    Attr("data-slot", "flow-detail-title"),
                                    Class(() => Id().Length > 0 && Info().Mono ? "truncate font-mono text-sm font-semibold" : "truncate text-base font-semibold"),
                                ],
                                ChildContent = new Slot(() => Text(() => Id().Length > 0 ? Info().Title : "Details")),
                            },
                            Span(Class("truncate text-xs text-muted-foreground"), Text(() => Id().Length > 0 ? Info().KindLabel.TrimEnd(':') : ""))),
                        Swap(() => Id(), id => id.Length == 0 ? Span(Class("hidden")) : StateBadge(view, id, KindOf(id))),
                        new BzDrawerClose
                        {
                            Variant = ButtonVariant.Ghost,
                            Size = ButtonSize.Icon,
                            Attributes = [Attr("data-slot", "flow-detail-sheet-close"), Attr("aria-label", "Close details"), Class("size-11 shrink-0 rounded-full")],
                            ChildContent = new Slot(() => Icon(BzGlyphs.X, "size-5")),
                        }),
                    Div(
                        Attr("data-slot", "flow-detail"),
                        Attr("data-node", () => view.SheetNode.Value),
                        Class("min-h-0 flex-1 overflow-y-auto overscroll-contain px-4 pt-3 pb-[max(1.25rem,env(safe-area-inset-bottom))] text-sm"),
                        Swap(() => Id(), id => id.Length == 0 ? Span(Class("hidden")) : NodeDetail(view, id, sheet: true))),
                }),
            }),
        }.Render();
    }

    private static NodeInfo InfoOf(AgentBlueprint blueprint, string id)
    {
        var kind = KindOf(id);
        return kind == FlowNodeKind.SubAgentTool
            ? new NodeInfo(id.Substring(id.IndexOf("/tool:", StringComparison.Ordinal) + 6), "Tool of a sub-agent", "Tool", BzGlyphs.Tool, true, false)
            : NodeInfo.Of(blueprint, id, kind);
    }

    // The node's state in the run, as a badge (nothing without a run).
    private static Node StateBadge(FlowView view, string id, FlowNodeKind kind)
    {
        FlowNodeState Node() => view.State.Value.Node(id);
        return Span(Class("contents"), Swap(
            () => view.State.Value.Run is null ? "none" : PtFormat.StateName(Node().State),
            state => state == "none"
                ? Span(Class("hidden"))
                : new BzBadge
                {
                    Variant = state switch { "active" => BadgeVariant.Default, "error" => BadgeVariant.Destructive, "done" => BadgeVariant.Secondary, "rejected" => BadgeVariant.Warning, _ => BadgeVariant.Outline },
                    Attributes = [Attr("data-slot", "flow-detail-state"), Class("shrink-0")],
                    ChildContent = new Slot(() => StateWords(Node().State, kind)),
                }.Render()));
    }

    private static string TitleOf(AgentBlueprint blueprint, string id)
    {
        var kind = KindOf(id);
        return kind == FlowNodeKind.SubAgentTool ? id.Substring(id.IndexOf("/tool:", StringComparison.Ordinal) + 6) : NodeInfo.Of(blueprint, id, kind).Title;
    }

    internal static FlowNodeKind KindOf(string id) =>
        id == FlowIds.Input ? FlowNodeKind.Input
        : id == FlowIds.Reply ? FlowNodeKind.Reply
        : id == FlowIds.Agent ? FlowNodeKind.Agent
        : id == FlowIds.Approval ? FlowNodeKind.Approval
        : id.StartsWith("guard:", StringComparison.Ordinal) ? FlowNodeKind.Guardrail
        : id.StartsWith("tool:", StringComparison.Ordinal) ? FlowNodeKind.Tool
        : id.StartsWith("sub:", StringComparison.Ordinal) ? (id.Contains("/tool:") ? FlowNodeKind.SubAgentTool : FlowNodeKind.SubAgent)
        : id.StartsWith("data:", StringComparison.Ordinal) ? FlowNodeKind.DataSource
        : FlowNodeKind.Other;

    private static Node SectionTitle(string text) =>
        H3(Class("text-xs font-medium tracking-wide text-muted-foreground uppercase"), text);

    private static Node Summary(FlowView view)
    {
        var blueprint = view.Blueprint;
        Node Row(string term, Func<string> value, string slot) =>
            Div(Class("flex min-w-0 items-baseline justify-between gap-3 border-b border-border py-1.5 last:border-b-0"),
                Span(Class("text-muted-foreground"), term),
                Span(Attr("data-slot", slot), Class("min-w-0 truncate text-end tabular-nums"), Text(value)));

        int Calls(ChatRunStepKind kind) => view.State.Value.VisibleSteps.Count(s => s.Kind == kind);

        return Div(Attr("data-slot", "flow-summary"), Class("flex min-w-0 flex-col gap-4"),
            Div(Class("flex min-w-0 items-start gap-3"),
                Span(Class("flex size-9 shrink-0 items-center justify-center rounded-lg bg-primary/10 text-primary"), Icon(BzGlyphs.Sparkles, "size-4.5")),
                Div(Class("flex min-w-0 flex-col gap-0.5"),
                    H2(Class("truncate text-base font-semibold"), blueprint.Name),
                    blueprint.Description is { Length: > 0 } d ? P(Class("text-pretty text-muted-foreground"), d) : Spread())),
            Div(Class("flex flex-col"),
                SectionTitle("How it is built"),
                Div(Class("mt-1 flex flex-col"),
                    blueprint.Model is { Length: > 0 } model ? Row("Model", () => model, "summary-model") : Spread(),
                    Row("Tools", () => blueprint.Tools.Count.ToString(CultureInfo.InvariantCulture) +
                        (blueprint.Tools.Count(t => t.RequiresApproval) is var asks and > 0 ? " (" + asks.ToString(CultureInfo.InvariantCulture) + " asks first)" : ""), "summary-tools"),
                    Row("Guardrails", () => blueprint.Guardrails.Count(g => g.Stage != GuardrailStage.Output).ToString(CultureInfo.InvariantCulture) + " in · " +
                        blueprint.Guardrails.Count(g => g.Stage == GuardrailStage.Output).ToString(CultureInfo.InvariantCulture) + " out", "summary-guardrails"),
                    blueprint.SubAgents.Count > 0 ? Row("Sub-agents", () => string.Join(", ", blueprint.SubAgents.Select(a => a.Name)), "summary-subagents") : Spread(),
                    blueprint.DataSources.Count > 0 ? Row("Data sources", () => string.Join(", ", blueprint.DataSources.Select(a => a.Name)), "summary-data") : Spread())),
            When(() => view.Snapshot.Value is not null, () => Div(Class("flex flex-col"),
                SectionTitle("This run"),
                Div(Class("mt-1 flex flex-col"),
                    Row("Status", () => view.State.Value.Status, "summary-status"),
                    When(() => view.State.Value.RejectedNodes.Count > 0, () => Row("Not run", () => string.Join(", ", view.State.Value.RejectedNodes.Select(id => TitleOf(blueprint, id))) + " (rejected)", "summary-not-run")),
                    Row("Steps", () => view.State.Value.VisibleSteps.Count.ToString(CultureInfo.InvariantCulture), "summary-steps"),
                    Row("Model calls", () => Calls(ChatRunStepKind.Model).ToString(CultureInfo.InvariantCulture), "summary-model-calls"),
                    Row("Tool calls", () => Calls(ChatRunStepKind.Tool).ToString(CultureInfo.InvariantCulture), "summary-tool-calls"),
                    Row("Tokens", () =>
                    {
                        var state = view.State.Value;
                        var ended = state.VisibleSteps.Where(s => s.EndedBy(state.At)).ToArray();
                        var (i, o) = (ended.Sum(s => s.InputTokens ?? 0), ended.Sum(s => s.OutputTokens ?? 0));
                        return i + o == 0 ? "None reported" : FlowText.Count(i) + " in · " + FlowText.Count(o) + " out";
                    }, "summary-tokens")))),
            When(() => view.State.Value.RejectedNodes.Count > 0, () => Div(Attr("data-slot", "summary-rejected-note"),
                Class("flex min-w-0 items-start gap-2 rounded-lg border border-warning/50 bg-warning/5 px-2.5 py-2 text-xs text-pretty"),
                Icon(PtIcons.Ban, "mt-px size-3.5 shrink-0 text-warning"),
                Span(Class("min-w-0"), Text(() => "The person rejected the approval, so " +
                    string.Join(" and ", view.State.Value.RejectedNodes.Select(id => TitleOf(blueprint, id))) + " was not executed.")))),
            When(() => view.State.Value.Stopped, () => Div(Attr("data-slot", "summary-stopped-note"),
                Class("flex min-w-0 items-start gap-2 rounded-lg border border-dashed border-muted-foreground/50 bg-muted/40 px-2.5 py-2 text-xs text-pretty"),
                Icon(PtIcons.StopCircle, "mt-px size-3.5 shrink-0 text-muted-foreground"),
                Span(Class("min-w-0"), "Stopped by the person. Steps that were running then are marked stopped: they did not finish, and did not fail."))),
            P(Class("text-xs text-pretty text-muted-foreground"), "Select a node or a step to see how it is built and what it did."));
    }

    // A node's details. In the sheet its header row is the sheet's own (it stays while this scrolls).
    private static Node NodeDetail(FlowView view, string id, bool sheet = false)
    {
        var kind = KindOf(id);
        var blueprint = view.Blueprint;
        var info = InfoOf(blueprint, id);
        FlowNodeState Node() => view.State.Value.Node(id);

        return Div(Attr("data-slot", "flow-node-detail"), Class("flex min-w-0 flex-col gap-4"),
            sheet ? Spread() : Div(Class("flex min-w-0 items-center gap-3"),
                Span(Class("flex size-9 shrink-0 items-center justify-center rounded-lg bg-muted text-muted-foreground"), Icon(info.Icon, "size-4.5")),
                Div(Class("flex min-w-0 flex-1 flex-col gap-0.5"),
                    H2(Attr("data-slot", "flow-detail-title"), Class(info.Mono ? "truncate font-mono text-sm font-semibold" : "truncate text-base font-semibold"), info.Title),
                    Span(Class("text-xs text-muted-foreground"), info.KindLabel.TrimEnd(':'))),
                StateBadge(view, id, kind),
                new BzButton
                {
                    Variant = ButtonVariant.Ghost,
                    Size = ButtonSize.IconXs,
                    OnClick = () => view.Select(null),
                    Attributes = [Attr("data-slot", "flow-detail-close"), Attr("aria-label", "Close details"), Class("-me-1 shrink-0 pointer-coarse:size-10")],
                    ChildContent = new Slot(() => Icon(BzGlyphs.X, "size-3.5")),
                }),
            Div(Attr("data-slot", "flow-detail-built"), Class("flex min-w-0 flex-col gap-2"),
                SectionTitle("How it is built"),
                Built(blueprint, id, kind)),
            When(() => view.Snapshot.Value is not null, () => Div(Attr("data-slot", "flow-detail-run"), Class("flex min-w-0 flex-col gap-2"),
                Div(Class("flex items-baseline justify-between gap-2"),
                    SectionTitle("In this run"),
                    Span(Class("text-xs tabular-nums text-muted-foreground"), Text(() => Node().CallCount > 0
                        ? Plural(Node().CallCount, "call") + " · " + FlowText.Duration(Node().TotalDuration)
                        : ""))),
                When(
                    () => Node().Calls.Count > 0 || kind is FlowNodeKind.Input or FlowNodeKind.Reply,
                    () => Div(Class("flex min-w-0 flex-col gap-2"),
                        kind == FlowNodeKind.Reply ? ReplyFacts(view) : kind == FlowNodeKind.Input ? Span(Class("text-muted-foreground"), "The run started here.") : Spread(),
                        Each(() => Node().Calls, c => FlowView.RunKey(view.State.Value.Run) + "|" + c.Step.Id, c => CallCard(view, c.Step.Id, c.Role))),
                    () => P(Class("text-muted-foreground"), Text(() => view.State.Value.Finished ? "Not reached in this run." : "Not reached yet."))))));
    }

    private static Node ReplyFacts(FlowView view) => Div(Class("flex flex-col gap-1 text-muted-foreground"),
        Span(Text(() => view.State.Value.Run is { } run && run.FirstTextAt is { } first && first <= view.State.Value.At
            ? "First text after " + FlowText.Duration(first - run.StartedAt) + "."
            : "No text yet.")),
        Span(Class("text-pretty"), Text(() => view.State.Value.Run is { Error: { Length: > 0 } error } ? "Failed: " + error
            : view.State.Value.Stopped ? "Stopped by the person: what had arrived was kept."
            : view.State.Value.Finished ? "Delivered." : "")));

    private static Node Paragraph(string? text) => text is { Length: > 0 } ? P(Class("text-pretty text-muted-foreground"), text) : Span(Class("hidden"));

    private static Node Fact(Icon icon, string text, string? slot = null) =>
        Div(slot is null ? Spread() : Attr("data-slot", slot), Class("flex min-w-0 items-start gap-2 rounded-lg border border-border px-2.5 py-2 text-xs text-pretty"),
            Icon(icon, "mt-px size-3.5 shrink-0 text-muted-foreground"), Span(Class("min-w-0"), text));

    private static Node Prose(string text, string slot) =>
        Div(Attr("data-slot", slot), Class("max-h-72 overflow-auto rounded-lg border border-border bg-muted/40 px-3 py-2.5 text-xs leading-relaxed whitespace-pre-wrap"), text);

    private static Node Built(AgentBlueprint blueprint, string id, FlowNodeKind kind)
    {
        switch (kind)
        {
            case FlowNodeKind.Agent:
                return Div(Class("flex min-w-0 flex-col gap-2"),
                    Paragraph(blueprint.Description),
                    blueprint.Model is { Length: > 0 } model ? Fact(BzGlyphs.Sparkles, "Runs on " + model + ".") : Spread(),
                    blueprint.Instructions is { Length: > 0 } instructions
                        ? Div(Class("flex min-w-0 flex-col gap-1"), Span(Class("text-xs font-medium"), "Instructions"), Prose(instructions, "flow-detail-instructions"))
                        : Spread(),
                    Fact(BzGlyphs.Tool, Plural(blueprint.Tools.Count, "tool") + ", " + Plural(blueprint.Guardrails.Count, "guardrail") + ", " + Plural(blueprint.SubAgents.Count, "sub-agent") + "."));
            case FlowNodeKind.Tool:
            {
                var tool = blueprint.FindTool(id.Substring(5));
                return Div(Class("flex min-w-0 flex-col gap-2"),
                    Paragraph(tool?.Description),
                    tool?.RequiresApproval == true
                        ? Fact(PtIcons.ShieldLock, "Asks first: the agent waits for the person to approve before this tool runs.", "flow-detail-approval-rule")
                        : Fact(BzGlyphs.Tool, "Runs without asking."),
                    tool?.ParametersJson is { Length: > 0 } json ? CodeSection("Parameters", () => json, false, "flow-detail-parameters") : Spread());
            }

            case FlowNodeKind.Guardrail:
            {
                var guardrail = blueprint.FindGuardrail(id.Substring(6));
                var stage = guardrail?.Stage switch
                {
                    GuardrailStage.Output => "Checks the reply before the person sees it.",
                    GuardrailStage.Tool => "Checks a tool's arguments or result.",
                    _ => "Checks the person's message before the model sees it.",
                };
                return Div(Class("flex min-w-0 flex-col gap-2"),
                    Fact(BzGlyphs.Shield, stage),
                    guardrail?.Description is { Length: > 0 } rule
                        ? Div(Class("flex min-w-0 flex-col gap-1"), Span(Class("text-xs font-medium"), "Rule"), Prose(rule, "flow-detail-rule"))
                        : Spread());
            }

            case FlowNodeKind.SubAgent:
            {
                var agent = blueprint.FindSubAgent(id.Substring(4));
                return Div(Class("flex min-w-0 flex-col gap-2"),
                    Paragraph(agent?.Description),
                    agent?.Model is { Length: > 0 } agentModel ? Fact(BzGlyphs.Sparkles, "Runs on " + agentModel + ".") : Spread(),
                    agent?.Instructions is { Length: > 0 } agentInstructions ? Prose(agentInstructions, "flow-detail-instructions") : Spread(),
                    Ul(Class("flex min-w-0 flex-col gap-1"), Spread((agent?.Tools ?? Array.Empty<AgentTool>()).Select(t => (Content)Li(
                        Class("flex min-w-0 flex-col rounded-lg border border-border px-2.5 py-1.5"),
                        Span(Class("truncate font-mono text-xs font-medium"), t.Name),
                        t.Description is { Length: > 0 } d ? Span(Class("text-xs text-muted-foreground"), d) : Spread())).ToArray())));
            }

            case FlowNodeKind.SubAgentTool:
            {
                var slash = id.IndexOf("/tool:", StringComparison.Ordinal);
                var tool = blueprint.FindSubAgent(id.Substring(4, slash - 4))?.FindTool(id.Substring(slash + 6));
                return Paragraph(tool?.Description ?? "A tool of a sub-agent.");
            }

            case FlowNodeKind.DataSource:
                return Paragraph(blueprint.DataSources.FirstOrDefault(d => FlowIds.DataSource(d.Name) == id)?.Description ?? "A data source.");
            case FlowNodeKind.Input:
                return Paragraph("Where a run starts: the person's message. The input guardrails check it before the model sees it.");
            case FlowNodeKind.Reply:
                return Paragraph("Where a run ends: what the person sees. The output guardrails check it first.");
            case FlowNodeKind.Approval:
                return Paragraph("An approval the agent asked for that no tool in the blueprint claims.");
            default:
                return Paragraph("Steps the blueprint does not name. They are listed here so nothing is hidden.");
        }
    }

    internal static Node CodeSection(string label, Func<string?> code, bool error, string slot)
    {
        var json = PtFormat.IsJson(code());
        var source = code;
        code = () => PtFormat.Clip(source());
        return Div(Attr("data-slot", slot), Class("flex min-w-0 flex-col gap-1"),
            Span(Class("text-xs font-medium"), label),
            new BzCodeBlock
            {
                Size = CodeBlockSize.Sm,
                DefaultWrap = true,
                Variant = error ? CodeBlockVariant.Destructive : CodeBlockVariant.Default,
                ChildContent = new Slot(() => new BzCodeBlockContent
                {
                    Code = new Prop<string?>(code),
                    Language = json ? "json" : null,
                    Attributes = [Class("max-h-60 px-3 py-2")],
                }),
            }.Render());
    }

    private static Node CallCard(FlowView view, string stepId, FlowCallRole role)
    {
        FlowStep? Step() => view.State.Value.Run?.Find(stepId);
        string Status() => Step() is { } s ? PtFormat.StepState(s, view.State.Value.At) : "running";
        var first = Step()!;

        string Heading() => role switch
        {
            FlowCallRole.Approval => "Approval: " + first.Name,
            FlowCallRole.Child => PtFormat.KindName(first.Kind) + ": " + first.Name,
            _ => first.Kind == ChatRunStepKind.Custom && view.State.Value.NodeOf(stepId) is { } n && n.StartsWith("guard:", StringComparison.Ordinal) ? "Check" : PtFormat.KindName(first.Kind),
        };

        string Facts()
        {
            if (Step() is not { } s)
            {
                return "";
            }

            var at = view.State.Value.At;
            var parts = new List<string> { "at " + FlowText.Seconds((s.StartedAt - view.State.Value.Run!.StartedAt).TotalMilliseconds) };
            parts.Add(FlowText.Duration(s.DurationAt(at)) + (s.RunningAt(at) ? " so far" : ""));
            if (s.EndedBy(at) && (s.InputTokens ?? 0) + (s.OutputTokens ?? 0) > 0)
            {
                parts.Add(FlowText.Count(s.InputTokens ?? 0) + " in · " + FlowText.Count(s.OutputTokens ?? 0) + " out");
            }

            return string.Join(" · ", parts);
        }

        return Div(
            Attr("data-slot", "flow-call"),
            Attr("data-step-id", stepId),
            Attr("data-status", Status),
            Class(() => "flex min-w-0 flex-col gap-2 rounded-lg border p-3 " + (view.SelectedStep.Value == stepId ? "border-ring" : "border-border")),
            Div(Class("flex min-w-0 items-center gap-2"),
                Icon(PtFormat.KindIcon(first.Kind), "size-3.5 shrink-0 text-muted-foreground"),
                Span(Class(role == FlowCallRole.Call ? "min-w-0 flex-1 truncate text-xs font-medium" : "min-w-0 flex-1 truncate font-mono text-xs font-medium"), Heading()),
                Span(Attr("data-slot", "flow-call-status"),
                    Class(() => Status() switch
                    {
                        "failed" => "shrink-0 text-xs font-medium text-destructive",
                        "rejected" => "inline-flex shrink-0 items-center gap-1 text-xs font-medium text-foreground",
                        _ => "inline-flex shrink-0 items-center gap-1 text-xs text-muted-foreground",
                    }),
                    Swap(Status, status => status switch
                    {
                        "rejected" => Icon(PtIcons.Ban, "size-3 shrink-0 text-warning"),
                        "stopped" => Icon(PtIcons.StopCircle, "size-3 shrink-0"),
                        _ => Span(Class("hidden")),
                    }),
                    Text(() => PtFormat.StepWords(Status(), first.Kind)))),
            Span(Attr("data-slot", "flow-call-facts"), Class("text-xs tabular-nums text-muted-foreground"), Text(Facts)),
            When(() => Step()?.Input is { Length: > 0 }, () => CodeSection(role == FlowCallRole.Approval ? "Asked" : first.Kind == ChatRunStepKind.Tool ? "Arguments" : "Input",
                () => Step()?.Input, false, "flow-call-input")),
            When(
                () => Step() is { } s && s.EndedBy(view.State.Value.At) && s.Output is { Length: > 0 },
                () => CodeSection(Status() == "failed" ? "Error" : role == FlowCallRole.Approval ? "Answer" : "Output",
                    () => Step()?.Output, Status() == "failed", "flow-call-output")),
            When(() => Status() == "rejected", () => P(Attr("data-slot", "flow-call-note"), Class("text-xs text-pretty text-muted-foreground"),
                "The person said no, so the tool did not run.")),
            When(() => Status() == "stopped", () => P(Attr("data-slot", "flow-call-note"), Class("text-xs text-pretty text-muted-foreground"),
                first.Kind == ChatRunStepKind.Approval ? "The run ended before the person answered." : "Cut short when the person stopped the run: it did not finish.")));
    }
}
