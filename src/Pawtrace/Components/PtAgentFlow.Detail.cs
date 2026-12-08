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
        "transition-colors focus-visible:ring-[3px] focus-visible:ring-ring/50";

    private static string ChipState(ChatRunStepStatus status, bool selected) =>
        (status switch
        {
            ChatRunStepStatus.Running => "border-primary/60 bg-primary/5 text-foreground",
            ChatRunStepStatus.Error => "border-destructive/50 bg-destructive/5 text-foreground",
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

            return groups.Select(g => (g.Top + "|" + string.Join(",", g.Children), g.Top, (IReadOnlyList<string>)g.Children)).ToArray();
        }

        return When(
            () => view.Snapshot.Value is not null,
            () => Div(Attr("data-slot", "flow-steps"), Class("flex min-w-0 flex-col gap-2"),
                Div(Class("flex items-baseline justify-between gap-2"),
                    H3(Class("text-xs font-medium tracking-wide text-muted-foreground uppercase"), "Steps"),
                    Span(Class("text-xs text-muted-foreground"), Text(() => view.State.Value.VisibleSteps.Count == 0 ? "None yet" : "In the order they started"))),
                Ul(Attr("aria-label", "Steps of the run"), Class("flex min-w-0 flex-wrap items-center gap-1.5"),
                    Each(Groups, g => g.Key, g => g.Children.Count == 0
                        ? Li(Class("max-w-full min-w-0"), Chip(view, g.Top))
                        : Li(Attr("data-slot", "flow-step-group"), Class("flex max-w-full min-w-0 flex-wrap items-center gap-1 rounded-lg border border-dashed border-border p-1"),
                            Chip(view, g.Top),
                            Icon(BzGlyphs.ChevronRight, "size-3 shrink-0 text-muted-foreground"),
                            Spread(g.Children.Select(c => (Content)Chip(view, c)).ToArray()))))),
            () => Div(Class("hidden")));
    }

    private static Node Chip(FlowView view, string stepId)
    {
        FlowStep? Step() => view.State.Value.Run?.Find(stepId);
        ChatRunStepStatus Status() => Step() is { } s ? PtFormat.StatusAt(s, view.State.Value.At) : ChatRunStepStatus.Running;
        var first = Step()!;
        var mono = first.Kind == ChatRunStepKind.Tool;

        return Button(
            Attr("type", "button"),
            Attr("data-slot", "flow-step"),
            Attr("data-step-id", stepId),
            Attr("data-kind", first.Kind.ToString().ToLowerInvariant()),
            Attr("data-status", () => PtFormat.StatusName(Status())),
            Attr("aria-pressed", () => view.SelectedStep.Value == stepId ? "true" : "false"),
            Attr("aria-label", () => PtFormat.KindName(first.Kind) + " " + first.Name + ", " + PtFormat.StatusName(Status()) +
                (Step() is { } s && s.EndedBy(view.State.Value.At) ? ", " + FlowText.Duration(s.DurationAt(view.State.Value.At)) : "")),
            Class(() => ChipClasses + " " + ChipState(Status(), view.SelectedStep.Value == stepId)),
            OnClick(() => view.Select(view.State.Value.NodeOf(stepId) ?? FlowIds.Other, stepId)),
            Icon(PtFormat.KindIcon(first.Kind), "size-3.5 shrink-0 text-muted-foreground"),
            Span(Class(mono ? "min-w-0 max-w-56 truncate font-mono text-[11px]" : "min-w-0 max-w-56 truncate"), Attr("title", first.Name), first.Name),
            Span(Class("shrink-0 tabular-nums text-muted-foreground"), Text(() => Step() is { } s ? FlowText.Duration(s.DurationAt(view.State.Value.At)) : "")),
            Swap(() => PtFormat.StatusName(Status()), status => status switch
            {
                "running" => Icon(BzGlyphs.Loader2, "size-3 shrink-0 animate-spin text-primary motion-reduce:animate-none"),
                "failed" => Icon(BzGlyphs.AlertCircle, "size-3 shrink-0 text-destructive"),
                _ => Icon(BzGlyphs.Check, "size-3 shrink-0 text-muted-foreground"),
            }));
    }

    // ---- the detail pane --------------------------------------------------------------------------

    private static Node Detail(FlowView view) => Div(
        Attr("data-slot", "flow-detail"),
        Attr("data-node", () => view.Selected.Value),
        Class("flex min-w-0 flex-col gap-4 rounded-xl border border-border bg-card p-4 text-sm text-card-foreground"),
        Swap(() => view.Selected.Value ?? "", id => id.Length == 0 ? Summary(view) : NodeDetail(view, id)));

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
            P(Class("text-xs text-pretty text-muted-foreground"), "Select a node or a step to see how it is built and what it did."));
    }

    private static Node NodeDetail(FlowView view, string id)
    {
        var kind = KindOf(id);
        var blueprint = view.Blueprint;
        var info = kind == FlowNodeKind.SubAgentTool
            ? new NodeInfo(id.Substring(id.IndexOf("/tool:", StringComparison.Ordinal) + 6), "Tool of a sub-agent", "Tool", BzGlyphs.Tool, true, false)
            : NodeInfo.Of(blueprint, id, kind);
        FlowNodeState Node() => view.State.Value.Node(id);

        Content Badge() => Swap(
            () => view.State.Value.Run is null ? "none" : PtFormat.StateName(Node().State),
            state => state == "none"
                ? Span(Class("hidden"))
                : new BzBadge
                {
                    Variant = state switch { "active" => BadgeVariant.Default, "error" => BadgeVariant.Destructive, "done" => BadgeVariant.Secondary, _ => BadgeVariant.Outline },
                    Attributes = [Attr("data-slot", "flow-detail-state"), Class("shrink-0")],
                    ChildContent = new Slot(() => StateWords(Node().State, kind)),
                }.Render());

        return Div(Attr("data-slot", "flow-node-detail"), Class("flex min-w-0 flex-col gap-4"),
            Div(Class("flex min-w-0 items-start gap-3"),
                Span(Class("flex size-9 shrink-0 items-center justify-center rounded-lg bg-muted text-muted-foreground"), Icon(info.Icon, "size-4.5")),
                Div(Class("flex min-w-0 flex-1 flex-col gap-0.5"),
                    H2(Attr("data-slot", "flow-detail-title"), Class(info.Mono ? "truncate font-mono text-sm font-semibold" : "truncate text-base font-semibold"), info.Title),
                    Span(Class("text-xs text-muted-foreground"), info.KindLabel.TrimEnd(':'))),
                Badge(),
                new BzButton
                {
                    Variant = ButtonVariant.Ghost,
                    Size = ButtonSize.IconXs,
                    OnClick = () => view.Select(null),
                    Attributes = [Attr("data-slot", "flow-detail-close"), Attr("aria-label", "Close details"), Class("-me-1 shrink-0")],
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
                        Each(() => Node().Calls, c => c.Step.Id, c => CallCard(view, c.Step.Id, c.Role))),
                    () => P(Class("text-muted-foreground"), Text(() => view.State.Value.Finished ? "Not reached in this run." : "Not reached yet."))))));
    }

    private static Node ReplyFacts(FlowView view) => Div(Class("flex flex-col gap-1 text-muted-foreground"),
        Span(Text(() => view.State.Value.Run is { } run && run.FirstTextAt is { } first && first <= view.State.Value.At
            ? "First text after " + FlowText.Duration(first - run.StartedAt) + "."
            : "No text yet.")),
        Span(Class("text-pretty"), Text(() => view.State.Value.Run is { Error: { Length: > 0 } error } ? "Failed: " + error : view.State.Value.Finished ? "Delivered." : "")));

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
        ChatRunStepStatus Status() => Step() is { } s ? PtFormat.StatusAt(s, view.State.Value.At) : ChatRunStepStatus.Running;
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
            Attr("data-status", () => PtFormat.StatusName(Status())),
            Class(() => "flex min-w-0 flex-col gap-2 rounded-lg border p-3 " + (view.SelectedStep.Value == stepId ? "border-ring" : "border-border")),
            Div(Class("flex min-w-0 items-center gap-2"),
                Icon(PtFormat.KindIcon(first.Kind), "size-3.5 shrink-0 text-muted-foreground"),
                Span(Class(role == FlowCallRole.Call ? "min-w-0 flex-1 truncate text-xs font-medium" : "min-w-0 flex-1 truncate font-mono text-xs font-medium"), Heading()),
                Span(Attr("data-slot", "flow-call-status"), Class(() => Status() == ChatRunStepStatus.Error ? "shrink-0 text-xs font-medium text-destructive" : "shrink-0 text-xs text-muted-foreground"),
                    Text(() => Status() switch
                    {
                        ChatRunStepStatus.Running => role == FlowCallRole.Approval ? "Waiting" : "Running",
                        ChatRunStepStatus.Error => first.Kind == ChatRunStepKind.Custom ? "Blocked" : "Failed",
                        _ => first.Kind == ChatRunStepKind.Custom ? "Passed" : "Done",
                    }))),
            Span(Attr("data-slot", "flow-call-facts"), Class("text-xs tabular-nums text-muted-foreground"), Text(Facts)),
            When(() => Step()?.Input is { Length: > 0 }, () => CodeSection(role == FlowCallRole.Approval ? "Asked" : first.Kind == ChatRunStepKind.Tool ? "Arguments" : "Input",
                () => Step()?.Input, false, "flow-call-input")),
            When(
                () => Step() is { } s && s.EndedBy(view.State.Value.At) && s.Output is { Length: > 0 },
                () => CodeSection(Status() == ChatRunStepStatus.Error ? "Error" : role == FlowCallRole.Approval ? "Answer" : "Output",
                    () => Step()?.Output, Status() == ChatRunStepStatus.Error, "flow-call-output")));
    }
}
