// The blueprint as JSON, so an agent server can describe itself (GET /blueprint) and the browser draws
// exactly the agent that runs. A documented, versioned shape (docs/agent-framework.md, "The blueprint
// endpoint"), serialized by a source-generated System.Text.Json context: no reflection.
//
// {
//   "format": "pawtrace.blueprint", "version": 1,
//   "agent": {
//     "name": "Support agent", "description": "...", "model": "gpt-4o-mini", "instructions": "...",
//     "tools": [ { "name": "issue_refund", "description": "...", "requiresApproval": true, "parameters": { JSON Schema } } ],
//     "guardrails": [ { "name": "PII filter", "stage": "input", "description": "..." } ],
//     "subAgents": [ { "name": "Billing specialist", "toolName": "billing_specialist", ...same fields } ],
//     "dataSources": [ { "name": "Help centre", "description": "..." } ]
//   }
// }
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pawtrace;

public sealed partial class AgentBlueprint
{
    /// <summary>The value of the JSON's "format" field.</summary>
    public const string JsonFormat = "pawtrace.blueprint";

    /// <summary>The version of the JSON shape this build writes, and the newest it reads.</summary>
    public const int JsonVersion = 1;

    /// <summary>The blueprint as JSON (see the shape in docs/agent-framework.md).</summary>
    public string ToJson()
    {
        var document = new BlueprintDocument { Format = JsonFormat, Version = JsonVersion, Agent = BlueprintAgentDto.From(this) };
        return JsonSerializer.Serialize(document, BlueprintJsonContext.Default.BlueprintDocument);
    }

    /// <summary>
    /// Reads a blueprint written by <see cref="ToJson"/> or by a server that follows the same shape.
    /// Unknown fields are ignored. Throws <see cref="FormatException"/> when the text is not a Pawtrace
    /// blueprint or comes from a newer version of the shape.
    /// </summary>
    public static AgentBlueprint FromJson(string json)
    {
        BlueprintDocument? document;
        try
        {
            document = JsonSerializer.Deserialize(json ?? throw new ArgumentNullException(nameof(json)), BlueprintJsonContext.Default.BlueprintDocument);
        }
        catch (JsonException ex)
        {
            throw new FormatException("This is not a Pawtrace blueprint: " + ex.Message, ex);
        }

        if (document is null || document.Format != JsonFormat)
        {
            throw new FormatException($"This is not a Pawtrace blueprint: \"format\" must be \"{JsonFormat}\".");
        }

        if (document.Version < 1 || document.Version > JsonVersion)
        {
            throw new FormatException($"The blueprint is version {document.Version}; this Pawtrace reads up to version {JsonVersion}.");
        }

        return (document.Agent ?? throw new FormatException("The blueprint has no \"agent\".")).ToBlueprint();
    }
}

internal sealed class BlueprintDocument
{
    public string? Format { get; set; }

    public int Version { get; set; }

    public BlueprintAgentDto? Agent { get; set; }
}

internal sealed class BlueprintAgentDto
{
    public string? Name { get; set; }

    public string? ToolName { get; set; }

    public string? Description { get; set; }

    public string? Model { get; set; }

    public string? Instructions { get; set; }

    public List<BlueprintToolDto>? Tools { get; set; }

    public List<BlueprintGuardrailDto>? Guardrails { get; set; }

    public List<BlueprintAgentDto>? SubAgents { get; set; }

    public List<BlueprintNamedDto>? DataSources { get; set; }

    public static BlueprintAgentDto From(AgentBlueprint b) => new()
    {
        Name = b.Name,
        ToolName = b.ToolName,
        Description = b.Description,
        Model = b.Model,
        Instructions = b.Instructions,
        Tools = b.Tools.Select(t => new BlueprintToolDto
        {
            Name = t.Name,
            Description = t.Description,
            RequiresApproval = t.RequiresApproval ? true : null,
            Parameters = BlueprintToolDto.Schema(t.ParametersJson),
        }).ToList(),
        Guardrails = b.Guardrails.Select(g => new BlueprintGuardrailDto { Name = g.Name, Stage = BlueprintGuardrailDto.StageName(g.Stage), Description = g.Description }).ToList(),
        SubAgents = b.SubAgents.Count > 0 ? b.SubAgents.Select(From).ToList() : null,
        DataSources = b.DataSources.Count > 0 ? b.DataSources.Select(d => new BlueprintNamedDto { Name = d.Name, Description = d.Description }).ToList() : null,
    };

    public AgentBlueprint ToBlueprint() => new(Required(Name, "agent"))
    {
        ToolName = ToolName,
        Description = Description,
        Model = Model,
        Instructions = Instructions,
        Tools = (Tools ?? []).Select(t => new AgentTool(Required(t.Name, "tool"), t.Description)
        {
            RequiresApproval = t.RequiresApproval == true,
            ParametersJson = BlueprintToolDto.SchemaText(t.Parameters),
        }).ToArray(),
        Guardrails = (Guardrails ?? []).Select(g => new AgentGuardrail(Required(g.Name, "guardrail"), BlueprintGuardrailDto.ParseStage(g.Stage), g.Description)).ToArray(),
        SubAgents = (SubAgents ?? []).Select(a => a.ToBlueprint()).ToArray(),
        DataSources = (DataSources ?? []).Select(d => new AgentDataSource(Required(d.Name, "data source"), d.Description)).ToArray(),
    };

    private static string Required(string? name, string what) =>
        string.IsNullOrEmpty(name) ? throw new FormatException($"A {what} in the blueprint has no \"name\".") : name!;
}

internal sealed class BlueprintToolDto
{
    public string? Name { get; set; }

    public string? Description { get; set; }

    public bool? RequiresApproval { get; set; }

    /// <summary>The parameters' JSON Schema, as a JSON value (a string when the text was not JSON).</summary>
    public JsonElement? Parameters { get; set; }

    public static JsonElement? Schema(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(text!);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            using var document = JsonDocument.Parse(JsonSerializer.Serialize(text!, BlueprintJsonContext.Default.String));
            return document.RootElement.Clone();
        }
    }

    // The schema as indented text, for the flow view's detail pane.
    public static string? SchemaText(JsonElement? schema)
    {
        if (schema is not { } value || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            return value.GetString();
        }

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            value.WriteTo(writer);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }
}

internal sealed class BlueprintGuardrailDto
{
    public string? Name { get; set; }

    public string? Stage { get; set; }

    public string? Description { get; set; }

    public static string StageName(GuardrailStage stage) => stage switch
    {
        GuardrailStage.Output => "output",
        GuardrailStage.Tool => "tool",
        _ => "input",
    };

    public static GuardrailStage ParseStage(string? stage) => stage?.ToLowerInvariant() switch
    {
        "output" => GuardrailStage.Output,
        "tool" => GuardrailStage.Tool,
        "input" or null => GuardrailStage.Input,
        _ => throw new FormatException($"Unknown guardrail stage \"{stage}\": use input, output or tool."),
    };
}

internal sealed class BlueprintNamedDto
{
    public string? Name { get; set; }

    public string? Description { get; set; }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = true)]
[JsonSerializable(typeof(BlueprintDocument))]
[JsonSerializable(typeof(string))]
internal sealed partial class BlueprintJsonContext : JsonSerializerContext;
