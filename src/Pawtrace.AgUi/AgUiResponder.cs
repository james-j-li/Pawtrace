// A ChatResponder that runs an agent over AG-UI: it POSTs the conversation (RunAgentInput), reads the
// server-sent events and turns them into ChatUpdates, so a BlaizioNw ChatSession shows the reply and
// Pawtrace's flow view follows the run. An approval ends a run with an interrupt: the responder asks
// the person in the chat, then resumes the run with the answer in a new request (a "leg").
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using BlaizioNw.Ui;
using Pawtrace.Views;

namespace Pawtrace.AgUi;

/// <summary>Connects a <see cref="ChatSession"/> to an agent that speaks AG-UI.</summary>
public static class AgUiResponder
{
    /// <summary>
    /// A responder for <c>new ChatSession(...)</c> that runs the agent at <paramref name="endpoint"/>
    /// (for Agent Framework, the path given to <c>MapAGUIServer</c>). Use one responder per chat: it
    /// keeps the chat's thread id and the tool calls of earlier replies.
    /// </summary>
    public static ChatResponder Create(HttpClient http, string endpoint, AgUiOptions? options = null)
    {
        if (http is null)
        {
            throw new ArgumentNullException(nameof(http));
        }

        if (string.IsNullOrWhiteSpace(endpoint))
        {
            throw new ArgumentException("The agent's endpoint is required.", nameof(endpoint));
        }

        var conversation = new Conversation(options ?? new AgUiOptions());
        return (request, ct) => Run(http, endpoint, conversation, request, ct);
    }

    private static async IAsyncEnumerable<ChatUpdate> Run(HttpClient http, string endpoint, Conversation conversation, ChatRequest request,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var options = conversation.Options;
        var threadId = conversation.ThreadFor(request);
        var history = options.SendHistory ? conversation.History(request) : conversation.Latest(request);
        var reply = new Reply(options);
        var tools = FrontendTools(options);
        var input = new AgUiInput
        {
            ThreadId = threadId,
            RunId = NewId("run"),
            Messages = history,
            Tools = tools,
            State = options.State,
            ForwardedProps = options.ForwardedProps,
        };
        var viewRounds = 0;

        while (true)
        {
            var leg = reply.StartLeg();
            await foreach (var e in Post(http, endpoint, options, input, ct).ConfigureAwait(false))
            {
                foreach (var update in reply.Map(e, leg))
                {
                    yield return update;
                }

                foreach (var call in reply.TakeViews(all: false))
                {
                    foreach (var update in await reply.ShowView(call, ct).ConfigureAwait(false))
                    {
                        yield return update;
                    }
                }
            }

            foreach (var call in reply.TakeViews(all: true))
            {
                foreach (var update in await reply.ShowView(call, ct).ConfigureAwait(false))
                {
                    yield return update;
                }
            }

            foreach (var update in reply.EndLeg(leg))
            {
                yield return update;
            }

            if (leg.Interrupts.Count == 0)
            {
                // View calls the server left to the client (frontend tools): their results go back and the
                // run goes on, a few rounds at most.
                if (leg.Finished && viewRounds < MaxViewRounds && reply.AnswerViews())
                {
                    viewRounds++;
                    input = new AgUiInput
                    {
                        ThreadId = threadId,
                        RunId = NewId("run"),
                        ParentRunId = input.RunId,
                        Messages = history.Concat(reply.Messages(includePending: false)).ToList(),
                        Tools = tools,
                        State = options.State,
                        ForwardedProps = options.ForwardedProps,
                    };
                    continue;
                }

                conversation.Remember(request, reply.Messages(includePending: false));
                yield break;
            }

            // Ask every open interrupt, then wait for the answers: the run goes on in a new leg.
            foreach (var interrupt in leg.Interrupts)
            {
                yield return reply.Ask(interrupt);
            }

            var resume = new List<AgUiResume>();
            foreach (var interrupt in leg.Interrupts)
            {
                var approved = await request.WaitForApprovalAsync(interrupt.Id, ct).ConfigureAwait(false);
                resume.Add(reply.Answer(interrupt, approved));
            }

            foreach (var update in reply.AfterAnswers())
            {
                yield return update;
            }

            input = new AgUiInput
            {
                ThreadId = threadId,
                RunId = NewId("run"),
                ParentRunId = input.RunId,
                Messages = options.SendHistory ? history.Concat(reply.Messages(includePending: false)).ToList() : new List<AgUiMessage>(),
                Tools = tools,
                State = options.State,
                ForwardedProps = options.ForwardedProps,
                Resume = resume,
            };
        }
    }

    // POSTs the input and yields the events of the server-sent stream as they arrive.
    private static async IAsyncEnumerable<AgUiEvent> Post(HttpClient http, string endpoint, AgUiOptions options, AgUiInput input,
        [EnumeratorCancellation] CancellationToken ct)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(JsonSerializer.Serialize(input, AgUiJson.Default.AgUiInput), Encoding.UTF8, "application/json"),
        };
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        foreach (var header in options.Headers)
        {
            message.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        if (options.AccessToken is { } token && await token(ct).ConfigureAwait(false) is { Length: > 0 } bearer)
        {
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        }

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new AgUiConnectionException(endpoint, ex);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                throw new AgUiConnectionException(endpoint, (int)response.StatusCode, response.ReasonPhrase);
            }

            Stream stream;
            try
            {
                stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
            }
            catch (HttpRequestException ex)
            {
                throw new AgUiConnectionException(endpoint, ex);
            }

            using (stream)
            {
                await foreach (var data in SseReader.ReadAsync(stream, ct).ConfigureAwait(false))
                {
                    if (Parse(data) is { } e)
                    {
                        yield return e;
                    }
                }
            }
        }
    }

    // One event's JSON; null for anything that is not an AG-UI event (kept tolerant: a server may add
    // its own lines).
    internal static AgUiEvent? Parse(string data)
    {
        if (string.IsNullOrWhiteSpace(data))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize(data, AgUiJson.Default.AgUiEvent) is { Type.Length: > 0 } e ? e : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // The most times one reply sends view results back to the agent (frontend view tools).
    private const int MaxViewRounds = 4;

    // The view tools as AG-UI frontend tools ({ name, description, parameters }), when asked to declare them.
    private static List<JsonElement> FrontendTools(AgUiOptions options)
    {
        var list = new List<JsonElement>();
        if (options is not { DeclareViewTools: true, ViewTools: { } views })
        {
            return list;
        }

        foreach (var tool in views.Tools)
        {
            using var stream = new MemoryStream();
            using (var w = new Utf8JsonWriter(stream))
            {
                w.WriteStartObject();
                w.WriteString("name", tool.Name);
                w.WriteString("description", tool.Description);
                w.WritePropertyName("parameters");
                using (var schema = JsonDocument.Parse(tool.ParametersSchema))
                {
                    schema.RootElement.WriteTo(w);
                }

                w.WriteEndObject();
            }

            using var document = JsonDocument.Parse(stream.ToArray());
            list.Add(document.RootElement.Clone());
        }

        return list;
    }

    internal static string NewId(string prefix) => prefix + "-" + Guid.NewGuid().ToString("N");

    // The chat behind one responder: its thread and the AG-UI messages of earlier replies (their tool
    // calls and results, which the transcript does not keep), by the id of the prompt they answered.
    private sealed class Conversation
    {
        private readonly Dictionary<string, List<AgUiMessage>> _replies = new(StringComparer.Ordinal);
        private string? _generated;

        public Conversation(AgUiOptions options) => Options = options;

        public AgUiOptions Options { get; }

        public string ThreadFor(ChatRequest request)
        {
            var fresh = !request.Messages.Any(m => m.Role == ChatRole.Assistant);
            if (Options.ThreadId is { Length: > 0 } current && (current != _generated || !fresh))
            {
                return current;
            }

            if (fresh)
            {
                _replies.Clear();
            }

            _generated = NewId("thread");
            Options.ThreadId = _generated;
            return _generated;
        }

        public void Remember(ChatRequest request, List<AgUiMessage> messages)
        {
            if (request.Prompt is { } prompt)
            {
                _replies[prompt.Id] = messages;
            }
        }

        public List<AgUiMessage> History(ChatRequest request)
        {
            var list = new List<AgUiMessage>();
            string? prompt = null;
            foreach (var m in request.Messages)
            {
                switch (m.Role)
                {
                    case ChatRole.User:
                        prompt = m.Id;
                        list.Add(new AgUiMessage { Id = m.Id, Role = "user", Content = m.Content });
                        break;
                    case ChatRole.System:
                        list.Add(new AgUiMessage { Id = m.Id, Role = "system", Content = m.Content });
                        break;
                    case ChatRole.Assistant when prompt is not null && _replies.TryGetValue(prompt, out var recorded):
                        list.AddRange(recorded);
                        break;
                    case ChatRole.Assistant when m.Content.Length > 0:
                        list.Add(new AgUiMessage { Id = m.Id, Role = "assistant", Content = m.Content });
                        break;
                }
            }

            return list;
        }

        public List<AgUiMessage> Latest(ChatRequest request) =>
            request.Prompt is { } prompt ? new List<AgUiMessage> { new() { Id = prompt.Id, Role = "user", Content = prompt.Content } } : new List<AgUiMessage>();
    }

    // One tool call of the reply, as the events describe it.
    private sealed class Call
    {
        public Call(string id, string name, string? parent)
        {
            Id = id;
            Name = name;
            Parent = parent;
        }

        public string Id { get; }

        public string Name { get; }

        public string? Parent { get; }

        public StringBuilder Arguments { get; } = new();

        /// <summary>The result as the server sent it (for the history), once it arrived.</summary>
        public string? RawResult { get; set; }

        /// <summary>Shown in the chat (a ToolStarted was yielded).</summary>
        public bool Shown { get; set; }

        /// <summary>Not shown until its approval is answered (a tool that asks first).</summary>
        public bool Held { get; set; }

        /// <summary>The person rejected it: whatever the server says about it is not shown.</summary>
        public bool Rejected { get; set; }

        /// <summary>The arguments of this leg are a repeat of an earlier leg's (the call resumes after its approval).</summary>
        public bool Repeat { get; set; }

        /// <summary>A view tool (AgUiOptions.ViewTools): shown as a view, not as a tool card.</summary>
        public bool View { get; set; }

        /// <summary>A view call waiting to be shown (its arguments are complete).</summary>
        public bool Queued { get; set; }

        /// <summary>The view (or its error card) was shown.</summary>
        public bool Rendered { get; set; }

        /// <summary>What the client's check said, for the model when the server leaves the call to the client.</summary>
        public string? ClientResult { get; set; }

        /// <summary>What the server's tool returned, for the step.</summary>
        public string? ServerResult { get; set; }
    }

    // What one request (leg) of the reply saw.
    private sealed class Leg
    {
        public List<AgUiInterrupt> Interrupts { get; } = new();

        public bool PawtraceUsage { get; set; }

        public List<AgUiTokenUsage>? RunUsage { get; set; }

        /// <summary>RUN_FINISHED arrived.</summary>
        public bool Finished { get; set; }
    }

    // The reply being written: maps events onto ChatUpdates and records the AG-UI messages it is made
    // of, so a resumed run and later turns send them back.
    private sealed class Reply
    {
        private readonly AgUiOptions _options;
        private readonly HashSet<string> _asksFirst;
        private readonly Dictionary<string, Call> _calls = new(StringComparer.Ordinal);
        private readonly List<object> _order = new(); // Call or StringBuilder (a text message), in arrival order
        private readonly Dictionary<string, StringBuilder> _texts = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Stack<string>> _steps = new(StringComparer.Ordinal);
        private readonly HashSet<string> _guardrails = new(StringComparer.Ordinal);
        private readonly List<Call> _views = new();
        private int _stepCount;
        private bool _streamingText;

        public Reply(AgUiOptions options)
        {
            _options = options;
            _asksFirst = new HashSet<string>(StringComparer.Ordinal);
            if (options.Blueprint is { } blueprint)
            {
                foreach (var tool in blueprint.Tools.Concat(blueprint.SubAgents.SelectMany(a => a.Tools)).Where(t => t.RequiresApproval))
                {
                    _asksFirst.Add(tool.Name);
                }
            }
        }

        public Leg StartLeg()
        {
            foreach (var call in _calls.Values)
            {
                call.Repeat = true;
            }

            _streamingText = false;
            return new Leg();
        }

        public IEnumerable<ChatUpdate> Map(AgUiEvent e, Leg leg)
        {
            switch (e.Type)
            {
                case AgUiEventTypes.TextMessageContent:
                case AgUiEventTypes.TextMessageChunk:
                    // Text inside a sub-agent's run belongs to that run, not to the reply.
                    if (e.Delta is { Length: > 0 } delta && e.SubagentRunId is null)
                    {
                        var key = e.MessageId ?? "text";
                        if (!_texts.TryGetValue(key, out var text))
                        {
                            text = new StringBuilder();
                            _texts[key] = text;
                            _order.Add(text);
                        }

                        text.Append(delta);
                        if (!_streamingText)
                        {
                            _streamingText = true;
                            yield return new ChatUpdate(Status: "");
                        }

                        yield return delta;
                    }

                    break;

                case AgUiEventTypes.ReasoningMessageContent:
                case AgUiEventTypes.ReasoningMessageChunk:
                case AgUiEventTypes.ThinkingTextMessageContent:
                    if (e.Delta is { Length: > 0 } thought)
                    {
                        yield return new ChatUpdate(Thinking: thought);
                    }

                    break;

                case AgUiEventTypes.ToolCallStart:
                case AgUiEventTypes.ToolCallChunk:
                    if (e.ToolCallId is not { Length: > 0 } callId)
                    {
                        break;
                    }

                    if (!_calls.TryGetValue(callId, out var call))
                    {
                        call = new Call(callId, e.ToolCallName ?? "tool", e.SubagentRunId);
                        call.View = _options.ViewTools?.IsViewTool(call.Name) == true;
                        call.Held = !call.View && _asksFirst.Contains(call.Name);
                        _calls[callId] = call;
                        _order.Add(call);
                        if (call.View)
                        {
                            _streamingText = false;
                            yield return new ChatUpdate(Status: "Preparing the " + Noun(call.Name));
                        }
                        else if (!call.Held)
                        {
                            _streamingText = false;
                            yield return new ChatUpdate(Status: "Calling " + call.Name);
                            yield return ChatUpdate.ToolStarted(callId, call.Name, "", call.Parent);
                            call.Shown = true;
                        }
                    }
                    else if (call.Repeat && !call.View && !call.Held && !call.Rejected && !call.Shown)
                    {
                        // Approved: the call runs now.
                        yield return new ChatUpdate(Status: "Calling " + call.Name);
                        yield return ChatUpdate.ToolStarted(callId, call.Name, call.Arguments.ToString(), call.Parent);
                        call.Shown = true;
                    }

                    if (e.Type == AgUiEventTypes.ToolCallChunk && e.Delta is { Length: > 0 } chunk && !call.Repeat)
                    {
                        call.Arguments.Append(chunk);
                        if (call.Shown)
                        {
                            yield return ChatUpdate.ToolArgs(callId, chunk);
                        }
                    }

                    break;

                case AgUiEventTypes.ToolCallArgs:
                    if (e.ToolCallId is { } argsId && _calls.TryGetValue(argsId, out var argsCall) && !argsCall.Repeat && e.Delta is { Length: > 0 } args)
                    {
                        argsCall.Arguments.Append(args);
                        if (argsCall.Shown)
                        {
                            yield return ChatUpdate.ToolArgs(argsId, args);
                        }
                    }

                    break;

                case AgUiEventTypes.ToolCallEnd:
                    if (e.ToolCallId is { } endId && _calls.TryGetValue(endId, out var ended) && ended.View && !ended.Repeat)
                    {
                        Queue(ended);
                    }

                    break;

                case AgUiEventTypes.ToolCallResult:
                    if (e.ToolCallId is not { Length: > 0 } resultId)
                    {
                        break;
                    }

                    if (!_calls.TryGetValue(resultId, out var done))
                    {
                        done = new Call(resultId, e.ToolCallName ?? "tool", e.SubagentRunId);
                        done.View = _options.ViewTools?.IsViewTool(done.Name) == true;
                        _calls[resultId] = done;
                        _order.Add(done);
                    }

                    done.RawResult = Raw(e.Content);
                    if (done.View)
                    {
                        done.ServerResult = Display(e.Content);
                        Queue(done);
                        break;
                    }

                    if (done.Rejected)
                    {
                        break;
                    }

                    var result = Display(e.Content);
                    if (!done.Shown)
                    {
                        yield return ChatUpdate.ToolStarted(resultId, done.Name, done.Arguments.ToString(), done.Parent);
                        done.Shown = true;
                    }

                    yield return ChatUpdate.ToolEnded(resultId, result, _options.IsToolError(result));
                    break;

                case AgUiEventTypes.StepStarted when e.StepName is { Length: > 0 } stepName:
                {
                    var id = "step-" + (++_stepCount).ToString(System.Globalization.CultureInfo.InvariantCulture);
                    if (!_steps.TryGetValue(stepName, out var open))
                    {
                        open = new Stack<string>();
                        _steps[stepName] = open;
                    }

                    open.Push(id);
                    yield return ChatUpdate.StepStarted(id, ChatRunStepKind.Custom, stepName, parentId: e.SubagentRunId);
                    break;
                }

                case AgUiEventTypes.StepFinished when e.StepName is { Length: > 0 } stepName
                    && _steps.TryGetValue(stepName, out var started) && started.Count > 0:
                    yield return ChatUpdate.StepEnded(started.Pop());
                    break;

                case AgUiEventTypes.SubagentStarted when e.SubagentRunId is { Length: > 0 } sub:
                    yield return new ChatUpdate(Status: "Asking " + (e.Name ?? "a sub-agent"));
                    yield return ChatUpdate.StepStarted(sub, ChatRunStepKind.Agent, e.Name ?? "Sub-agent", parentId: null);
                    break;

                case AgUiEventTypes.SubagentFinished when e.SubagentRunId is { Length: > 0 } sub:
                    yield return ChatUpdate.StepEnded(sub);
                    break;

                case AgUiEventTypes.SubagentError when e.SubagentRunId is { Length: > 0 } sub:
                    yield return ChatUpdate.StepEnded(sub, e.Message, isError: true);
                    break;

                case AgUiEventTypes.Custom:
                    foreach (var update in Custom(e, leg))
                    {
                        yield return update;
                    }

                    break;

                case AgUiEventTypes.RunError:
                    throw new AgUiRunException(e.Message, e.Code);

                case AgUiEventTypes.RunFinished:
                    leg.Finished = true;
                    leg.RunUsage = e.Usage;
                    if (e.Outcome is { Type: "interrupt", Interrupts: { Count: > 0 } interrupts })
                    {
                        leg.Interrupts.AddRange(interrupts.Where(i => i.Id.Length > 0));
                    }

                    break;
            }
        }

        private void Queue(Call call)
        {
            if (!call.Rendered && !call.Queued)
            {
                call.Queued = true;
                _views.Add(call);
            }
        }

        /// <summary>The view calls to show now: those whose arguments are complete, or (at the end of a leg) every one not shown yet.</summary>
        public List<Call> TakeViews(bool all)
        {
            if (all)
            {
                foreach (var call in _calls.Values.Where(c => c.View && !c.Rendered && !c.Repeat))
                {
                    Queue(call);
                }
            }

            var taken = _views.ToList();
            _views.Clear();
            return taken;
        }

        /// <summary>Reads and checks a view call, and shows the view (or its error card) as a tool step of the run.</summary>
        public async Task<List<ChatUpdate>> ShowView(Call call, CancellationToken ct)
        {
            call.Rendered = true;
            var arguments = call.Arguments.ToString();
            var result = await _options.ViewTools!.RunAsync(call.Name, arguments, _options.DataSource, ct).ConfigureAwait(false);
            call.ClientResult = result.Ok ? result.Result : "Error: " + result.Result;
            var serverError = call.ServerResult is { } server && _options.IsToolError(server);
            return new List<ChatUpdate>
            {
                ChatUpdate.StepStarted(call.Id, ChatRunStepKind.Tool, call.Name, arguments, call.Parent),
                result.View,
                ChatUpdate.StepEnded(call.Id, call.ServerResult ?? result.Result, isError: !result.Ok || serverError),
            };
        }

        /// <summary>Gives the view calls the server left without a result the client's result; true when there were any.</summary>
        public bool AnswerViews()
        {
            var any = false;
            foreach (var call in _calls.Values.Where(c => c.View && c.Rendered && c.RawResult is null && c.Parent is null))
            {
                call.RawResult = call.ClientResult ?? "";
                any = true;
            }

            return any;
        }

        private static string Noun(string tool) => tool.StartsWith("show_", StringComparison.Ordinal) ? tool.Substring(5).Replace('_', ' ') : "view";

        // The usage AG-UI reports on RUN_FINISHED, when the server sent no pawtrace.usage of its own (both
        // would count the same tokens twice).
        public IEnumerable<ChatUpdate> EndLeg(Leg leg)
        {
            if (!leg.PawtraceUsage && leg.RunUsage is { } usage)
            {
                foreach (var u in usage)
                {
                    yield return ChatUpdate.Usage(u.Model, u.InputTokens, u.OutputTokens, u.CachedInputTokens);
                }
            }
        }

        private IEnumerable<ChatUpdate> Custom(AgUiEvent e, Leg leg)
        {
            switch (e.Name)
            {
                case PawtraceEvents.Usage when Read(e.Value, AgUiJson.Default.PawtraceUsageValue) is { } usage:
                {
                    leg.PawtraceUsage = true;

                    // A finished model call. MAF does not say when a model call starts, so the step starts
                    // and ends when its usage arrives: it counts the call and its tokens, not its duration.
                    var id = "model-" + (++_stepCount).ToString(System.Globalization.CultureInfo.InvariantCulture);
                    yield return ChatUpdate.StepStarted(id, ChatRunStepKind.Model, usage.Model is { Length: > 0 } model ? model : "Model", parentId: e.SubagentRunId);
                    yield return ChatUpdate.StepEnded(id, inputTokens: usage.InputTokens, outputTokens: usage.OutputTokens);
                    yield return ChatUpdate.Usage(usage.Model, usage.InputTokens, usage.OutputTokens, usage.CachedInputTokens);
                    break;
                }

                case PawtraceEvents.Guardrail when Read(e.Value, AgUiJson.Default.PawtraceGuardrailValue) is { Name.Length: > 0 } check:
                {
                    var id = "guardrail-" + (check.Id ?? check.Name);
                    if (string.Equals(check.Phase, "start", StringComparison.OrdinalIgnoreCase))
                    {
                        _guardrails.Add(id);
                        _streamingText = false;
                        yield return new ChatUpdate(Status: "Checking: " + check.Name);
                        yield return ChatUpdate.StepStarted(id, ChatRunStepKind.Custom, check.Name!, check.Detail, e.SubagentRunId);
                    }
                    else
                    {
                        if (_guardrails.Add(id))
                        {
                            yield return ChatUpdate.StepStarted(id, ChatRunStepKind.Custom, check.Name!, null, e.SubagentRunId);
                        }

                        yield return ChatUpdate.StepEnded(id, check.Detail ?? (check.Passed == false ? "Blocked" : "Passed"), isError: check.Passed == false);
                    }

                    break;
                }

                case { } name when name != PawtraceEvents.Usage && name != PawtraceEvents.Guardrail && _options.CustomEvent is { } map:
                    foreach (var update in map(name, e.Value) ?? Enumerable.Empty<ChatUpdate>())
                    {
                        yield return update;
                    }

                    break;
            }
        }

        public ChatUpdate Ask(AgUiInterrupt interrupt)
        {
            var call = interrupt.ToolCallId is { } id && _calls.TryGetValue(id, out var c) ? c : null;
            var title = interrupt.Message is { Length: > 0 } message ? message : call is not null ? $"Run {call.Name}?" : "The agent is waiting for your answer.";
            var detail = call is null ? null : call.Arguments.Length > 0 ? call.Name + " " + call.Arguments : call.Name;
            return ChatUpdate.ApprovalAsked(interrupt.Id, title, detail);
        }

        public AgUiResume Answer(AgUiInterrupt interrupt, bool approved)
        {
            AgUiApprovedCall? approvedCall = null;
            if (interrupt.ToolCallId is { } id && _calls.TryGetValue(id, out var call))
            {
                call.Held = false;
                call.Rejected = !approved;
                approvedCall = new AgUiApprovedCall { CallId = call.Id, Name = call.Name, Arguments = Arguments(call) };
            }

            return new AgUiResume
            {
                InterruptId = interrupt.Id,
                Status = "resolved",
                Payload = new AgUiApprovalPayload { Approved = approved, Accepted = approved, ToolCall = approvedCall },
            };
        }

        // A rejected call that was already shown (no blueprint to hold it back) ends as not run.
        public IEnumerable<ChatUpdate> AfterAnswers()
        {
            foreach (var call in _calls.Values.Where(c => c.Rejected && c.Shown && c.RawResult is null))
            {
                yield return ChatUpdate.ToolEnded(call.Id, "Not run: the person rejected it.", isError: true);
            }
        }

        // The reply as AG-UI messages: each finished tool call (an assistant message with the call, a tool
        // message with its result) and each text, in order. A call still waiting for its result is left
        // out (the resume carries it).
        public List<AgUiMessage> Messages(bool includePending)
        {
            var list = new List<AgUiMessage>();
            var n = 0;
            foreach (var item in _order)
            {
                n++;
                if (item is Call call && call.Parent is null && (includePending || call.RawResult is not null))
                {
                    list.Add(new AgUiMessage
                    {
                        Id = "msg-" + call.Id,
                        Role = "assistant",
                        ToolCalls = new List<AgUiToolCall> { new() { Id = call.Id, Function = new AgUiFunctionCall { Name = call.Name, Arguments = call.Arguments.ToString() } } },
                    });
                    if (call.RawResult is { } result)
                    {
                        list.Add(new AgUiMessage { Id = "result-" + call.Id, Role = "tool", ToolCallId = call.Id, Content = result });
                    }
                }
                else if (item is StringBuilder text && text.Length > 0)
                {
                    list.Add(new AgUiMessage { Id = "text-" + n.ToString(System.Globalization.CultureInfo.InvariantCulture) + "-" + list.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), Role = "assistant", Content = text.ToString() });
                }
            }

            return list;
        }

        private static JsonElement? Arguments(Call call)
        {
            var text = call.Arguments.ToString();
            if (text.Length == 0)
            {
                return null;
            }

            try
            {
                using var document = JsonDocument.Parse(text);
                return document.RootElement.Clone();
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private static T? Read<T>(JsonElement? value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> info)
            where T : class
        {
            if (value is not { ValueKind: JsonValueKind.Object } element)
            {
                return null;
            }

            try
            {
                return element.Deserialize(info);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        // A tool result as the server sent it: the string, or the JSON text of structured content.
        private static string Raw(JsonElement? content) => content switch
        {
            null => "",
            { ValueKind: JsonValueKind.String } s => s.GetString() ?? "",
            { ValueKind: JsonValueKind.Null } => "",
            { } other => other.GetRawText(),
        };

        // A tool result for the person. Agent Framework sends a tool's returned string JSON-encoded once
        // more ("\"{...}\""): unwrapped here.
        internal static string Display(JsonElement? content)
        {
            var raw = Raw(content);
            if (raw.Length >= 2 && raw[0] == '"' && raw[raw.Length - 1] == '"')
            {
                try
                {
                    return JsonSerializer.Deserialize(raw, AgUiJson.Default.String) ?? raw;
                }
                catch (JsonException)
                {
                    return raw;
                }
            }

            return raw;
        }
    }
}
