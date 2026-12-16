// A run opened from the AI usage dashboard: its figures, its error, and its steps in the run inspector
// (beside the agent's flow when its blueprint is known). A dialog on a wide screen, a full-height sheet
// on a phone.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BlaizioNw;
using BlaizioNw.Ui;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using Pawtrace.Usage;
using static NetWasm.UI.Html;

namespace Pawtrace.Views;

public sealed partial class PtAiUsage
{
    private Node Inspector(UsageState s)
    {
        var blueprints = Blueprints;
        return Div(Class("contents"),
            new BzDialog
            {
                Open = s.DialogOpen,
                ChildContent = new Slot(() => new BzDialogContent
                {
                    CloseLabel = "Close",
                    Attributes =
                    [
                        Attr("data-slot", "usage-run-dialog"),
                        Class("pt-usage-run flex h-[min(88dvh,52rem)]! w-[min(72rem,calc(100vw-3rem))]! max-w-none! flex-col gap-0! overflow-hidden p-0! [&_.bz-dialog-close]:top-3.5 [&_.bz-dialog-close]:end-3.5"),
                    ],
                    ChildContent = new Slot(() => new Content[] { RunHeader(s, sheet: false), RunBody(s, blueprints) }),
                }),
            },
            new BzDrawer
            {
                Open = s.SheetOpen,
                ChildContent = new Slot(() => new BzDrawerContent
                {
                    Side = PanelSide.Bottom,
                    ShowCloseButton = false,
                    Attributes =
                    [
                        Attr("data-slot", "usage-run-sheet"),
                        Class("pt-usage-run pt-view-sheet h-[100dvh]! max-h-[100dvh]! gap-0! rounded-none! pt-[env(safe-area-inset-top)] pb-[env(safe-area-inset-bottom)] text-card-foreground"),
                    ],
                    ChildContent = new Slot(() => new Content[] { RunHeader(s, sheet: true), RunBody(s, blueprints) }),
                }),
            });
    }

    private static Node RunHeader(UsageState s, bool sheet)
    {
        string Title() => s.Open.Value is { } r ? r.Title ?? "Run " + r.Id : "Run";
        return Div(
            Attr("data-slot", "usage-run-header"),
            Class("flex min-w-0 shrink-0 items-center gap-3 border-b border-border py-3 ps-4 " + (sheet ? "pe-2" : "pe-14")),
            Div(Class("flex min-w-0 flex-1 flex-col gap-0.5"),
                sheet
                    ? new BzDrawerTitle { Attributes = [Class("truncate text-base font-semibold")], ChildContent = new Slot(() => Text(Title)) }.Render()
                    : new BzDialogTitle { Attributes = [Class("truncate text-base font-semibold")], ChildContent = new Slot(() => Text(Title)) }.Render(),
                Span(Class("truncate text-xs text-muted-foreground tabular-nums"),
                    Text(() => s.Open.Value is { } r ? UsageText.When(r.StartedAt, s.Offset) + " · " + (r.Agent ?? "no agent") + " · " + r.Id : ""))),
            Swap(() => s.Open.Value is { } r ? ViewEnumConverter<RunRecordOutcome>.Name(r.Outcome) : "", k => k.Length == 0 ? Span(Class("hidden")) : OutcomeBadge(s.Open.Peek()!.Outcome)),
            sheet
                ? new BzDrawerClose
                {
                    Variant = ButtonVariant.Ghost,
                    Size = ButtonSize.Icon,
                    Attributes = [Attr("data-slot", "usage-run-close"), Attr("aria-label", "Close"), Class("size-11 shrink-0 rounded-full")],
                    ChildContent = new Slot(() => new BzIcon { Icon = BzGlyphs.X, Attributes = [Class("size-5")] }),
                }.Render()
                : Span(Class("hidden")));
    }

    private static Node RunBody(UsageState s, Func<string?, AgentBlueprint?>? blueprints) => Div(
        Attr("data-slot", "usage-run-body"),
        Class("flex min-h-0 min-w-0 flex-1 flex-col gap-4 overflow-y-auto overscroll-contain p-4 sm:p-5"),
        Swap(() => s.Open.Value?.Id ?? "", id => id.Length == 0 ? Span(Class("hidden")) : Facts(s, s.Open.Peek()!)),
        Swap(() => (s.Open.Value?.Id ?? "") + "|" + (s.Detail.Value is { } d ? d.Id + ":" + (d.Steps?.Count ?? -1) : "loading"), _ =>
        {
            if (s.Open.Peek() is null)
            {
                return Span(Class("hidden"));
            }

            if (s.Detail.Peek() is not { } detail || detail.Id != s.Open.Peek()!.Id)
            {
                return Div(Attr("data-slot", "usage-run-loading"), Attr("role", "status"), Class("flex items-center gap-2 py-8 text-sm text-muted-foreground"),
                    new BzSpinner { Attributes = [Class("size-4")] }, "Loading the run's steps…");
            }

            if (detail.Steps is not { Count: > 0 })
            {
                return P(Attr("data-slot", "usage-run-no-steps"), Class("rounded-xl border border-dashed border-border px-4 py-8 text-center text-sm text-muted-foreground"),
                    "This run's steps were not kept.");
            }

            var flow = detail.ToFlowRun();
            var blueprint = blueprints?.Invoke(detail.Agent);
            return blueprint is null
                ? new PtRunInspector { Snapshot = new Prop<FlowRun?>(flow), Attributes = [Attr("data-slot", "usage-run-inspector")] }.Render()
                : new PtAgentDebugger
                {
                    Blueprint = blueprint,
                    Snapshot = new Prop<FlowRun?>(flow),
                    Tab = new Signal<string?>("waterfall"),
                    SheetBelow = 0,
                    Attributes = [Attr("data-slot", "usage-run-debugger")],
                }.Render();
        }));

    private static Node Facts(UsageState s, ChatRunRecord r)
    {
        var items = new List<(string, string)>
        {
            ("Duration", UsageText.Duration(r.DurationMs) + (r.FirstTextMs is { } first ? " · first text " + UsageText.Duration(first) : "")),
            ("Tokens", r.InputTokens.ToString("N0", CultureInfo.InvariantCulture) + " in · " + r.OutputTokens.ToString("N0", CultureInfo.InvariantCulture) + " out" +
                (r.CachedInputTokens > 0 ? " · " + r.CachedInputTokens.ToString("N0", CultureInfo.InvariantCulture) + " cached" : "")),
            ("Cost", r.Cost is { } c ? UsageText.Money((double)c, s.Currency) : "Not priced"),
            ("Tools", r.ToolCalls.ToString(CultureInfo.InvariantCulture) + " of " + r.StepCount.ToString(CultureInfo.InvariantCulture) + " steps"),
        };
        if (r.Models.Count > 0)
        {
            items.Insert(0, ("Models", string.Join(", ", r.Models.Select(m => m.Model + (m.Cost is { } mc ? " (" + UsageText.Money((double)mc, s.Currency) + ")" : "")))));
        }

        if (r.Tags is { Count: > 0 } tags)
        {
            items.Add(("Tags", string.Join(", ", tags.Select(t => t.Key + ": " + t.Value))));
        }

        return Div(Attr("data-slot", "usage-run-facts"), Class("flex min-w-0 flex-col gap-3"),
            r.Error is { Length: > 0 } error
                ? Div(Attr("data-slot", "usage-run-error"), Attr("role", "alert"), Class("flex min-w-0 items-start gap-2 rounded-lg border border-destructive/40 bg-destructive/5 px-3 py-2 text-sm"),
                    new BzIcon { Icon = BzGlyphs.AlertTriangle, Attributes = [Class("mt-0.5 size-4 shrink-0 text-destructive")] },
                    Span(Class("min-w-0 break-words"), error))
                : Spread(),
            El("dl", Class("m-0 grid min-w-0 grid-cols-1 gap-x-6 gap-y-2 text-sm min-[30rem]:grid-cols-2 lg:grid-cols-3"),
                Spread(items.Select(i => (Content)Div(Class("flex min-w-0 flex-col"),
                    El("dt", Class("text-xs text-muted-foreground"), i.Item1),
                    El("dd", Class("m-0 break-words tabular-nums"), i.Item2))).ToArray())));
    }
}
