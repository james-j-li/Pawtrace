// The pure logic behind PtAgentFlow: which node of the blueprint each step of a run belongs to, and
// each node's state as of a moment of the run (now while it is live, any moment when it is replayed).
// No rendering here, so it is unit-tested on its own.
using System;
using System.Collections.Generic;
using System.Linq;
using BlaizioNw.Ui;

namespace Pawtrace;

/// <summary>What a node of the flow is.</summary>
public enum FlowNodeKind
{
    /// <summary>The person's message: where a run starts.</summary>
    Input,

    /// <summary>An input or output guardrail.</summary>
    Guardrail,

    /// <summary>The agent itself: its model and instructions.</summary>
    Agent,

    Tool,

    SubAgent,

    /// <summary>A tool of a sub-agent, drawn inside the sub-agent's card.</summary>
    SubAgentTool,

    DataSource,

    /// <summary>An approval that no tool of the blueprint claims.</summary>
    Approval,

    /// <summary>Steps that match nothing in the blueprint. They are listed here, never dropped.</summary>
    Other,

    /// <summary>The reply: where a run ends.</summary>
    Reply,
}

/// <summary>Where a node is, as of a moment of the run.</summary>
public enum FlowState
{
    /// <summary>Not reached (or no run).</summary>
    Idle,

    /// <summary>The agent is here now.</summary>
    Active,

    /// <summary>Visited, and its last call went well (a guardrail passed).</summary>
    Done,

    /// <summary>Its last call failed (a guardrail blocked).</summary>
    Error,

    /// <summary>Cut short: the run was stopped while it was here (neither done nor failed).</summary>
    Stopped,

    /// <summary>The person rejected the approval it asks first: it did not run.</summary>
    Rejected,
}

/// <summary>Why a step is listed under a node.</summary>
public enum FlowCallRole
{
    /// <summary>A call of the node itself: a tool call, a model call, a check, a hand-off.</summary>
    Call,

    /// <summary>The approval asked before a tool ran.</summary>
    Approval,

    /// <summary>A step a sub-agent took inside its hand-off.</summary>
    Child,
}

/// <summary>A step listed under a node, and why.</summary>
public sealed record FlowCall(FlowStep Step, FlowCallRole Role);

/// <summary>The ids of the flow's nodes.</summary>
public static class FlowIds
{
    public const string Input = "input";
    public const string Reply = "reply";
    public const string Agent = "agent";
    public const string Other = "other";
    public const string Approval = "approval";

    public static string Tool(string name) => "tool:" + name;

    public static string Guardrail(string name) => "guard:" + name;

    public static string SubAgent(string name) => "sub:" + name;

    public static string SubAgentTool(string agent, string tool) => "sub:" + agent + "/tool:" + tool;

    public static string DataSource(string name) => "data:" + name;
}

/// <summary>A node's state as of a moment of the run.</summary>
public sealed class FlowNodeState
{
    internal static readonly FlowNodeState Empty = new(FlowState.Idle, 0, TimeSpan.Zero, null, Array.Empty<FlowCall>(), 0, 0);

    internal FlowNodeState(FlowState state, int callCount, TimeSpan totalDuration, string? lastResult, IReadOnlyList<FlowCall> calls, long inputTokens, long outputTokens)
    {
        State = state;
        CallCount = callCount;
        TotalDuration = totalDuration;
        LastResult = lastResult;
        Calls = calls;
        InputTokens = inputTokens;
        OutputTokens = outputTokens;
    }

    public FlowState State { get; }

    /// <summary>Calls started by then (tool calls, model calls, checks, hand-offs; not approvals or a sub-agent's own steps).</summary>
    public int CallCount { get; }

    /// <summary>The time those calls took, up to then.</summary>
    public TimeSpan TotalDuration { get; }

    /// <summary>The first line of the latest finished call's output ("passed" / "blocked: ..." for a guardrail).</summary>
    public string? LastResult { get; }

    /// <summary>Every step listed under the node that had started by then, in the order they started.</summary>
    public IReadOnlyList<FlowCall> Calls { get; }

    /// <summary>Tokens its finished calls read and wrote (model calls).</summary>
    public long InputTokens { get; }

    public long OutputTokens { get; }
}

/// <summary>
/// A run mapped onto an <see cref="AgentBlueprint"/>, as of a moment. A step maps to a node by kind and
/// name: a Tool step to the tool of that name (or to the sub-agent called as that tool, see
/// <see cref="AgentBlueprint.ToolName"/>); an Approval step to the tool it gates (the next call of a
/// tool that asks first), else to a generic approval node; a Model step to the agent; an Agent step to
/// the sub-agent of that name, and the steps under it (through ParentId) inside it; a Custom step named
/// like a guardrail to that guardrail (Error is "blocked", Done is "passed"). Anything else goes to
/// "Other".
/// </summary>
public sealed class AgentFlowState
{
    private readonly Dictionary<string, FlowNodeState> _nodes;

    private AgentFlowState(AgentBlueprint blueprint, FlowRun? run, DateTimeOffset at, Dictionary<string, string> stepNodes, Dictionary<string, FlowNodeState> nodes)
    {
        Blueprint = blueprint;
        Run = run;
        At = at;
        StepNodes = stepNodes;
        _nodes = nodes;
    }

    public AgentBlueprint Blueprint { get; }

    /// <summary>The run, or null for the blueprint alone.</summary>
    public FlowRun? Run { get; }

    /// <summary>The moment the state is for.</summary>
    public DateTimeOffset At { get; }

    /// <summary>Step id to node id, for every step of the run (whatever the moment).</summary>
    public IReadOnlyDictionary<string, string> StepNodes { get; }

    /// <summary>The run ended by <see cref="At"/>.</summary>
    public bool Finished => Run?.EndedAt is { } end && end <= At;

    /// <summary>The run ended by <see cref="At"/> because the person stopped it.</summary>
    public bool Stopped => Finished && Run!.Stopped;

    /// <summary>
    /// The nodes whose approval the person rejected by <see cref="At"/> (tools that did not run), in
    /// id order: the run summary says they were not executed.
    /// </summary>
    public IReadOnlyList<string> RejectedNodes =>
        _nodes.Where(n => n.Value.State == FlowState.Rejected).Select(n => n.Key).OrderBy(id => id, StringComparer.Ordinal).ToArray();

    /// <summary>Some step maps to "Other": the flow shows that node.</summary>
    public bool HasOther => StepNodes.Values.Contains(FlowIds.Other);

    /// <summary>Some approval maps to no tool: the flow shows a generic approval node.</summary>
    public bool HasGenericApproval => StepNodes.Values.Contains(FlowIds.Approval);

    /// <summary>The node's state (Idle for a node with nothing yet).</summary>
    public FlowNodeState Node(string id) => _nodes.TryGetValue(id, out var state) ? state : FlowNodeState.Empty;

    /// <summary>The node the step maps to.</summary>
    public string? NodeOf(string stepId) => StepNodes.TryGetValue(stepId, out var id) ? id : null;

    /// <summary>The steps started by <see cref="At"/>, in the order they started.</summary>
    public IReadOnlyList<FlowStep> VisibleSteps => Run is null ? Array.Empty<FlowStep>() : Run.Steps.Where(s => s.StartedAt <= At).ToArray();

    /// <summary>The step the agent is in at <see cref="At"/>: the latest started of those still running.</summary>
    public FlowStep? CurrentStep
    {
        get
        {
            if (Run is null)
            {
                return null;
            }

            FlowStep? current = null;
            foreach (var step in Run.Steps)
            {
                if (step.RunningAt(At) && (current is null || step.StartedAt >= current.StartedAt))
                {
                    current = step;
                }
            }

            return current;
        }
    }

    /// <summary>
    /// The node the agent is in, for the canvas: the current step's node (a sub-agent's tool counts as
    /// the sub-agent). The reply while the answer streams with nothing else running.
    /// </summary>
    public string? ActiveNodeId
    {
        get
        {
            if (CurrentStep is { } step && NodeOf(step.Id) is { } id)
            {
                return id.StartsWith("sub:", StringComparison.Ordinal) && id.IndexOf("/tool:", StringComparison.Ordinal) is var slash and > 0
                    ? id.Substring(0, slash)
                    : id;
            }

            foreach (var pair in _nodes)
            {
                if (pair.Value.State == FlowState.Active)
                {
                    return pair.Key;
                }
            }

            return null;
        }
    }

    /// <summary>The guardrail that blocked by <see cref="At"/>, if one did.</summary>
    public AgentGuardrail? BlockedBy
    {
        get
        {
            foreach (var guardrail in Blueprint.Guardrails)
            {
                if (Node(FlowIds.Guardrail(guardrail.Name)).State == FlowState.Error)
                {
                    return guardrail;
                }
            }

            return null;
        }
    }

    /// <summary>
    /// The kind of <see cref="Status"/>, for its icon: "blueprint" (no run), "active", "waiting" (an
    /// approval is open), "done", "stopped" (the person pressed Stop), "blocked" (a guardrail stopped
    /// it) or "error".
    /// </summary>
    public string Tone
    {
        get
        {
            if (Run is null)
            {
                return "blueprint";
            }

            if (!Finished)
            {
                return CurrentStep?.Kind == ChatRunStepKind.Approval ? "waiting" : "active";
            }

            return Run.Error is { Length: > 0 } ? "error" : Run.Stopped ? "stopped" : BlockedBy is not null ? "blocked" : "done";
        }
    }

    /// <summary>Where the agent is, in words: "Calling query_orders", "Waiting for approval", "Done in 4.6 s".</summary>
    public string Status
    {
        get
        {
            if (Run is not { } run)
            {
                return "Blueprint: no run yet";
            }

            if (Finished)
            {
                var took = FlowText.Duration(run.EndedAt!.Value - run.StartedAt);
                if (run.Error is { Length: > 0 } error)
                {
                    return "Failed after " + took + ": " + FlowText.FirstLine(error, 80);
                }

                if (run.Stopped)
                {
                    return "Stopped after " + took;
                }

                return BlockedBy is { } blocked ? "Blocked by " + blocked.Name + " in " + took : "Done in " + took;
            }

            if (CurrentStep is not { } step)
            {
                return run.FirstTextAt is { } first && first <= At ? "Writing the reply" : "Starting";
            }

            var node = NodeOf(step.Id) ?? FlowIds.Other;
            string Inside(string text) => step.ParentId is { } parent && run.Find(parent) is { Kind: ChatRunStepKind.Agent } agent
                ? agent.Name + ": " + LowerFirst(text)
                : text;

            switch (step.Kind)
            {
                case ChatRunStepKind.Approval:
                    return "Waiting for approval";
                case ChatRunStepKind.Tool:
                    return Inside("Calling " + step.Name);
                case ChatRunStepKind.Model:
                    return Inside("Thinking");
                case ChatRunStepKind.Agent:
                    return "Handing off to " + step.Name;
                default:
                    if (node.StartsWith("guard:", StringComparison.Ordinal) && Blueprint.FindGuardrail(step.Name) is { } guardrail)
                    {
                        return (guardrail.Stage == GuardrailStage.Output ? "Checking output: " : guardrail.Stage == GuardrailStage.Input ? "Checking input: " : "Checking: ") + guardrail.Name;
                    }

                    return Inside("Running " + step.Name);
            }
        }
    }

    private static string LowerFirst(string text) => text.Length > 0 && char.IsUpper(text[0]) ? char.ToLowerInvariant(text[0]) + text.Substring(1) : text;

    /// <summary>
    /// The state as of <paramref name="asOf"/> (default: <paramref name="now"/> while the run is live,
    /// its end once it ended). <paramref name="now"/> defaults to the clock.
    /// </summary>
    public static AgentFlowState Compute(AgentBlueprint blueprint, FlowRun? run, DateTimeOffset? asOf = null, DateTimeOffset? now = null)
    {
        if (blueprint is null)
        {
            throw new ArgumentNullException(nameof(blueprint));
        }

        if (run is null)
        {
            return new AgentFlowState(blueprint, null, asOf ?? now ?? DateTimeOffset.UtcNow, new Dictionary<string, string>(), new Dictionary<string, FlowNodeState>());
        }

        var at = asOf ?? run.EndedAt ?? now ?? DateTimeOffset.UtcNow;
        var map = Map(blueprint, run.Steps);
        var nodes = new Dictionary<string, FlowNodeState>();

        // The calls of every node, in the order they started.
        var byNode = new Dictionary<string, List<FlowCall>>();
        void Add(string node, FlowCall call)
        {
            if (!byNode.TryGetValue(node, out var list))
            {
                byNode[node] = list = new List<FlowCall>();
            }

            list.Add(call);
        }

        foreach (var step in run.Steps)
        {
            if (step.StartedAt > at || !map.TryGetValue(step.Id, out var node))
            {
                continue;
            }

            var role = step.Kind == ChatRunStepKind.Approval ? FlowCallRole.Approval : FlowCallRole.Call;
            if (node.StartsWith("sub:", StringComparison.Ordinal))
            {
                var slash = node.IndexOf("/tool:", StringComparison.Ordinal);
                var agentNode = slash > 0 ? node.Substring(0, slash) : node;
                // The hand-off itself: an Agent step, or the tool call a sub-agent is called as.
                var handOff = step.Kind == ChatRunStepKind.Agent || (step.Kind == ChatRunStepKind.Tool && blueprint.FindSubAgentByTool(step.Name) is not null);
                if (!handOff || slash > 0)
                {
                    // A step inside a hand-off: listed under the sub-agent, and under its tool's chip.
                    Add(agentNode, new FlowCall(step, FlowCallRole.Child));
                    if (slash > 0)
                    {
                        Add(node, new FlowCall(step, role));
                    }

                    continue;
                }
            }

            Add(node, new FlowCall(step, role));
        }

        foreach (var pair in byNode)
        {
            nodes[pair.Key] = NodeState(pair.Key, pair.Value, at);
        }

        // The ends of the spine. The agent without model steps of its own is where the run is while
        // nothing else is.
        nodes[FlowIds.Input] = new FlowNodeState(run.StartedAt <= at ? FlowState.Done : FlowState.Idle, 0, TimeSpan.Zero, null, Array.Empty<FlowCall>(), 0, 0);
        var ended = run.EndedAt is { } end && end <= at;
        var replyState = ended
            ? (run.Error is { Length: > 0 } ? FlowState.Error : run.Stopped ? FlowState.Stopped : FlowState.Done)
            : run.FirstTextAt is { } first && first <= at && !run.Steps.Any(s => s.RunningAt(at)) ? FlowState.Active : FlowState.Idle;
        nodes[FlowIds.Reply] = new FlowNodeState(replyState, 0, TimeSpan.Zero, ended ? FlowText.FirstLine(run.Error) : null, Array.Empty<FlowCall>(), 0, 0);

        if (!byNode.ContainsKey(FlowIds.Agent))
        {
            var busy = !ended && run.StartedAt <= at && !run.Steps.Any(s => s.RunningAt(at)) && replyState != FlowState.Active;
            // Without model steps of its own, the agent counts as reached unless an input check stopped the run.
            var blocked = nodes.Any(n => n.Key.StartsWith("guard:", StringComparison.Ordinal) && n.Value.State == FlowState.Error
                && blueprint.FindGuardrail(n.Key.Substring(6))?.Stage != GuardrailStage.Output);
            var agentState = busy && !blocked ? FlowState.Active
                : ended && !blocked ? (run.Stopped ? FlowState.Stopped : FlowState.Done)
                : FlowState.Idle;
            nodes[FlowIds.Agent] = new FlowNodeState(agentState, 0, TimeSpan.Zero, null, Array.Empty<FlowCall>(), 0, 0);
        }

        return new AgentFlowState(blueprint, run, at, map, nodes);
    }

    private static FlowNodeState NodeState(string node, List<FlowCall> calls, DateTimeOffset at)
    {
        var guardrail = node.StartsWith("guard:", StringComparison.Ordinal);
        var subAgent = node.StartsWith("sub:", StringComparison.Ordinal) && node.IndexOf("/tool:", StringComparison.Ordinal) < 0;
        var count = 0;
        var total = TimeSpan.Zero;
        long inTokens = 0, outTokens = 0;
        var active = false;
        FlowStep? last = null;
        foreach (var call in calls)
        {
            var step = call.Step;
            if (step.RunningAt(at))
            {
                active = true;
            }

            // A sub-agent's state follows its hand-offs; a child step's failure the sub-agent recovers from is not its own.
            var primary = call.Role == FlowCallRole.Call || (call.Role == FlowCallRole.Approval && !subAgent);
            if (!primary)
            {
                continue;
            }

            if (call.Role == FlowCallRole.Call)
            {
                count++;
                total += step.DurationAt(at);
            }

            if (step.EndedBy(at))
            {
                inTokens += step.InputTokens ?? 0;
                outTokens += step.OutputTokens ?? 0;
                if (last is null || step.EndedAt >= last.EndedAt)
                {
                    last = step;
                }
            }
        }

        var state = active ? FlowState.Active
            : last is null ? FlowState.Idle
            : last.Outcome == FlowStepOutcome.Stopped ? FlowState.Stopped
            : last.Outcome == FlowStepOutcome.Rejected ? FlowState.Rejected
            : last.Status == ChatRunStepStatus.Error ? FlowState.Error
            : FlowState.Done;

        string? result = null;
        if (last is not null)
        {
            result = state == FlowState.Stopped ? "stopped"
                : state == FlowState.Rejected ? "rejected: not run"
                : guardrail
                    ? (last.Status == ChatRunStepStatus.Error ? "blocked" + (FlowText.FirstLine(last.Output, 100) is { } why ? ": " + why : "") : "passed")
                    : FlowText.FirstLine(last.Output);
        }

        return new FlowNodeState(state, count, total, result, calls, inTokens, outTokens);
    }

    /// <summary>Maps every step to a node id (see the class summary for the rules).</summary>
    public static Dictionary<string, string> Map(AgentBlueprint blueprint, IReadOnlyList<FlowStep> steps)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        var byId = new Dictionary<string, FlowStep>(StringComparer.Ordinal);
        foreach (var step in steps)
        {
            if (!byId.ContainsKey(step.Id))
            {
                byId[step.Id] = step;
            }
        }

        // The sub-agent a step works inside: its nearest Agent ancestor that is a sub-agent of the blueprint.
        AgentBlueprint? Context(FlowStep step)
        {
            var parent = step.ParentId;
            for (var guard = 0; parent is not null && guard < 32 && byId.TryGetValue(parent, out var p); guard++)
            {
                if (p.Kind == ChatRunStepKind.Agent && blueprint.FindSubAgent(p.Name) is { } agent)
                {
                    return agent;
                }

                parent = p.ParentId;
            }

            return null;
        }

        // Tools that ask first, by node id, for the approvals.
        bool AsksFirst(string node)
        {
            if (node.StartsWith("tool:", StringComparison.Ordinal))
            {
                return blueprint.FindTool(node.Substring(5))?.RequiresApproval == true;
            }

            var slash = node.IndexOf("/tool:", StringComparison.Ordinal);
            return slash > 0 && blueprint.FindSubAgent(node.Substring(4, slash - 4))?.FindTool(node.Substring(slash + 6))?.RequiresApproval == true;
        }

        var approvals = new List<FlowStep>();
        foreach (var step in steps)
        {
            if (map.ContainsKey(step.Id))
            {
                continue;
            }

            var context = Context(step);
            string node;
            switch (step.Kind)
            {
                case ChatRunStepKind.Approval:
                    approvals.Add(step);
                    continue;
                case ChatRunStepKind.Tool:
                    node = context is not null
                        ? context.FindTool(step.Name) is not null ? FlowIds.SubAgentTool(context.Name, step.Name) : FlowIds.SubAgent(context.Name)
                        : blueprint.FindTool(step.Name) is not null ? FlowIds.Tool(step.Name)
                        : blueprint.FindSubAgentByTool(step.Name) is { } called ? FlowIds.SubAgent(called.Name)
                        : SubAgentOwning(blueprint, step.Name) is { } owner ? FlowIds.SubAgentTool(owner.Name, step.Name)
                        : FlowIds.Other;
                    break;
                case ChatRunStepKind.Model:
                    node = context is not null ? FlowIds.SubAgent(context.Name) : FlowIds.Agent;
                    break;
                case ChatRunStepKind.Agent:
                    node = context is not null ? FlowIds.SubAgent(context.Name)
                        : blueprint.FindSubAgent(step.Name) is not null ? FlowIds.SubAgent(step.Name)
                        : FlowIds.Other;
                    break;
                default:
                    node = context is not null ? FlowIds.SubAgent(context.Name)
                        : blueprint.FindGuardrail(step.Name) is not null ? FlowIds.Guardrail(step.Name)
                        : FlowIds.Other;
                    break;
            }

            map[step.Id] = node;
        }

        // An approved (or still waiting) approval gates the next call of a tool that asks first that
        // starts once it is answered (each call claimed once); while that call has not started, and for an
        // approval that was rejected or never answered (its tool did not run because of it), the tool that
        // asks first that the approval names, or the only one.
        var claimed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var approval in approvals)
        {
            string? node = null;
            var from = approval.EndedAt ?? approval.StartedAt;
            foreach (var step in approval.Interrupted ? Array.Empty<FlowStep>() : steps)
            {
                if (step.Kind == ChatRunStepKind.Tool && step.StartedAt >= from && !claimed.Contains(step.Id)
                    && map.TryGetValue(step.Id, out var toolNode) && AsksFirst(toolNode))
                {
                    claimed.Add(step.Id);
                    node = toolNode;
                    break;
                }
            }

            map[approval.Id] = node ?? GateByName(blueprint, approval) ?? FlowIds.Approval;
        }

        return map;
    }

    private static AgentBlueprint? SubAgentOwning(AgentBlueprint blueprint, string tool)
    {
        foreach (var agent in blueprint.SubAgents)
        {
            if (agent.FindTool(tool) is not null)
            {
                return agent;
            }
        }

        return null;
    }

    private static string? GateByName(AgentBlueprint blueprint, FlowStep approval)
    {
        var gates = new List<(string Node, string Tool)>();
        foreach (var tool in blueprint.Tools)
        {
            if (tool.RequiresApproval)
            {
                gates.Add((FlowIds.Tool(tool.Name), tool.Name));
            }
        }

        foreach (var agent in blueprint.SubAgents)
        {
            foreach (var tool in agent.Tools)
            {
                if (tool.RequiresApproval)
                {
                    gates.Add((FlowIds.SubAgentTool(agent.Name, tool.Name), tool.Name));
                }
            }
        }

        var text = (approval.Name + " " + approval.Input).ToLowerInvariant();
        foreach (var (node, tool) in gates)
        {
            var name = tool.ToLowerInvariant();
            if (text.Contains(name) || text.Contains(name.Replace('_', ' ')))
            {
                return node;
            }
        }

        return gates.Count == 1 ? gates[0].Node : null;
    }
}
