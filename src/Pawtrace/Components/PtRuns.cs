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
}
