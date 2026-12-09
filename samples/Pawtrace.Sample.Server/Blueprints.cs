// Builds a Pawtrace AgentBlueprint from an agent's real definition: its tools (name, description,
// JSON schema, whether they ask first), guardrails and sub-agents. Served as JSON at GET /blueprint.
using System.Text.Json;
using Microsoft.Extensions.AI;

namespace Pawtrace.Sample.Server;

public static class Blueprints
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public static AgentBlueprint Agent(string name, string? description, string? model, string? instructions,
        IEnumerable<AITool> tools, IEnumerable<AgentGuardrail> guardrails, IEnumerable<AgentBlueprint> subAgents, string? toolName = null) =>
        new(name)
        {
            Description = description,
            Model = model,
            Instructions = instructions,
            ToolName = toolName,
            Tools = tools.OfType<AIFunction>().Select(Tool).ToArray(),
            Guardrails = guardrails.ToArray(),
            SubAgents = subAgents.ToArray(),
        };

    /// <summary>A tool as the blueprint shows it. A tool wrapped in ApprovalRequiredAIFunction asks first.</summary>
    public static AgentTool Tool(AIFunction function) =>
        new(function.Name, function.Description)
        {
            RequiresApproval = function is ApprovalRequiredAIFunction,
            ParametersJson = JsonSerializer.Serialize(function.JsonSchema, Indented),
        };
}
