using BlaizioNw.Ui;

namespace Pawtrace;

/// <summary>Where the components find their run.</summary>
internal static class PtRuns
{
    /// <summary>The run of the session's latest reply that has one (tracked), or null.</summary>
    public static ChatRun? Latest(ChatSession? session)
    {
        if (session is null)
        {
            return null;
        }

        var messages = session.Messages.Value;
        for (var i = messages.Count - 1; i >= 0; i--)
        {
            if (messages[i].Role == ChatRole.Assistant && messages[i].Run is { } run)
            {
                return run;
            }
        }

        return null;
    }

    /// <summary>The session's reply that holds <paramref name="run"/> (tracked), or null.</summary>
    public static ChatMessage? ReplyOf(ChatSession? session, ChatRun run)
    {
        if (session is null)
        {
            return null;
        }

        var messages = session.Messages.Value;
        for (var i = messages.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(messages[i].Run, run))
            {
                return messages[i];
            }
        }

        return null;
    }

    /// <summary>
    /// A snapshot of <paramref name="run"/> (tracked), or of the session's latest run when it is null;
    /// stopped when its reply in the session was stopped.
    /// </summary>
    public static FlowRun? Snapshot(ChatRun? run, ChatSession? session)
    {
        run ??= Latest(session);
        if (run is null)
        {
            return null;
        }

        var stopped = ReplyOf(session, run)?.State.Value == ChatMessageState.Stopped;
        return FlowRun.From(run, stopped);
    }
}
