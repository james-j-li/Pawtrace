// The run store's endpoints, as Pawtrace.AgUi's HttpChatRunStore calls them (docs/usage.md):
//   POST {path}            keep a run (ChatRunRecord JSON)       -> 204
//   GET  {path}?query      a page of runs, without their steps   -> {"items":[...],"total":n}
//   GET  {path}/summary    the same filters in time buckets      -> ChatUsageSummary (+ bucket, offset)
//   GET  {path}/facets     models, agents, first and last run    -> ChatRunFacets
//   GET  {path}/{id}       one run with its steps                -> ChatRunRecord, or 404
// A bad parameter answers 400 with the reason. Any IChatRunStore can stand behind them.
using Pawtrace.Usage;

namespace Pawtrace.Sample.Server;

public static class RunEndpoints
{
    /// <summary>The largest run body accepted, in bytes (steps with long tool outputs included).</summary>
    public const int MaxBody = 4 * 1024 * 1024;

    public static IEndpointRouteBuilder MapRunEndpoints(this IEndpointRouteBuilder app, string path, IChatRunStore store)
    {
        path = "/" + path.Trim('/');

        app.MapPost(path, async (HttpRequest request, CancellationToken ct) =>
        {
            if (request.ContentLength > MaxBody)
            {
                return Results.Problem("The run is larger than " + MaxBody + " bytes.", statusCode: 413);
            }

            using var reader = new StreamReader(request.Body);
            var json = await reader.ReadToEndAsync(ct);
            ChatRunRecord record;
            try
            {
                record = ChatRunJson.ReadRecord(json);
            }
            catch (FormatException ex)
            {
                return Results.BadRequest(ex.Message);
            }

            if (string.IsNullOrWhiteSpace(record.Id))
            {
                return Results.BadRequest("A run needs an id.");
            }

            await store.SaveAsync(record, ct);
            return Results.NoContent();
        });

        app.MapGet(path, async (HttpRequest request, CancellationToken ct) =>
        {
            if (!TryQuery(request, out var query, out var problem))
            {
                return problem!;
            }

            var page = await store.QueryAsync(query!, ct);
            // A page lists runs; their steps come one run at a time ({path}/{id}).
            var items = page.Items.Select(r => r.Steps is null ? r : r with { Steps = null }).ToArray();
            return Results.Text(ChatRunJson.Write(page with { Items = items }), "application/json");
        });

        app.MapGet(path + "/summary", async (HttpRequest request, CancellationToken ct) =>
        {
            if (!TryQuery(request, out var query, out var problem))
            {
                return problem!;
            }

            try
            {
                var (bucket, offset) = ChatRunJson.ParseBucket(n => request.Query[n].FirstOrDefault());
                return Results.Text(ChatRunJson.Write(await store.SummarizeAsync(query!, bucket, offset, ct)), "application/json");
            }
            catch (Exception ex) when (ex is FormatException or ArgumentOutOfRangeException)
            {
                return Results.BadRequest(ex.Message);
            }
        });

        app.MapGet(path + "/facets", async (CancellationToken ct) =>
            Results.Text(ChatRunJson.Write(await store.FacetsAsync(ct)), "application/json"));

        app.MapGet(path + "/{id}", async (string id, CancellationToken ct) =>
            await store.GetAsync(id, ct) is { } record
                ? Results.Text(ChatRunJson.Write(record), "application/json")
                : Results.NotFound());

        return app;
    }

    private static bool TryQuery(HttpRequest request, out ChatRunQuery? query, out IResult? problem)
    {
        try
        {
            query = ChatRunJson.ParseQuery(n => request.Query[n].FirstOrDefault());
            problem = null;
            return true;
        }
        catch (FormatException ex)
        {
            query = null;
            problem = Results.BadRequest(ex.Message);
            return false;
        }
    }
}
