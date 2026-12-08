// Plain snapshots of a BlaizioNw ChatRun and its steps, so the flow logic (mapping, replay, status) is
// pure and testable without a session. From(...) reads the run's tracked values: called inside a
// reactive scope (a Computed), it follows the run while it streams.
using System;
using System.Collections.Generic;
using BlaizioNw.Ui;

namespace Pawtrace;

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
    long? OutputTokens = null)
{
    /// <summary>A snapshot of <paramref name="step"/> (reads its tracked values).</summary>
    public static FlowStep From(ChatRunStep step) => new(
        step.Id, step.ParentId, step.Kind, step.Name, step.StartedAt, step.EndedAt, step.Status,
        step.Input, step.Output, step.InputTokens, step.OutputTokens);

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
    long? OutputTokens = null)
{
    /// <summary>A snapshot of <paramref name="run"/> and its steps (reads their tracked values).</summary>
    public static FlowRun From(ChatRun run)
    {
        var steps = run.Steps;
        var copy = new FlowStep[steps.Count];
        for (var i = 0; i < steps.Count; i++)
        {
            copy[i] = FlowStep.From(steps[i]);
        }

        return new FlowRun(run.StartedAt, copy, run.EndedAt, run.FirstTextAt, run.Error, run.Model, run.InputTokens, run.OutputTokens);
    }

    /// <summary>Still running (no end yet).</summary>
    public bool IsLive => EndedAt is null;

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
