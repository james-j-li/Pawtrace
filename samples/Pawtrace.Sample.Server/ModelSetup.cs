// Which model the agent runs on, from configuration (appsettings.json, environment variables, user
// secrets). Keys and credentials stay on the server. With nothing configured, the scripted model.
//
//   Model:Provider              Scripted (default), Foundry, AzureOpenAI or OpenAI
//   Foundry:ProjectEndpoint     https://<resource>.services.ai.azure.com/api/projects/<project>
//   Foundry:Model               a model deployment in the project, e.g. gpt-4o-mini
//   AzureOpenAI:Endpoint        https://<resource>.openai.azure.com/
//   AzureOpenAI:Deployment      the chat deployment
//   AzureOpenAI:ApiKey          optional; without it, DefaultAzureCredential
//   OpenAI:ApiKey, OpenAI:Model
//   Scripted:DelayMs            the scripted model's pause per step (default 120)
//
// As environment variables, ":" becomes "__" (Foundry__ProjectEndpoint).
using System.ClientModel;
using Azure.AI.OpenAI;
using Azure.AI.Projects;
using Azure.Identity;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using OpenAI;
using OpenAI.Chat;

namespace Pawtrace.Sample.Server;

public sealed record ModelSetup(string Provider, string Model, Func<ChatClientAgentOptions, AIAgent> CreateAgent)
{
    public static ModelSetup From(IConfiguration config)
    {
        var provider = config["Model:Provider"] is { Length: > 0 } p ? p
            : config["Foundry:ProjectEndpoint"] is { Length: > 0 } ? "Foundry"
            : config["AzureOpenAI:Endpoint"] is { Length: > 0 } ? "AzureOpenAI"
            : config["OpenAI:ApiKey"] is { Length: > 0 } ? "OpenAI"
            : "Scripted";

        switch (provider.ToLowerInvariant())
        {
            case "foundry":
            {
                var model = Required(config, "Foundry:Model");
                var project = new AIProjectClient(new Uri(Required(config, "Foundry:ProjectEndpoint")), new DefaultAzureCredential());
                return new("Azure AI Foundry", model, options => project.AsAIAgent(WithModel(options, model)));
            }

            case "azureopenai":
            {
                var deployment = Required(config, "AzureOpenAI:Deployment");
                var endpoint = new Uri(Required(config, "AzureOpenAI:Endpoint"));
                var client = config["AzureOpenAI:ApiKey"] is { Length: > 0 } key
                    ? new AzureOpenAIClient(endpoint, new ApiKeyCredential(key))
                    : new AzureOpenAIClient(endpoint, new DefaultAzureCredential());
                return new("Azure OpenAI", deployment, options => client.GetChatClient(deployment).AsAIAgent(options));
            }

            case "openai":
            {
                var model = config["OpenAI:Model"] is { Length: > 0 } m ? m : "gpt-4o-mini";
                var client = new OpenAIClient(Required(config, "OpenAI:ApiKey"));
                return new("OpenAI", model, options => client.GetChatClient(model).AsAIAgent(options));
            }

            case "scripted":
            {
                var delay = TimeSpan.FromMilliseconds(config.GetValue("Scripted:DelayMs", 120));
                return new("Scripted model (no model behind it)", ScriptedChatClient.ModelId, options => new ScriptedChatClient(delay).AsAIAgent(options));
            }

            default:
                throw new InvalidOperationException($"Unknown Model:Provider '{provider}'. Use Scripted, Foundry, AzureOpenAI or OpenAI.");
        }
    }

    private static ChatClientAgentOptions WithModel(ChatClientAgentOptions options, string model)
    {
        options.ChatOptions ??= new ChatOptions();
        options.ChatOptions.ModelId = model;
        return options;
    }

    private static string Required(IConfiguration config, string key) =>
        config[key] is { Length: > 0 } value ? value : throw new InvalidOperationException($"Set {key} (appsettings.json, an environment variable or user secrets).");
}
