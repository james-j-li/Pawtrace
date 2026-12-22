// Plain snapshots of a BlaizioNw ChatRun and its steps, so the flow logic (mapping, replay, status) is
// pure and testable without a session. From(...) reads the run's tracked values: called inside a
// reactive scope (a Computed), it follows the run while it streams.
//
// BlaizioNw 0.2 ends a stopped step as Cancelled, a rejected approval as Rejected, the tool call it
// gated as Skipped and a guardrail that said no as Blocked (0.1 knew Running, Done and Error only, with
// "Cancelled" / "Rejected" outputs). The snapshot folds both into Running / Done / Error plus an outcome
// (FlowStepOutcome), so the flow can show a stopped run as stopped and a rejected tool as not run,
// rather than as failed or done.
using System;
using System.Collections.Generic;
using BlaizioNw.Ui;

namespace Pawtrace;

/// <summary>How a step ended, beyond its <see cref="ChatRunStepStatus"/>.</summary>
public enum FlowStepOutcome
{
    /// <summary>It ran (or still runs): its status says how it went.</summary>
    Ran,

    /// <summary>Cut short: the person pressed Stop while it ran, or an approval was never answered.</summary>
    Stopped,

    /// <summary>An approval the person rejected: the tool it gates did not run.</summary>
    Rejected,
}

/// <summary>One step of a run, as it stands: a snapshot of a <see cref="ChatRunStep"/>.</summary>
public sealed record FlowStep(
    string Id,
    string? ParentId,
    ChatRunStepKind Kind,
    string Name,
    DateTimeOffset StartedAt,
    DateTimeOffset? EndedAt = null,
    ChatRunStepStatus Status = ChatRunStepStatus.Running,
    string? Input = null,
    string? Output = null,
    long? InputTokens = null,
    long? OutputTokens = null,
    FlowStepOutcome Outcome = FlowStepOutcome.Ran)
{
    /// <summary>What BlaizioNw writes as the output of an approval that was rejected.</summary>
    public const string RejectedOutput = "Rejected";

    /// <summary>What BlaizioNw writes as the output of an approval that was never answered.</summary>
    public const string CancelledOutput = "Cancelled";

    /// <summary>
    /// A snapshot of <paramref name="step"/> (reads its tracked values). <paramref name="stoppedAt"/>
    /// is the end of a run the person stopped: a step that ended then as an Error with no output was cut
    /// short, not failed.
    /// </summary>
    public static FlowStep From(ChatRunStep step, DateTimeOffset? stoppedAt = null)
    {
        var (status, output, ended) = (step.Status, step.Output, step.EndedAt);
        var outcome = FlowStepOutcome.Ran;
        switch (status)
        {
            case ChatRunStepStatus.Cancelled:
                return Snapshot(step, ChatRunStepStatus.Error, output, ended, FlowStepOutcome.Stopped);
            case ChatRunStepStatus.Rejected:
            case ChatRunStepStatus.Skipped:
                return Snapshot(step, ChatRunStepStatus.Done, output, ended, FlowStepOutcome.Rejected);
            case ChatRunStepStatus.Blocked:
                return Snapshot(step, ChatRunStepStatus.Error, output, ended, FlowStepOutcome.Ran);
        }

        if (step.Kind == ChatRunStepKind.Approval && status == ChatRunStepStatus.Done && output == RejectedOutput)
        {
            outcome = FlowStepOutcome.Rejected;
        }
        else if (status == ChatRunStepStatus.Error &&
            ((step.Kind == ChatRunStepKind.Approval && output == CancelledOutput) ||
             (stoppedAt is { } stop && ended == stop && output is null)))
        {
            outcome = FlowStepOutcome.Stopped;
        }

        return Snapshot(step, status, output, ended, outcome);
    }

    static FlowStep Snapshot(ChatRunStep step, ChatRunStepStatus status, string? output, DateTimeOffset? ended, FlowStepOutcome outcome) =>
        new(step.Id, step.ParentId, step.Kind, step.Name, step.StartedAt, ended, status,
            step.Input, output, step.InputTokens, step.OutputTokens, outcome);

    /// <summary>Cut short or rejected: neither done nor failed.</summary>
    public bool Interrupted => Outcome != FlowStepOutcome.Ran;

    /// <summary>Running at <paramref name="at"/>: started, and not ended by then.</summary>
    public bool RunningAt(DateTimeOffset at) => StartedAt <= at && (EndedAt is not { } end || end > at);

    /// <summary>Ended by <paramref name="at"/>.</summary>
    public bool EndedBy(DateTimeOffset at) => EndedAt is { } end && end <= at;

    /// <summary>How long it had run at <paramref name="at"/> (its whole duration once it ended).</summary>
    public TimeSpan DurationAt(DateTimeOffset at)
    {
        var end = EndedAt is { } e && e <= at ? e : at;
        return end > StartedAt ? end - StartedAt : TimeSpan.Zero;
    }
}

/// <summary>A run as it stands: a snapshot of a <see cref="ChatRun"/>.</summary>
public sealed record FlowRun(
    DateTimeOffset StartedAt,
    IReadOnlyList<FlowStep> Steps,
    DateTimeOffset? EndedAt = null,
    DateTimeOffset? FirstTextAt = null,
    string? Error = null,
    string? Model = null,
    long? InputTokens = null,
    long? OutputTokens = null,
    bool Stopped = false,
    string? Id = null)
{
    /// <summary>
    /// A snapshot of <paramref name="run"/> and its steps (reads their tracked values).
    /// <paramref name="stopped"/>: the person pressed Stop (the reply's state is
    /// <see cref="ChatMessageState.Stopped"/>). Without it, a run that ended with no error but with steps
    /// ended as errors with no output at its very end counts as stopped too: that is how a Stop leaves
    /// the steps that were running.
    /// </summary>
    public static FlowRun From(ChatRun run, bool stopped = false)
    {
        if (run is null)
        {
            throw new ArgumentNullException(nameof(run));
        }

        var steps = run.Steps;
        var (end, error) = (run.EndedAt, run.Error);
        stopped |= run.Stopped;
        if (!stopped && end is { } e && string.IsNullOrEmpty(error))
        {
            foreach (var step in steps)
            {
                if (step.Kind != ChatRunStepKind.Approval && step.Status == ChatRunStepStatus.Error && step.EndedAt == e && step.Output is null)
                {
                    stopped = true;
                    break;
                }
            }
        }

        stopped = stopped && end is not null && string.IsNullOrEmpty(error);
        var copy = new FlowStep[steps.Count];
        for (var i = 0; i < steps.Count; i++)
        {
            copy[i] = FlowStep.From(steps[i], stopped ? end : null);
        }

        return new FlowRun(run.StartedAt, copy, end, run.FirstTextAt, error, run.Model, run.InputTokens, run.OutputTokens, stopped, run.Id);
    }

    /// <summary>Still running (no end yet).</summary>
    public bool IsLive => EndedAt is null;

    /// <summary>How long it ran: to its end, or to <paramref name="at"/> while live; never negative.</summary>
    public TimeSpan DurationAt(DateTimeOffset at)
    {
        var end = EndedAt ?? at;
        return end > StartedAt ? end - StartedAt : TimeSpan.Zero;
    }

    /// <summary>The step with this id, or null.</summary>
    public FlowStep? Find(string id)
    {
        foreach (var step in Steps)
        {
            if (step.Id == id)
            {
                return step;
            }
        }

        return null;
    }

    /// <summary>How many steps up the parents go (0 at the top level).</summary>
    public int Depth(FlowStep step)
    {
        var depth = 0;
        var parent = step.ParentId;
        while (parent is not null && depth < 16 && Find(parent) is { } p)
        {
            depth++;
            parent = p.ParentId;
        }

        return depth;
    }
}
