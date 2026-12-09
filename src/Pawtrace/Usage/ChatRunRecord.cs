// A compact, serialisable summary of one finished run (one assistant reply): when, how long, which
// agent and models, the tokens and cost per model, how it ended, and optionally its steps (for the run
// inspector). Built from a BlaizioNw ChatRun and the app's ChatPricing; kept by an IChatRunStore; drawn
// by the AI usage dashboard (Pawtrace.Views' PtAiUsage). The JSON shape is in docs/usage.md.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using BlaizioNw.Ui;
using Pawtrace.Views;

namespace Pawtrace.Usage;

/// <summary>How a run ended.</summary>
[JsonConverter(typeof(ViewEnumConverter<RunRecordOutcome>))]
public enum RunRecordOutcome
{
    /// <summary>It answered.</summary>
    Done,

    /// <summary>It failed: the responder or the model reported an error.</summary>
    Error,

    /// <summary>The person pressed Stop (or left an approval unanswered).</summary>
    Stopped,

    /// <summary>A guardrail (a <see cref="ChatRunStepKind.Custom"/> step that ended as an error) stopped it.</summary>
    Blocked,
}

/// <summary>What one model read, wrote and cost in a run.</summary>
public sealed record ChatModelUsage
{
    public string Model { get; init; } = "";

    /// <summary>Input tokens, cached reads not included.</summary>
    public long InputTokens { get; init; }

    public long OutputTokens { get; init; }

    /// <summary>Input tokens read from the model's cache.</summary>
    public long CachedInputTokens { get; init; }

    /// <summary>What these tokens cost, in the price list's currency; null when the model is not priced.</summary>
    public decimal? Cost { get; init; }
}

/// <summary>One step of a stored run, timed from the run's start (a stored <see cref="FlowStep"/>).</summary>
public sealed record ChatRunStepRecord
{
    public string Id { get; init; } = "";

    public string? ParentId { get; init; }

    [JsonConverter(typeof(ViewEnumConverter<ChatRunStepKind>))]
    public ChatRunStepKind Kind { get; init; }

    public string Name { get; init; } = "";

    /// <summary>When it started, in milliseconds after the run started.</summary>
    public double StartMs { get; init; }

    /// <summary>How long it took, in milliseconds; null when it never ended.</summary>
    public double? DurationMs { get; init; }

    [JsonConverter(typeof(ViewEnumConverter<ChatRunStepStatus>))]
    public ChatRunStepStatus Status { get; init; } = ChatRunStepStatus.Done;

    /// <summary>Ran, or was cut short (stopped) or rejected.</summary>
    [JsonConverter(typeof(ViewEnumConverter<FlowStepOutcome>))]
    public FlowStepOutcome Outcome { get; init; }

    public string? Input { get; init; }

    public string? Output { get; init; }

    public long? InputTokens { get; init; }

    public long? OutputTokens { get; init; }
}

/// <summary>
/// One finished run, as the AI usage page keeps it: a compact summary (see <see cref="From(ChatRun, ChatPricing?, string?, bool, bool)"/>)
/// with, optionally, its steps. Immutable; serialised by <see cref="ChatRunJson"/>.
/// </summary>
public sealed record ChatRunRecord
{
    /// <summary>The run's id (<see cref="ChatRun.Id"/>, or your own: unique in a store).</summary>
    public string Id { get; init; } = "";

    public DateTimeOffset StartedAt { get; init; }

    /// <summary>From start to end, in milliseconds.</summary>
    public double DurationMs { get; init; }

    /// <summary>From start to the first answer text, in milliseconds, if text came.</summary>
    public double? FirstTextMs { get; init; }

    /// <summary>The agent that ran (its blueprint's name), if known.</summary>
    public string? Agent { get; init; }

    /// <summary>The model that answered (the latest the responder named), if known.</summary>
    public string? Model { get; init; }

    /// <summary>Tokens and cost per model; the answering model first.</summary>
    public IReadOnlyList<ChatModelUsage> Models { get; init; } = Array.Empty<ChatModelUsage>();

    /// <summary>Input tokens over every model (cached reads not included).</summary>
    public long InputTokens { get; init; }

    public long OutputTokens { get; init; }

    public long CachedInputTokens { get; init; }

    /// <summary>What the run cost, in the price list's currency; null when no model of it is priced.</summary>
    public decimal? Cost { get; init; }

    public RunRecordOutcome Outcome { get; init; }

    public int ToolCalls { get; init; }

    /// <summary>How many steps the run had (also when <see cref="Steps"/> is not kept).</summary>
    public int StepCount { get; init; }

    /// <summary>Why it failed, or null.</summary>
    public string? Error { get; init; }

    /// <summary>What was asked: the first line of the person's message, if recorded.</summary>
    public string? Title { get; init; }

    /// <summary>Your own labels: a user id, a conversation id, a tenant. Searched by text queries.</summary>
    public IReadOnlyDictionary<string, string>? Tags { get; init; }

    /// <summary>The steps, for the run inspector; null when not kept (a store may load them by id).</summary>
    public IReadOnlyList<ChatRunStepRecord>? Steps { get; init; }

    /// <summary>When it ended.</summary>
    [JsonIgnore]
    public DateTimeOffset EndedAt => StartedAt.AddTicks((long)Math.Round(DurationMs * TimeSpan.TicksPerMillisecond));

    /// <summary>Input, output and cached tokens together.</summary>
    [JsonIgnore]
    public long TotalTokens => InputTokens + OutputTokens + CachedInputTokens;

    /// <summary>
    /// The record of a finished <paramref name="run"/> (reads its tracked values). <paramref name="pricing"/>
    /// prices each model's tokens; <paramref name="agent"/> names the agent; <paramref name="stopped"/>
    /// says the person pressed Stop (the reply's state is <see cref="ChatMessageState.Stopped"/>; without
    /// it a stop is still read from how it left the steps, as <see cref="FlowRun.From"/> does);
    /// <paramref name="includeSteps"/> keeps the steps for the inspector. A run still going is recorded as
    /// it stands, ending now.
    /// </summary>
    public static ChatRunRecord From(ChatRun run, ChatPricing? pricing = null, string? agent = null, bool stopped = false, bool includeSteps = true)
    {
        if (run is null)
        {
            throw new ArgumentNullException(nameof(run));
        }

        return From(FlowRun.From(run, stopped), run.CachedInputTokens, pricing, agent, includeSteps, DateTimeOffset.UtcNow);
    }

    /// <summary>The record of a run snapshot; <paramref name="now"/> ends a run that has not ended.</summary>
    internal static ChatRunRecord From(FlowRun run, long? cachedInputTokens, ChatPricing? pricing, string? agent, bool includeSteps, DateTimeOffset now)
    {
        // Tokens per model: the model steps that reported them, by the step's name (the model). What the
        // run's totals hold beyond its steps (usage reported for the run only) goes to the answering model.
        var order = new List<string>();
        var sums = new Dictionary<string, (long In, long Out, long Cached)>(StringComparer.OrdinalIgnoreCase);
        void Add(string model, long input, long output, long cached)
        {
            if (!sums.TryGetValue(model, out var s))
            {
                order.Add(model);
                s = default;
            }

            sums[model] = (s.In + input, s.Out + output, s.Cached + cached);
        }

        var primary = run.Model is { Length: > 0 } m ? m : null;
        if (primary is not null)
        {
            Add(primary, 0, 0, 0);
        }

        long stepIn = 0, stepOut = 0;
        foreach (var step in run.Steps)
        {
            if (step.Kind == ChatRunStepKind.Model && (step.InputTokens is not null || step.OutputTokens is not null) && step.Name is { Length: > 0 } name)
            {
                Add(name, step.InputTokens ?? 0, step.OutputTokens ?? 0, 0);
                stepIn += step.InputTokens ?? 0;
                stepOut += step.OutputTokens ?? 0;
            }
        }

        primary ??= order.Count > 0 ? order[0] : null;
        var restIn = Math.Max(0, (run.InputTokens ?? 0) - stepIn);
        var restOut = Math.Max(0, (run.OutputTokens ?? 0) - stepOut);
        var cached = Math.Max(0, cachedInputTokens ?? 0);
        if (restIn + restOut + cached > 0)
        {
            Add(primary ?? "unknown", restIn, restOut, cached);
            primary ??= "unknown";
        }

        decimal? total = null;
        var models = new List<ChatModelUsage>(order.Count);
        foreach (var model in order)
        {
            var (input, output, read) = sums[model];
            decimal? cost = null;
            if (pricing?.Find(model) is { } price)
            {
                cost = (input * price.InputPerMillion + output * price.OutputPerMillion + read * (price.CachedInputPerMillion ?? price.InputPerMillion)) / 1_000_000m;
                total = (total ?? 0) + cost;
            }

            models.Add(new ChatModelUsage { Model = model, InputTokens = input, OutputTokens = output, CachedInputTokens = read, Cost = cost });
        }

        var outcome = run.Error is { Length: > 0 } ? RunRecordOutcome.Error
            : run.Stopped ? RunRecordOutcome.Stopped
            : run.Steps.Any(s => s.Kind == ChatRunStepKind.Custom && s.Status == ChatRunStepStatus.Error && s.Outcome == FlowStepOutcome.Ran) ? RunRecordOutcome.Blocked
            : RunRecordOutcome.Done;

        var end = run.EndedAt ?? now;
        return new ChatRunRecord
        {
            Id = run.Id ?? "run-" + run.StartedAt.UtcTicks.ToString(System.Globalization.CultureInfo.InvariantCulture),
            StartedAt = run.StartedAt,
            DurationMs = Math.Max(0, (end - run.StartedAt).TotalMilliseconds),
            FirstTextMs = run.FirstTextAt is { } first ? Math.Max(0, (first - run.StartedAt).TotalMilliseconds) : null,
            Agent = agent is { Length: > 0 } ? agent : null,
            Model = primary,
            Models = models,
            InputTokens = models.Sum(x => x.InputTokens),
            OutputTokens = models.Sum(x => x.OutputTokens),
            CachedInputTokens = models.Sum(x => x.CachedInputTokens),
            Cost = total,
            Outcome = outcome,
            ToolCalls = run.Steps.Count(s => s.Kind == ChatRunStepKind.Tool),
            StepCount = run.Steps.Count,
            Error = run.Error is { Length: > 0 } error ? error : null,
            Steps = includeSteps ? run.Steps.Select(s => StepOf(s, run.StartedAt)).ToArray() : null,
        };
    }

    private static ChatRunStepRecord StepOf(FlowStep s, DateTimeOffset start) => new()
    {
        Id = s.Id,
        ParentId = s.ParentId,
        Kind = s.Kind,
        Name = s.Name,
        StartMs = (s.StartedAt - start).TotalMilliseconds,
        DurationMs = s.EndedAt is { } end ? Math.Max(0, (end - s.StartedAt).TotalMilliseconds) : null,
        Status = s.Status,
        Outcome = s.Outcome,
        Input = s.Input,
        Output = s.Output,
        InputTokens = s.InputTokens,
        OutputTokens = s.OutputTokens,
    };

    /// <summary>The run as a snapshot the flow view and the run inspector draw (no steps when none were kept).</summary>
    public FlowRun ToFlowRun()
    {
        var start = StartedAt;
        DateTimeOffset At(double ms) => start.AddTicks((long)Math.Round(ms * TimeSpan.TicksPerMillisecond));
        var steps = (Steps ?? Array.Empty<ChatRunStepRecord>()).Select(s => new FlowStep(
            s.Id, s.ParentId, s.Kind, s.Name,
            At(s.StartMs),
            s.DurationMs is { } d ? At(s.StartMs + d) : At(DurationMs),
            s.Status == ChatRunStepStatus.Running ? ChatRunStepStatus.Error : s.Status,
            s.Input, s.Output, s.InputTokens, s.OutputTokens, s.Outcome)).ToArray();
        return new FlowRun(start, steps, At(DurationMs),
            FirstTextMs is { } first ? At(first) : null,
            Error, Model, InputTokens, OutputTokens, Outcome == RunRecordOutcome.Stopped, Id);
    }

    /// <summary>Whether <paramref name="model"/> is one of the run's models (no case).</summary>
    public bool UsesModel(string model)
    {
        foreach (var m in Models)
        {
            if (string.Equals(m.Model, model, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return Models.Count == 0 && string.Equals(Model, model, StringComparison.OrdinalIgnoreCase);
    }
}
