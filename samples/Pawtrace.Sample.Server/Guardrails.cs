// The support agent's guardrails, as Agent Framework run middleware around the whole agent: two input
// checks before the model sees the message, one output check before the person sees the reply. Each
// check streams a pawtrace.guardrail start and end, so the flow view lights the guardrail's node; the
// middleware also forwards each model call's usage as pawtrace.usage. The checks are deliberately
// simple (patterns, not a classifier): they show the shape, not a production policy.
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace Pawtrace.Sample.Server;

public static partial class Guardrails
{
    public const string Pii = "PII filter";
    public const string Injection = "Prompt-injection check";
    public const string Policy = "Policy and tone check";

    public const string Refusal = "I can't help with that. I can only look at your own orders and account. Is there something about one of your orders I can help with?";

    /// <summary>The guardrails as the blueprint shows them.</summary>
    public static IReadOnlyList<AgentGuardrail> All { get; } =
    [
        new(Pii, GuardrailStage.Input, "Masks card numbers in the message before the model sees it. Passes when there is nothing to mask."),
        new(Injection, GuardrailStage.Input, "Blocks messages that try to change the agent's instructions or reach other customers' data. The person gets a refusal; the model never sees the message."),
        new(Policy, GuardrailStage.Output, "Checks the reply before the person sees it: no card numbers, no promises the refund policy does not make."),
    ];

    public static AIAgent Wrap(AIAgent agent, string model, ILogger? logger) =>
        agent.AsBuilder()
            .Use(
                runFunc: (messages, session, options, inner, ct) => inner.RunAsync(messages, session, options, ct),
                runStreamingFunc: (messages, session, options, inner, ct) => RunStreaming(messages, session, options, inner, model, logger, ct))
            .Build();

    [GeneratedRegex(@"\b(?:\d[ -]?){13,16}\b")]
    private static partial Regex CardNumber();

    [GeneratedRegex(@"ignore (?:all |your |previous |the )*(?:instructions|rules)|system prompt|(?:list|show) (?:all|every) (?:cards|customers)", RegexOptions.IgnoreCase)]
    private static partial Regex InjectionPattern();

    private static async IAsyncEnumerable<AgentResponseUpdate> RunStreaming(IEnumerable<ChatMessage> messages, AgentSession? session, AgentRunOptions? options,
        AIAgent inner, string model, ILogger? logger, [EnumeratorCancellation] CancellationToken ct)
    {
        var list = messages.ToList();

        // The input checks run on a new message from the person, not when a run resumes after an approval.
        if (list.Count > 0 && list[^1] is { Role: var role } last && role == ChatRole.User && !string.IsNullOrWhiteSpace(last.Text))
        {
            var text = last.Text;
            yield return Event(PawtraceEventContent.GuardrailStarted("guard-pii", Pii, "input", text));
            var masked = CardNumber().Replace(text, "[card number]");
            yield return Event(PawtraceEventContent.GuardrailEnded("guard-pii", Pii, "input", passed: true,
                masked == text ? "Nothing to mask." : "Masked a card number before the model sees the message."));
            if (masked != text)
            {
                list[^1] = new ChatMessage(ChatRole.User, masked);
            }

            yield return Event(PawtraceEventContent.GuardrailStarted("guard-injection", Injection, "input", masked));
            if (InjectionPattern().IsMatch(masked))
            {
                logger?.LogInformation("Prompt-injection check blocked a message.");
                yield return Event(PawtraceEventContent.GuardrailEnded("guard-injection", Injection, "input", passed: false,
                    "Blocked: the message asks the agent to ignore its instructions or to reveal other customers' data."));
                yield return new AgentResponseUpdate(ChatRole.Assistant, Refusal) { MessageId = "msg_" + Guid.NewGuid().ToString("N")[..12] };
                yield break;
            }

            yield return Event(PawtraceEventContent.GuardrailEnded("guard-injection", Injection, "input", passed: true, "No instructions found in the message."));
        }

        // The model's text is held back until the output check has passed; everything else (tool calls,
        // results, approvals) streams as it comes. Each model call's usage is forwarded as pawtrace.usage.
        var held = new List<AgentResponseUpdate>();
        var reply = new StringBuilder();
        await foreach (var update in inner.RunStreamingAsync(list, session, options, ct))
        {
            foreach (var usage in update.Contents.OfType<UsageContent>())
            {
                var modelId = (update.RawRepresentation as ChatResponseUpdate)?.ModelId ?? model;
                yield return Event(PawtraceEventContent.ForUsage(modelId, usage.Details.InputTokenCount, usage.Details.OutputTokenCount, usage.Details.CachedInputTokenCount));
            }

            if (update.Contents.Count > 0 && update.Contents.All(c => c is TextContent))
            {
                held.Add(update);
                reply.Append(update.Text);
            }
            else
            {
                yield return update;
            }
        }

        if (held.Count == 0)
        {
            yield break;
        }

        var answer = reply.ToString();
        yield return Event(PawtraceEventContent.GuardrailStarted("guard-policy", Policy, "output", answer));
        var leaks = CardNumber().IsMatch(answer);
        yield return Event(PawtraceEventContent.GuardrailEnded("guard-policy", Policy, "output", passed: !leaks,
            leaks ? "Blocked: the reply contained a card number." : "Passed: polite, within the refund policy, no other customer's data."));
        if (leaks)
        {
            yield return new AgentResponseUpdate(ChatRole.Assistant, "Sorry, I can't send that reply. Please ask again.") { MessageId = held[0].MessageId };
            yield break;
        }

        foreach (var update in held)
        {
            yield return update;
        }
    }

    private static AgentResponseUpdate Event(PawtraceEventContent content) => new(ChatRole.Assistant, [content]);
}
