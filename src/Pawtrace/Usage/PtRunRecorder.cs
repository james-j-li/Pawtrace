// Saves every run a chat session finishes into a run store, priced, with the agent's name and the
// question asked: one line puts a chat's runs on the AI usage page.
using System;
using System.Collections.Generic;
using BlaizioNw.Ui;

namespace Pawtrace.Usage;

/// <summary>What <see cref="PtRunRecorder"/> keeps of each run. All optional.</summary>
public sealed class PtRunRecorderOptions
{
    /// <summary>Keep the steps (inputs and outputs included) for the run inspector. True by default.</summary>
    public bool IncludeSteps { get; set; } = true;

    /// <summary>Keep the first line of the person's message as the run's title. True by default.</summary>
    public bool IncludePrompt { get; set; } = true;

    /// <summary>Your labels for a run (a user id, the conversation's id).</summary>
    public Func<ChatMessage, ChatRun, IReadOnlyDictionary<string, string>?>? Tags { get; set; }

    /// <summary>Called when the store failed to save a run (the run is then lost; the chat goes on).</summary>
    public Action<Exception>? OnError { get; set; }
}

/// <summary>Records a session's finished runs into an <see cref="IChatRunStore"/>.</summary>
public static class PtRunRecorder
{
    /// <summary>The longest title kept, in characters.</summary>
    public const int MaxTitle = 140;

    /// <summary>
    /// From now on, each run <paramref name="session"/> finishes (done, stopped or failed) is saved to
    /// <paramref name="store"/> as a <see cref="ChatRunRecord"/>, priced by <paramref name="pricing"/>
    /// and named after <paramref name="agentName"/>. Dispose the result to stop.
    /// </summary>
    public static IDisposable Attach(ChatSession session, IChatRunStore store, ChatPricing? pricing = null, string? agentName = null, PtRunRecorderOptions? options = null)
    {
        if (session is null)
        {
            throw new ArgumentNullException(nameof(session));
        }

        if (store is null)
        {
            throw new ArgumentNullException(nameof(store));
        }

        var o = options ?? new PtRunRecorderOptions();
        void OnRunEnded(ChatMessage reply, ChatRun run)
        {
            ChatRunRecord record;
            try
            {
                record = Record(session, reply, run, pricing, agentName, o);
            }
            catch (Exception ex)
            {
                o.OnError?.Invoke(ex);
                return;
            }

            _ = Save(record);
        }

        async System.Threading.Tasks.Task Save(ChatRunRecord record)
        {
            try
            {
                await store.SaveAsync(record).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                o.OnError?.Invoke(ex);
            }
        }

        session.RunEnded += OnRunEnded;
        return new Detach(() => session.RunEnded -= OnRunEnded);
    }

    /// <summary>The record <see cref="Attach"/> saves for a reply's run.</summary>
    public static ChatRunRecord Record(ChatSession? session, ChatMessage reply, ChatRun run, ChatPricing? pricing, string? agentName, PtRunRecorderOptions? options = null)
    {
        var o = options ?? new PtRunRecorderOptions();
        var stopped = reply?.State.Peek() == ChatMessageState.Stopped;
        var record = ChatRunRecord.From(run, pricing, agentName, stopped, o.IncludeSteps);
        if (o.IncludePrompt && session is not null && reply is not null && PromptOf(session, reply) is { } title)
        {
            record = record with { Title = title };
        }

        if (o.Tags?.Invoke(reply!, run) is { Count: > 0 } tags)
        {
            record = record with { Tags = tags };
        }

        return record;
    }

    // The first line of the person's message the reply answers, cut to MaxTitle.
    private static string? PromptOf(ChatSession session, ChatMessage reply)
    {
        var messages = session.Messages.Peek();
        var at = -1;
        for (var i = messages.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(messages[i], reply))
            {
                at = i;
                break;
            }
        }

        for (var i = (at < 0 ? messages.Count : at) - 1; i >= 0; i--)
        {
            if (messages[i].Role == ChatRole.User)
            {
                var text = messages[i].Text.Peek().Trim();
                var line = text.IndexOf('\n') is var n and >= 0 ? text.Substring(0, n).Trim() : text;
                return line.Length == 0 ? null : line.Length > MaxTitle ? line.Substring(0, MaxTitle - 1) + "…" : line;
            }
        }

        return null;
    }

    private sealed class Detach(Action detach) : IDisposable
    {
        private Action? _detach = detach;

        public void Dispose()
        {
            _detach?.Invoke();
            _detach = null;
        }
    }
}
