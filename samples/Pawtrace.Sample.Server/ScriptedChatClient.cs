// The "scripted model": a deterministic IChatClient that stands in for a real model when none is
// configured, so the sample, its tests and CI run with no key. It reads the conversation as a real
// model would (the person's latest message, the tool results so far) and answers with the next tool
// call or the final text, with token usage. It plays the demo's scenarios: a refund (with the Billing
// specialist and an approval), a parcel whose carrier API fails, a revenue question answered with a
// chart and a table (Pawtrace's view tools), and a help-centre search for anything else. Agent Framework does the rest for real: it runs the tools, asks for the approval and streams
// it all over AG-UI.
using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace Pawtrace.Sample.Server;

public sealed class ScriptedChatClient(TimeSpan delay) : IChatClient
{
    public const string ModelId = "scripted-model";

    // One model call: the tool calls it asks for, or the text it answers with; and its token counts.
    private sealed record Turn(IReadOnlyList<FunctionCallContent> Calls, string? Text, long InputTokens, long OutputTokens);

    public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var updates = new List<ChatResponseUpdate>();
        await foreach (var update in GetStreamingResponseAsync(messages, options, cancellationToken))
        {
            updates.Add(update);
        }

        return updates.ToChatResponse();
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var turn = Next(messages.ToList(), options?.Instructions ?? "");
        var responseId = "resp_" + Guid.NewGuid().ToString("N")[..12];
        await Wait(cancellationToken);

        if (turn.Calls.Count > 0)
        {
            yield return new ChatResponseUpdate(ChatRole.Assistant, [.. turn.Calls]) { ResponseId = responseId, ModelId = ModelId };
        }
        else if (turn.Text is { } text)
        {
            var messageId = "msg_" + Guid.NewGuid().ToString("N")[..12];
            foreach (var word in Words(text))
            {
                await Wait(cancellationToken);
                yield return new ChatResponseUpdate(ChatRole.Assistant, word) { ResponseId = responseId, MessageId = messageId, ModelId = ModelId };
            }
        }

        yield return new ChatResponseUpdate(ChatRole.Assistant, [new UsageContent(new UsageDetails
        {
            InputTokenCount = turn.InputTokens,
            OutputTokenCount = turn.OutputTokens,
            TotalTokenCount = turn.InputTokens + turn.OutputTokens,
        })])
        {
            ResponseId = responseId,
            ModelId = ModelId,
            FinishReason = turn.Calls.Count > 0 ? ChatFinishReason.ToolCalls : ChatFinishReason.Stop,
        };
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType.IsInstanceOfType(this) ? this
        : serviceType == typeof(ChatClientMetadata) ? new ChatClientMetadata("scripted", null, ModelId)
        : null;

    public void Dispose()
    {
    }

    private Task Wait(CancellationToken ct) => delay > TimeSpan.Zero ? Task.Delay(delay, ct) : Task.CompletedTask;

    private static IEnumerable<string> Words(string text)
    {
        var words = text.Split(' ');
        for (var i = 0; i < words.Length; i++)
        {
            yield return i < words.Length - 1 ? words[i] + " " : words[i];
        }
    }

    // The next model call for the conversation: which scenario the person's latest message starts, and
    // how far its tool calls have got.
    private static Turn Next(List<ChatMessage> messages, string instructions)
    {
        var start = messages.FindLastIndex(m => m.Role == ChatRole.User && !string.IsNullOrWhiteSpace(m.Text));
        var prompt = start >= 0 ? messages[start].Text : "";
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        var results = new List<(string Name, string Result)>();
        foreach (var message in messages.Skip(Math.Max(0, start)))
        {
            foreach (var content in message.Contents)
            {
                if (content is FunctionCallContent call)
                {
                    names[call.CallId] = call.Name;
                }
                else if (content is FunctionResultContent result)
                {
                    results.Add((names.GetValueOrDefault(result.CallId, ""), result.Result?.ToString() ?? ""));
                }
            }
        }

        bool Done(string tool) => results.Any(r => r.Name == tool);
        string Result(string tool) => results.LastOrDefault(r => r.Name == tool).Result ?? "";
        var lower = prompt.ToLowerInvariant();
        var calls = results.Count;

        if (instructions.Contains(SupportAgent.BillingMarker, StringComparison.Ordinal))
        {
            return !Done("get_invoice") ? Call("get_invoice", 610, 24, ("order_id", "1042"))
                : !Done("calculate_refund") ? Call("calculate_refund", 690, 30, ("invoice", "INV-20931"), ("reason", "damaged"))
                : Say("Damaged on arrival: a full refund of $42.00 to the card ending 4242 under policy 4.2.", 760, 38);
        }

        if (lower.Contains("refund") || lower.Contains("damaged"))
        {
            if (!Done("lookup_customer"))
            {
                return Call("lookup_customer", 1240, 96, ("account_id", "acc_7781"));
            }

            if (!Done("query_orders"))
            {
                return Call("query_orders", 1380, 40, ("customer_id", "cus_3318"), ("order_id", "1042"));
            }

            if (!Done(SupportAgent.BillingToolName))
            {
                return Call(SupportAgent.BillingToolName, 1580, 42, ("query", "What can we refund for order #1042 (arrived damaged)?"));
            }

            if (!Done("issue_refund"))
            {
                return Call("issue_refund", 1720, 52, ("order_id", "1042"), ("amount", 42.00), ("reason", "damaged on arrival"));
            }

            return Result("issue_refund").Contains("re_5512", StringComparison.Ordinal)
                ? Say("I'm sorry the mugs arrived damaged. Done: refund re_5512 of $42.00 is on its way to the card ending 4242 and should arrive in 3 to 5 business days. You don't need to send the mugs back.", 2010, 64)
                : Say("Understood, I haven't refunded anything. If you change your mind, just ask.", 2010, 22);
        }

        // A data question: a stacked bar chart of revenue by region and a table of the largest orders, by
        // dataset id (the rows stay on the server and in the browser).
        if (lower.Contains("revenue") || lower.Contains("chart") || lower.Contains("sales"))
        {
            return !Done("show_chart") ? Call("show_chart", 1460, 74,
                    ("title", "Revenue by region, 2026"), ("dataset", SampleData.Revenue), ("x", "month"), ("y", new[] { "north", "south", "west" }),
                    ("kind", "bar"), ("stacked", true))
                : !Done("show_table") ? Call("show_table", 1620, 66,
                    ("title", "Largest orders"), ("dataset", SampleData.Orders), ("columns", new[] { "id", "date", "region", "customer", "total", "status" }),
                    ("sort", new Dictionary<string, object?> { ["column"] = "total", ["descending"] = true }))
                : Say("Revenue grew in every region this year, the West fastest. The chart stacks the three regions by month; the table lists the largest orders.", 1810, 46);
        }

        if (lower.Contains("parcel") || lower.Contains("where is") || lower.Contains("track"))
        {
            return !Done("lookup_customer") ? Call("lookup_customer", 1180, 52, ("account_id", "acc_7781"))
                : !Done("track_shipment") ? Call("track_shipment", 1300, 30, ("tracking_number", "1Z999AA10123456784"))
                : !Done("query_orders") ? Call("query_orders", 1460, 40, ("customer_id", "cus_3318"), ("order_id", "1042"))
                : Say("The carrier's tracking isn't answering right now, but our records show order #1042 left the warehouse on 3 December and was out for delivery on 5 December. Ask again later for the live position.", 1720, 88);
        }

        return calls == 0
            ? Call("search_help_center", 1100, 40, ("query", prompt.Length > 80 ? prompt[..80] : prompt))
            : Say("Here's what the help centre says: orders ship within 2 business days, and you can return anything within 30 days. Ask me about a specific order and I'll look it up.", 1390, 70);
    }

    private static Turn Call(string name, long inputTokens, long outputTokens, params (string Key, object Value)[] arguments) =>
        new([new FunctionCallContent("call_" + Guid.NewGuid().ToString("N")[..12], name, arguments.ToDictionary(a => a.Key, a => (object?)a.Value))], null, inputTokens, outputTokens);

    private static Turn Say(string text, long inputTokens, long outputTokens) => new([], text, inputTokens, outputTokens);
}
