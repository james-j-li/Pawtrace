// Runs, pages, summaries and facets as JSON (camelCase, enums as lower-case words, nulls left out), by a
// source-generated System.Text.Json context: no reflection, as NetWasm compiles ahead of time. And a
// query as a URL's query string, so a server store answers GET /runs?from=...&model=... (docs/usage.md).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Pawtrace.Views;

namespace Pawtrace.Usage;

/// <summary>Reads and writes the usage records and answers as JSON, and queries as query strings.</summary>
public static class ChatRunJson
{
    public static string Write(ChatRunRecord record) => JsonSerializer.Serialize(record, ChatRunJsonContext.Default.ChatRunRecord);

    public static string Write(ChatRunPage page) => JsonSerializer.Serialize(page, ChatRunJsonContext.Default.ChatRunPage);

    public static string Write(ChatUsageSummary summary) => JsonSerializer.Serialize(summary, ChatRunJsonContext.Default.ChatUsageSummary);

    public static string Write(ChatRunFacets facets) => JsonSerializer.Serialize(facets, ChatRunJsonContext.Default.ChatRunFacets);

    /// <summary>Several runs as a JSON array.</summary>
    public static string Write(IReadOnlyList<ChatRunRecord> records) => JsonSerializer.Serialize(records, ChatRunJsonContext.Default.IReadOnlyListChatRunRecord);

    public static ChatRunRecord ReadRecord(string json) => Read(json, ChatRunJsonContext.Default.ChatRunRecord, "run");

    public static ChatRunPage ReadPage(string json) => Read(json, ChatRunJsonContext.Default.ChatRunPage, "page of runs");

    public static ChatUsageSummary ReadSummary(string json) => Read(json, ChatRunJsonContext.Default.ChatUsageSummary, "usage summary");

    public static ChatRunFacets ReadFacets(string json) => Read(json, ChatRunJsonContext.Default.ChatRunFacets, "run facets");

    public static IReadOnlyList<ChatRunRecord> ReadRecords(string json) => Read(json, ChatRunJsonContext.Default.IReadOnlyListChatRunRecord, "list of runs");

    private static T Read<T>(string json, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> info, string what)
    {
        try
        {
            return JsonSerializer.Deserialize(json ?? throw new ArgumentNullException(nameof(json)), info)
                ?? throw new FormatException($"The JSON is not a {what}.");
        }
        catch (JsonException ex)
        {
            throw new FormatException($"The JSON is not a {what}: {ex.Message}", ex);
        }
    }

    // ---- queries as query strings -------------------------------------------------------------------

    /// <summary>
    /// The query as a URL query string, without the "?": <c>from=2026-12-01T00:00:00.0000000+00:00&amp;model=gpt&amp;sort=cost&amp;desc=true&amp;skip=0&amp;take=50</c>.
    /// Filters that are not set are left out.
    /// </summary>
    public static string ToQueryString(ChatRunQuery query)
    {
        var parts = new List<string>();
        void Add(string name, string? value)
        {
            if (value is { Length: > 0 })
            {
                parts.Add(name + "=" + Uri.EscapeDataString(value));
            }
        }

        Add("from", query.From?.ToString("o", CultureInfo.InvariantCulture));
        Add("to", query.To?.ToString("o", CultureInfo.InvariantCulture));
        Add("model", query.Model);
        Add("agent", query.Agent);
        Add("outcome", query.Outcome is { } o ? ViewEnumConverter<RunRecordOutcome>.Name(o) : null);
        Add("text", query.Text);
        Add("sort", ViewEnumConverter<ChatRunSort>.Name(query.Sort));
        Add("desc", query.Descending ? "true" : "false");
        Add("skip", query.Skip.ToString(CultureInfo.InvariantCulture));
        Add("take", query.Take.ToString(CultureInfo.InvariantCulture));
        return string.Join("&", parts);
    }

    /// <summary>The summary's own parameters, to add to <see cref="ToQueryString"/>: <c>bucket=day&amp;offset=60</c> (minutes).</summary>
    public static string ToQueryString(ChatUsageBucket bucket, TimeSpan offset) =>
        "bucket=" + ViewEnumConverter<ChatUsageBucket>.Name(bucket) + "&offset=" + ((int)Math.Round(offset.TotalMinutes)).ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// A query from a URL's parameters (<paramref name="get"/> returns a parameter's value or null), as
    /// <see cref="ToQueryString(ChatRunQuery)"/> writes them. Throws <see cref="FormatException"/> for a
    /// value that does not parse.
    /// </summary>
    public static ChatRunQuery ParseQuery(Func<string, string?> get)
    {
        if (get is null)
        {
            throw new ArgumentNullException(nameof(get));
        }

        static string? Value(string? s) => string.IsNullOrWhiteSpace(s) ? null : s!.Trim();
        DateTimeOffset? Date(string name) => Value(get(name)) is { } s
            ? DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) ? d : throw new FormatException($"\"{name}\" is not a date: {s}")
            : null;
        int Int(string name, int fallback) => Value(get(name)) is { } s
            ? int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : throw new FormatException($"\"{name}\" is not a whole number: {s}")
            : fallback;

        return new ChatRunQuery
        {
            From = Date("from"),
            To = Date("to"),
            Model = Value(get("model")),
            Agent = Value(get("agent")),
            Outcome = Value(get("outcome")) is { } o ? ParseEnum<RunRecordOutcome>(o, "outcome") : null,
            Text = Value(get("text")),
            Sort = Value(get("sort")) is { } s ? ParseEnum<ChatRunSort>(s, "sort") : ChatRunSort.Started,
            Descending = Value(get("desc")) is not { } d || !string.Equals(d, "false", StringComparison.OrdinalIgnoreCase),
            Skip = Math.Max(0, Int("skip", 0)),
            Take = Math.Max(0, Math.Min(ChatRunQuery.MaxTake, Int("take", 50))),
        };
    }

    /// <summary>The bucket and offset of a summary request (<c>bucket=day&amp;offset=60</c>); a day at UTC by default.</summary>
    public static (ChatUsageBucket Bucket, TimeSpan Offset) ParseBucket(Func<string, string?> get)
    {
        var bucket = get("bucket") is { Length: > 0 } b ? ParseEnum<ChatUsageBucket>(b, "bucket") : ChatUsageBucket.Day;
        var offset = get("offset") is { Length: > 0 } o
            ? int.TryParse(o, NumberStyles.Integer, CultureInfo.InvariantCulture, out var minutes) && Math.Abs(minutes) <= 14 * 60
                ? TimeSpan.FromMinutes(minutes)
                : throw new FormatException($"\"offset\" must be minutes from UTC (-840 to 840): {o}")
            : TimeSpan.Zero;
        return (bucket, offset);
    }

    private static T ParseEnum<T>(string text, string name)
        where T : struct, Enum
    {
        if (!int.TryParse(text, out _) && Enum.TryParse<T>(text.Replace("_", "").Replace("-", ""), true, out var value))
        {
            return value;
        }

        throw new FormatException($"\"{name}\" must be one of {string.Join(", ", ViewEnumConverter<T>.Names())}: {text}");
    }

    /// <summary>Runs as CSV (RFC 4180), one line each, for an export.</summary>
    public static string ToCsv(IEnumerable<ChatRunRecord> records, string currency = "")
    {
        var text = new StringBuilder();
        text.Append("id,started,duration_ms,agent,model,models,input_tokens,output_tokens,cached_input_tokens,cost")
            .Append(currency.Length > 0 ? "_" + currency : "")
            .Append(",outcome,tool_calls,steps,title,error\r\n");
        foreach (var r in records)
        {
            void Field(string? value)
            {
                Pawtrace.Data.ChatCsv.Field(text, value ?? "");
                text.Append(',');
            }

            var models = new StringBuilder();
            foreach (var m in r.Models)
            {
                models.Append(models.Length > 0 ? ";" : "").Append(m.Model);
            }

            Field(r.Id);
            Field(r.StartedAt.ToString("o", CultureInfo.InvariantCulture));
            Field(Math.Round(r.DurationMs).ToString(CultureInfo.InvariantCulture));
            Field(r.Agent);
            Field(r.Model);
            Field(models.ToString());
            Field(r.InputTokens.ToString(CultureInfo.InvariantCulture));
            Field(r.OutputTokens.ToString(CultureInfo.InvariantCulture));
            Field(r.CachedInputTokens.ToString(CultureInfo.InvariantCulture));
            Field(r.Cost?.ToString("0.######", CultureInfo.InvariantCulture));
            Field(ViewEnumConverter<RunRecordOutcome>.Name(r.Outcome));
            Field(r.ToolCalls.ToString(CultureInfo.InvariantCulture));
            Field(r.StepCount.ToString(CultureInfo.InvariantCulture));
            Field(r.Title);
            Pawtrace.Data.ChatCsv.Field(text, r.Error ?? "");
            text.Append("\r\n");
        }

        return text.ToString();
    }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    NumberHandling = JsonNumberHandling.AllowReadingFromString)]
[JsonSerializable(typeof(ChatRunRecord))]
[JsonSerializable(typeof(IReadOnlyList<ChatRunRecord>))]
[JsonSerializable(typeof(ChatRunPage))]
[JsonSerializable(typeof(ChatUsageSummary))]
[JsonSerializable(typeof(ChatRunFacets))]
internal sealed partial class ChatRunJsonContext : JsonSerializerContext;
