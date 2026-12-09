// Pawtrace's view tools (show_chart, show_table, show_stats, show_timeline) as Agent Framework tools: an
// AIFunction with the tool's own name, description and JSON Schema (PawtraceViewTools), which checks the
// call against the server's datasets and returns what was shown, or what to fix ("Error: ..."), to the
// model. The browser draws the view from the same arguments (AgUiOptions.ViewTools).
using System.Text.Json;
using Microsoft.Extensions.AI;
using Pawtrace.Data;
using Pawtrace.Views;

namespace Pawtrace.Sample.Server;

public sealed class ViewToolFunction(ViewToolDefinition tool, PawtraceViewTools tools, IChatDataSource source) : AIFunction
{
    private readonly JsonElement _schema = JsonDocument.Parse(tool.ParametersSchema).RootElement.Clone();

    /// <summary>The view tools, checking against <paramref name="source"/>.</summary>
    public static IEnumerable<AITool> All(IChatDataSource source)
    {
        var tools = PawtraceViewTools.Default;
        return tools.Tools.Select(t => (AITool)new ViewToolFunction(t, tools, source));
    }

    public override string Name => tool.Name;

    public override string Description => tool.Description;

    public override JsonElement JsonSchema => _schema;

    protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(arguments.ToDictionary(a => a.Key, a => a.Value), AIJsonUtilities.DefaultOptions);
        var result = await tools.RunAsync(tool.Name, json, source, cancellationToken);
        return result.Ok ? result.Result : "Error: " + result.Result;
    }
}
