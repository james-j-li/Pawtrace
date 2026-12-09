// The run inspector: one reply's steps on a time axis.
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
/// A waterfall of a <see cref="ChatRun"/>: one row per step, indented under its parent, a bar from its
/// start to its end on the run's time axis (coloured by status), its duration and tokens at the right.
/// A press on a row shows its input and output. Give it a <see cref="Run"/>, or a <see cref="Session"/>
/// to follow its latest reply live.
/// </summary>
public sealed class PtRunInspector : Component
{
    /// <summary>The run to show (may be reactive). When it is null, the <see cref="Session"/>'s latest run.</summary>
    public Prop<ChatRun?> Run { get; set; }

    /// <summary>A session whose latest reply's run is shown while <see cref="Run"/> is null.</summary>
    public ChatSession? Session { get; set; }

    /// <summary>
    /// A stored run to show instead of <see cref="Run"/> and the session's (may be reactive): a run from a
    /// run store, <c>ChatRunRecord.ToFlowRun()</c>.
    /// </summary>
    public Prop<FlowRun?> Snapshot { get; set; }

    /// <summary>The accessible name of the list of rows.</summary>
    public string AriaLabel { get; set; } = "Run waterfall";

    internal const string RootClasses = "pt-run-inspector @container flex min-w-0 flex-col gap-3";

    internal const string RowClasses =
        "grid w-full min-w-0 cursor-pointer grid-cols-[minmax(0,7rem)_minmax(0,1fr)_3.75rem] items-center gap-3 rounded-md px-2 py-1.5 text-start text-xs outline-none " +
        "transition-colors hover:bg-muted/60 focus-visible:ring-[3px] focus-visible:ring-ring/50 @md:grid-cols-[minmax(0,12rem)_minmax(0,1fr)_4.5rem] pointer-coarse:min-h-11";

    protected override Node Build()
    {
        var runProp = Run;
        var session = Session;
        var fixedRun = Snapshot;
        var now = new Signal<DateTimeOffset>(DateTimeOffset.UtcNow);
        var snapshot = new Computed<FlowRun?>(() => fixedRun.Value ?? PtRuns.Snapshot(runProp.Value, session));
        // The open row, as run id and step id: a new run's step with the same id does not open.
        var open = new Signal<string?>(null);
        string RunKey() => snapshot.Value?.Id ?? "";
        SetInterval(() =>
        {
            if (snapshot.Value is { IsLive: true })
            {
                now.Value = DateTimeOffset.UtcNow;
            }
        }, 100);

        DateTimeOffset At() => snapshot.Value is { EndedAt: { } end } ? end : now.Value;
        double Total() => snapshot.Value is { } run ? Math.Max(1, (At() - run.StartedAt).TotalMilliseconds) : 1;

        // The steps in tree order (a step's children after it, by start), with their depth.
        IReadOnlyList<(string Id, int Depth)> Rows()
        {
            if (snapshot.Value is not { } run)
            {
                return Array.Empty<(string, int)>();
            }

            var ids = new HashSet<string>(run.Steps.Select(s => s.Id));
            var children = run.Steps.Where(s => s.ParentId is { } p && ids.Contains(p)).GroupBy(s => s.ParentId!).ToDictionary(g => g.Key, g => g.ToList());
            var rows = new List<(string, int)>();
            void Walk(FlowStep step, int depth)
            {
                rows.Add((step.Id, depth));
                if (depth < 16 && children.TryGetValue(step.Id, out var kids))
                {
                    foreach (var kid in kids)
                    {
                        Walk(kid, depth + 1);
                    }
                }
            }

            foreach (var step in run.Steps.Where(s => s.ParentId is null || !ids.Contains(s.ParentId)))
            {
                Walk(step, 0);
            }

            return rows;
        }

        Node Axis() => Div(Attr("aria-hidden", "true"), Class("grid min-w-0 grid-cols-[minmax(0,7rem)_minmax(0,1fr)_3.75rem] items-end gap-3 px-2 text-[11px] text-muted-foreground @md:grid-cols-[minmax(0,12rem)_minmax(0,1fr)_4.5rem]"),
            Span("Step"),
            Div(Class("relative h-4"),
                Spread(new[] { 0d, 0.25, 0.5, 0.75, 1 }.Select(f => (Content)Span(
                    Class(f == 0 ? "absolute top-0 left-0 tabular-nums" : f == 1 ? "absolute top-0 right-0 tabular-nums" : "absolute top-0 -translate-x-1/2 tabular-nums max-[480px]:hidden"),
                    Style(f is > 0 and < 1 ? "left:" + (f * 100).ToString("0", CultureInfo.InvariantCulture) + "%" : ""),
                    Text(() => FlowText.Duration(TimeSpan.FromMilliseconds(Total() * f))))).ToArray())),
            Span(Class("text-end"), "Time"));

        Node Row(string id, int depth)
        {
            FlowStep? Step() => snapshot.Value?.Find(id);
            var first = Step()!;
            var key = RunKey() + "|" + id;
            string State() => Step() is { } s ? PtFormat.StepState(s, At()) : "running";

            string Bar()
            {
                if (Step() is not { } s || snapshot.Value is not { } run)
                {
                    return "display:none";
                }

                var total = Total();
                var left = Math.Max(0, (s.StartedAt - run.StartedAt).TotalMilliseconds) / total * 100;
                var width = Math.Max(0, s.DurationAt(At()).TotalMilliseconds) / total * 100;
                return "left:" + left.ToString("0.###", CultureInfo.InvariantCulture) + "%;width:max(3px," + Math.Min(100 - left, width).ToString("0.###", CultureInfo.InvariantCulture) + "%)";
            }

            string Tokens() => Step() is { } s && (s.InputTokens ?? 0) + (s.OutputTokens ?? 0) > 0
                ? FlowText.Count(s.InputTokens ?? 0) + " / " + FlowText.Count(s.OutputTokens ?? 0)
                : "";

            return Li(Attr("data-slot", "waterfall-row"), Attr("data-step-id", id), Attr("data-status", State),
                Class("flex min-w-0 flex-col"),
                Button(
                    Attr("type", "button"),
                    Attr("aria-expanded", () => open.Value == key ? "true" : "false"),
                    Attr("aria-label", () => PtFormat.KindName(first.Kind) + " " + first.Name + ", " + State() + (Step() is { } s ? ", " + FlowText.Duration(s.DurationAt(At())) : "")),
                    Class(RowClasses),
                    OnClick(() => open.Value = open.Peek() == key ? null : key),
                    Span(Class("flex min-w-0 items-center gap-1.5"), Style("padding-inline-start:" + (depth * 14).ToString(CultureInfo.InvariantCulture) + "px"),
                        PtAgentFlow.Icon(PtFormat.KindIcon(first.Kind), "size-3.5 shrink-0 text-muted-foreground"),
                        Span(Class(first.Kind == ChatRunStepKind.Tool ? "min-w-0 truncate font-mono text-[11px]" : "min-w-0 truncate"), Attr("title", first.Name), first.Name)),
                    Div(Class("relative h-5 min-w-0"),
                        Div(Class("absolute inset-x-0 top-1/2 h-px bg-border")),
                        Div(Attr("data-slot", "waterfall-bar"),
                            Class(() => State() switch
                            {
                                "failed" => "absolute top-1/2 h-2.5 -translate-y-1/2 rounded-full bg-destructive",
                                "running" => "absolute top-1/2 h-2.5 -translate-y-1/2 animate-pulse rounded-full bg-primary motion-reduce:animate-none",
                                "stopped" => "absolute top-1/2 h-2.5 -translate-y-1/2 rounded-full border border-dashed border-muted-foreground/60 bg-muted",
                                "rejected" => "absolute top-1/2 h-2.5 -translate-y-1/2 rounded-full bg-warning/70",
                                _ => "absolute top-1/2 h-2.5 -translate-y-1/2 rounded-full bg-primary/70",
                            }),
                            Style(Bar))),
                    Span(Class("flex flex-col items-end leading-tight tabular-nums"),
                        Span(Class("text-foreground"), Text(() => Step() is { } s ? FlowText.Duration(s.DurationAt(At())) : "")),
                        Span(Class("text-[10px] text-muted-foreground"), Text(Tokens)))),
                When(() => open.Value == key, () => Div(Attr("data-slot", "waterfall-detail"), Class("mx-2 mb-2 flex min-w-0 flex-col gap-2 rounded-lg border border-border p-3"),
                    Span(Class("text-xs text-muted-foreground"), Text(() => Step() is { } s
                        ? PtFormat.KindName(s.Kind) + " · " + PtFormat.StepWords(State(), s.Kind).ToLowerInvariant() + " · started at " + FlowText.Seconds((s.StartedAt - snapshot.Value!.StartedAt).TotalMilliseconds)
                        : "")),
                    When(() => Step()?.Input is { Length: > 0 }, () => PtAgentFlow.CodeSection("Input", () => Step()?.Input, false, "waterfall-input")),
                    When(() => Step()?.Output is { Length: > 0 }, () => PtAgentFlow.CodeSection(State() == "failed" ? "Error" : "Output", () => Step()?.Output, State() == "failed", "waterfall-output")),
                    When(() => Step() is { Input: null or "", Output: null or "" }, () => Span(Class("text-xs text-muted-foreground"), "No input or output recorded.")))));
        }

        return Div(
            Attr("data-slot", "run-inspector"),
            Splat(Attributes, RootClasses),
            When(
                () => snapshot.Value is not null,
                () => Div(Class("flex min-w-0 flex-col gap-1"),
                    Axis(),
                    Ul(Attr("aria-label", AriaLabel), Class("flex min-w-0 flex-col"),
                        // Keyed by the run too: two runs reuse step ids ("c1"), and a row reads its kind and name once.
                        Each(Rows, r => RunKey() + "|" + r.Id + "|" + r.Depth.ToString(CultureInfo.InvariantCulture), r => Row(r.Id, r.Depth)))),
                () => Div(Attr("data-slot", "run-inspector-empty"), Class("rounded-xl border border-dashed border-border px-4 py-10 text-center text-sm text-muted-foreground"),
                    "No run yet. Send a message and its steps appear here.")));
    }
}
