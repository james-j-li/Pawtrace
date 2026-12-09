// How an agent is built: its model and instructions, the tools it may call, the guardrails around it,
// its sub-agents and data sources. Plain classes the app fills in (from its own agent definition);
// PtAgentFlow draws it and maps a live ChatRun onto it. No reflection.
using System;
using System.Collections.Generic;

namespace Pawtrace;

/// <summary>Where a guardrail checks.</summary>
public enum GuardrailStage
{
    /// <summary>Checks the person's message before the model sees it.</summary>
    Input,

    /// <summary>Checks the reply before the person sees it.</summary>
    Output,

    /// <summary>Checks a tool's arguments or result.</summary>
    Tool,
}

/// <summary>A tool the agent may call.</summary>
public sealed class AgentTool
{
    public AgentTool(string name, string? description = null)
    {
        Name = name ?? throw new ArgumentNullException(nameof(name));
        Description = description;
    }

    /// <summary>The tool's name as the model calls it ("query_orders"). A Tool step with this name maps here.</summary>
    public string Name { get; }

    /// <summary>What it does, in a sentence.</summary>
    public string? Description { get; }

    /// <summary>The agent asks the person before it runs (an approval gate).</summary>
    public bool RequiresApproval { get; init; }

    /// <summary>The tool's parameters as JSON Schema text, shown as is.</summary>
    public string? ParametersJson { get; init; }
}

/// <summary>A check around the agent: a PII filter, a prompt-injection check, a policy check.</summary>
public sealed class AgentGuardrail
{
    public AgentGuardrail(string name, GuardrailStage stage, string? description = null)
    {
        Name = name ?? throw new ArgumentNullException(nameof(name));
        Stage = stage;
        Description = description;
    }

    /// <summary>Its name. A Custom step with this name maps here: Done is "passed", Error is "blocked".</summary>
    public string Name { get; }

    public GuardrailStage Stage { get; }

    /// <summary>What it checks and what it does when the check fails: the rule, in words.</summary>
    public string? Description { get; }
}

/// <summary>Something the agent reads from: a knowledge base, a database, a document store.</summary>
public sealed class AgentDataSource
{
    public AgentDataSource(string name, string? description = null)
    {
        Name = name ?? throw new ArgumentNullException(nameof(name));
        Description = description;
    }

    public string Name { get; }

    public string? Description { get; }
}

/// <summary>
/// How an agent is built: what <see cref="PtAgentFlow"/> draws. A run's steps map onto it by kind and
/// name (see <see cref="AgentFlowState"/>).
/// </summary>
public sealed partial class AgentBlueprint
{
    public AgentBlueprint(string name) => Name = name ?? throw new ArgumentNullException(nameof(name));

    /// <summary>The agent's name. An Agent step with this name maps to this agent when it is a sub-agent.</summary>
    public string Name { get; }

    /// <summary>
    /// For a sub-agent that its parent calls as a tool (Agent Framework's <c>AsAIFunction</c>): the
    /// tool's name ("billing_specialist"). A Tool step with this name maps to this sub-agent.
    /// </summary>
    public string? ToolName { get; init; }

    /// <summary>What the agent is for, in a sentence.</summary>
    public string? Description { get; init; }

    /// <summary>The model it runs on, as the app names it.</summary>
    public string? Model { get; init; }

    /// <summary>The system prompt. The flow shows a few lines; the detail pane shows all of it.</summary>
    public string? Instructions { get; init; }

    public IReadOnlyList<AgentTool> Tools { get; init; } = Array.Empty<AgentTool>();

    public IReadOnlyList<AgentGuardrail> Guardrails { get; init; } = Array.Empty<AgentGuardrail>();

    /// <summary>Agents this one hands work to. Their steps nest under an Agent step of the same name.</summary>
    public IReadOnlyList<AgentBlueprint> SubAgents { get; init; } = Array.Empty<AgentBlueprint>();

    public IReadOnlyList<AgentDataSource> DataSources { get; init; } = Array.Empty<AgentDataSource>();

    /// <summary>The tool with this name, or null.</summary>
    public AgentTool? FindTool(string name)
    {
        foreach (var tool in Tools)
        {
            if (string.Equals(tool.Name, name, StringComparison.Ordinal))
            {
                return tool;
            }
        }

        return null;
    }

    /// <summary>The guardrail with this name, or null.</summary>
    public AgentGuardrail? FindGuardrail(string name)
    {
        foreach (var guardrail in Guardrails)
        {
            if (string.Equals(guardrail.Name, name, StringComparison.Ordinal))
            {
                return guardrail;
            }
        }

        return null;
    }

    /// <summary>The sub-agent its parent calls as the tool <paramref name="toolName"/> (see <see cref="ToolName"/>), or null.</summary>
    public AgentBlueprint? FindSubAgentByTool(string toolName)
    {
        foreach (var agent in SubAgents)
        {
            if (agent.ToolName is { } name && string.Equals(name, toolName, StringComparison.Ordinal))
            {
                return agent;
            }
        }

        return null;
    }

    /// <summary>The sub-agent with this name, or null.</summary>
    public AgentBlueprint? FindSubAgent(string name)
    {
        foreach (var agent in SubAgents)
        {
            if (string.Equals(agent.Name, name, StringComparison.Ordinal))
            {
                return agent;
            }
        }

        return null;
    }
}
