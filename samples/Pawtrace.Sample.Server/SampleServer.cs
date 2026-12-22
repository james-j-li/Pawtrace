// The sample's web app: the agent over AG-UI at POST /agent, its blueprint at GET /blueprint, its
// datasets at GET /datasets/{id}, a run store for the AI usage page at /runs (see RunEndpoints), a
// health check at GET /health, and CORS for the Pawtrace site's origin. Built here rather than in
// Program.cs so the integration tests can start it in-process.
using AGUI.Server;
using Pawtrace.Data;
using Pawtrace.Usage;
using Microsoft.Extensions.AI;
using Microsoft.Agents.AI.Hosting.AGUI.AspNetCore;

namespace Pawtrace.Sample.Server;

public static class SampleServer
{
    /// <summary>The origins allowed by default: the published demo site and any local one.</summary>
    public static readonly string[] DefaultOrigins = ["https://jamesli.app", "https://james-j-li.github.io"];

    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        configure?.Invoke(builder);

        var setup = ModelSetup.From(builder.Configuration);
        builder.Services.AddAGUIServer();
        // The runs the usage page shows: kept in memory while the server runs (a real app keeps them in
        // its database, behind the same endpoints).
        builder.Services.AddSingleton<IChatRunStore>(new InMemoryChatRunStore());
        // The Pawtrace custom events must be known to the JSON options: the AG-UI server writes each
        // agent update it maps into the event's rawEvent.
        builder.Services.ConfigureHttpJsonOptions(o => AIJsonUtilities.AddAIContentType(o.SerializerOptions, typeof(PawtraceEventContent), "pawtraceEvent"));

        // The site runs on another origin: allow it (Cors:Origins, a list), and any localhost origin.
        var origins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() is { Length: > 0 } configured ? configured : DefaultOrigins;
        builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
            .SetIsOriginAllowed(origin => origins.Contains(origin, StringComparer.OrdinalIgnoreCase) || IsLocal(origin))
            .AllowAnyHeader()
            .WithMethods("GET", "POST")));

        var app = builder.Build();
        var logger = app.Logger;
        var agent = SupportAgent.Create(setup.CreateAgent, setup.Model, logger);
        var blueprintJson = SupportAgent.Blueprint(setup.Model, setup.Model).ToJson();
        logger.LogInformation("Support agent on {Provider} ({Model}). Allowed origins: {Origins} and localhost.", setup.Provider, setup.Model, string.Join(", ", origins));

        // A page on a public origin (GitHub Pages) calling a server on this machine: Chrome asks the
        // server's consent in the preflight (Private Network Access).
        app.Use(async (context, next) =>
        {
            if (HttpMethods.IsOptions(context.Request.Method) && context.Request.Headers.ContainsKey("Access-Control-Request-Private-Network"))
            {
                context.Response.Headers["Access-Control-Allow-Private-Network"] = "true";
            }

            await next();
        });
        app.UseCors();

        app.MapGet("/health", () => Results.Json(new Dictionary<string, string>
        {
            ["status"] = "ok",
            ["agent"] = SupportAgent.Name,
            ["provider"] = setup.Provider,
            ["model"] = setup.Model,
        }));
        app.MapGet("/blueprint", () => Results.Text(blueprintJson, "application/json"));
        // The datasets the agent's views name, as typed-column JSON (Pawtrace's ChatDatasetJson).
        app.MapGet("/datasets", () => Results.Json(SupportAgent.Data.Ids));
        app.MapGet("/datasets/{id}", async (string id, CancellationToken ct) =>
        {
            if (!SupportAgent.Data.Contains(id))
            {
                return Results.NotFound();
            }

            var dataset = await SupportAgent.Data.GetAsync(id, ct);
            return Results.Text(ChatDatasetJson.Write(dataset), "application/json");
        });
        app.MapRunEndpoints("/runs", app.Services.GetRequiredService<IChatRunStore>());
        // The stream options (endpoint metadata, which MapAGUIServer reads) write the Pawtrace contents
        // as CUSTOM events.
        app.MapAGUIServer("/agent", agent).WithMetadata(PawtraceEventContent.Register(new AGUIStreamOptions()));
        return app;
    }

    private static bool IsLocal(string origin) =>
        Uri.TryCreate(origin, UriKind.Absolute, out var uri) && (uri.IsLoopback || uri.Host == "localhost");
}
