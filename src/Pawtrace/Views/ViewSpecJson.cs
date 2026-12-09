// View specs as JSON, with a source-generated System.Text.Json context (no reflection: NetWasm compiles
// ahead of time). Names are camelCase, enums are lowercase strings ("line", "greaterOrEqual"), unknown
// fields are ignored, and a few shapes models like to send are accepted: a single y column as a string,
// a filter value as a number, a number as a string.
using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using Pawtrace.Data;

namespace Pawtrace.Views;

/// <summary>Reads and writes view specs as JSON.</summary>
public static class ViewSpecJson
{
    public static string Write(ChartSpec spec) => JsonSerializer.Serialize(spec, ViewSpecJsonContext.Default.ChartSpec);

    public static string Write(TableSpec spec) => JsonSerializer.Serialize(spec, ViewSpecJsonContext.Default.TableSpec);

    public static string Write(StatSpec spec) => JsonSerializer.Serialize(spec, ViewSpecJsonContext.Default.StatSpec);

    public static string Write(TimelineSpec spec) => JsonSerializer.Serialize(spec, ViewSpecJsonContext.Default.TimelineSpec);

    /// <summary>A spec of one of Pawtrace's types as JSON; throws for another type.</summary>
    public static string Write(object spec) => spec switch
    {
        ChartSpec c => Write(c),
        TableSpec t => Write(t),
        StatSpec s => Write(s),
        TimelineSpec l => Write(l),
        _ => throw new ArgumentException("Not a Pawtrace view spec: " + spec?.GetType().Name, nameof(spec)),
    };

    /// <summary>Reads a chart spec. Throws <see cref="FormatException"/> with a short reason.</summary>
    public static ChartSpec ReadChart(string json) => Read(json, ViewSpecJsonContext.Default.ChartSpec);

    public static TableSpec ReadTable(string json) => Read(json, ViewSpecJsonContext.Default.TableSpec);

    public static StatSpec ReadStats(string json) => Read(json, ViewSpecJsonContext.Default.StatSpec);

    public static TimelineSpec ReadTimeline(string json) => Read(json, ViewSpecJsonContext.Default.TimelineSpec);

    /// <summary>Reads the spec of a view kind ("chart", "table", "stats", "timeline").</summary>
    public static object Read(string kind, string json) => kind switch
    {
        ViewKinds.Chart => ReadChart(json),
        ViewKinds.Table => ReadTable(json),
        ViewKinds.Stats => ReadStats(json),
        ViewKinds.Timeline => ReadTimeline(json),
        _ => throw new ArgumentException("Not a Pawtrace view kind: " + kind, nameof(kind)),
    };

    private static T Read<T>(string json, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> info)
        where T : class
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new FormatException("The arguments are empty: expected a JSON object.");
        }

        try
        {
            return JsonSerializer.Deserialize(json, info) ?? throw new FormatException("The arguments are null: expected a JSON object.");
        }
        catch (JsonException ex)
        {
            throw new FormatException("The arguments are not valid: " + Clean(ex), ex);
        }
    }

    // STJ's messages carry a path and positions; the reader of a tool result needs the reason and the field.
    private static string Clean(JsonException ex)
    {
        var message = ex.InnerException is FormatException inner ? inner.Message : ex.Message;
        var at = message.IndexOf(" Path:", StringComparison.Ordinal);
        if (at > 0)
        {
            message = message.Substring(0, at);
        }

        if (ex.Path is { Length: > 1 } path && path != "$")
        {
            message = path.Substring(2) + ": " + message;
        }

        return message.TrimEnd('.', ' ') + ".";
    }
}

/// <summary>Lowercase-first enum names ("line", "greaterOrEqual"), read in any case; a clear message for an unknown one.</summary>
public sealed class ViewEnumConverter<T> : JsonConverter<T>
    where T : struct, Enum
{
    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var text = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
        if (text is { Length: > 0 } && Enum.TryParse<T>(text.Replace("_", "").Replace("-", ""), true, out var value) && !int.TryParse(text, out _))
        {
            return value;
        }

        throw new JsonException($"\"{text ?? reader.TokenType.ToString()}\" is not one of " + string.Join(", ", Names()));
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => writer.WriteStringValue(Name(value));

    /// <summary>The JSON name of a value.</summary>
    public static string Name(T value)
    {
        var s = value.ToString();
        return char.ToLowerInvariant(s[0]) + s.Substring(1);
    }

    /// <summary>Every JSON name.</summary>
    public static IEnumerable<string> Names()
    {
        foreach (var name in Enum.GetNames(typeof(T)))
        {
            yield return char.ToLowerInvariant(name[0]) + name.Substring(1);
        }
    }
}

/// <summary>A list of strings, or one string as a list of one.</summary>
public sealed class StringListConverter : JsonConverter<IReadOnlyList<string>>
{
    public override IReadOnlyList<string>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Null:
                return null;
            case JsonTokenType.String:
                return new[] { reader.GetString()! };
            case JsonTokenType.StartArray:
                var list = new List<string>();
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                {
                    if (reader.TokenType != JsonTokenType.String)
                    {
                        throw new JsonException("expected column names (strings)");
                    }

                    list.Add(reader.GetString()!);
                }

                return list;
            default:
                throw new JsonException("expected a column name or a list of them");
        }
    }

    public override void Write(Utf8JsonWriter writer, IReadOnlyList<string> value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var s in value)
        {
            writer.WriteStringValue(s);
        }

        writer.WriteEndArray();
    }
}

/// <summary>A string; a number or true/false is read as its text.</summary>
public sealed class LenientStringConverter : JsonConverter<string>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch
    {
        JsonTokenType.String => reader.GetString(),
        JsonTokenType.Null => null,
        JsonTokenType.True => "true",
        JsonTokenType.False => "false",
        JsonTokenType.Number => System.Text.Encoding.UTF8.GetString(reader.HasValueSequence ? System.Buffers.BuffersExtensions.ToArray(reader.ValueSequence) : reader.ValueSpan.ToArray()),
        _ => throw new JsonException("expected a value (text, a number or true/false)"),
    };

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(value);
}

/// <summary>Inline data in the typed-column shape of <see cref="ChatDatasetJson"/>.</summary>
public sealed class InlineDataConverter : JsonConverter<ChatDataset>
{
    public override ChatDataset? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return null;
        }

        using var document = JsonDocument.ParseValue(ref reader);
        try
        {
            return ChatDatasetJson.Read(document.RootElement, ChatDataset.InlineId);
        }
        catch (FormatException ex)
        {
            throw new JsonException(ex.Message, ex);
        }
    }

    public override void Write(Utf8JsonWriter writer, ChatDataset value, JsonSerializerOptions options) => ChatDatasetJson.Write(value, writer);
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    NumberHandling = JsonNumberHandling.AllowReadingFromString,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(ChartSpec))]
[JsonSerializable(typeof(TableSpec))]
[JsonSerializable(typeof(StatSpec))]
[JsonSerializable(typeof(TimelineSpec))]
internal sealed partial class ViewSpecJsonContext : JsonSerializerContext;
