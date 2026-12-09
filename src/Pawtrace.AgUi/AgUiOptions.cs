using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using BlaizioNw.Ui;

namespace Pawtrace.AgUi;

/// <summary>How <see cref="AgUiResponder"/> talks to the agent. All optional.</summary>
public sealed class AgUiOptions
{
    /// <summary>
    /// The AG-UI thread the conversation runs on. Leave it null and the responder creates one, keeps it
    /// for every turn of the chat and starts a new one when the chat starts over (an empty transcript,
    /// "New chat"); the one in use is written back here. Set it to continue a known thread.
    /// </summary>
    public string? ThreadId { get; set; }

    /// <summary>Extra request headers, sent with every request (an API version, a tenant).</summary>
    public IDictionary<string, string> Headers { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Returns a token for <c>Authorization: Bearer ...</c>, asked before every request (so it can be
    /// refreshed); null sends none. Never put a model key here: this is the person's own sign-in.
    /// </summary>
    public Func<CancellationToken, ValueTask<string?>>? AccessToken { get; set; }

    /// <summary>The agent state sent as RunAgentInput.state (shared state), if any.</summary>
    public JsonElement? State { get; set; }

    /// <summary>Sent as RunAgentInput.forwardedProps: anything your server reads besides the messages.</summary>
    public JsonElement? ForwardedProps { get; set; }

    /// <summary>
    /// Send the whole conversation with every request (the default). Agent Framework's MapAGUIServer
    /// keeps no history unless it is given a session store, so it needs it. Set false for a server that
    /// keeps the thread itself: then only the new message (or the approval answer) is sent.
    /// </summary>
    public bool SendHistory { get; set; } = true;

    /// <summary>
    /// The agent's blueprint, when the app has it (see <see cref="AgUiBlueprint.LoadAsync"/>). Its tools
    /// that ask first are not shown as running while the approval waits: the call appears once the
    /// person approves, and not at all when they reject.
    /// </summary>
    public AgentBlueprint? Blueprint { get; set; }

    /// <summary>
    /// Whether a tool result reports a failure (AG-UI's TOOL_CALL_RESULT has no error flag). By default,
    /// a result starting with "Error:", as Microsoft.Extensions.AI's function invocation writes them.
    /// </summary>
    public Func<string, bool> IsToolError { get; set; } = result => result.StartsWith("Error:", StringComparison.Ordinal);

    /// <summary>
    /// Turns a CUSTOM event that is not one of Pawtrace's own (<see cref="PawtraceEvents"/>) into chat
    /// updates: its name and value in, updates out (none to ignore it). Unset: other custom events are ignored.
    /// </summary>
    public Func<string, JsonElement?, IEnumerable<ChatUpdate>>? CustomEvent { get; set; }
}
