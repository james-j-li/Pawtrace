using BlaizioNw.Ui;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using Pawtrace;
using Pawtrace.AgUi;
using Pawtrace.Data;
using Pawtrace.Views;
using static NetWasm.UI.Html;

namespace Site;

/// <summary>
/// The demo: a support agent's chat beside the agent debugger, which follows the latest reply live (or
/// the reply whose run summary was pressed), in a <see cref="PtAgentWorkspace"/>: side by side in a
/// resizable split on a wide screen, a "Chat | Flow" pane switch on a narrow one. By default the agent
/// is scripted and runs in the browser. With <c>?agent=http://localhost:5179</c> (or "Connect to your
/// agent") the page talks to a running agent over AG-UI instead (Pawtrace.AgUi), with the blueprint
/// that agent serves at <c>/blueprint</c>.
/// </summary>
public static class FlowPage
{
    private enum Live
    {
        Connecting,
        Ready,
        Failed,
    }

    public static Node Build()
    {
        SiteJs.SetTitle("Agent flow demo - Pawtrace");
        SiteJs.GuardKeyboardScroll();
        var agent = SiteJs.Query("agent");

        // The page fills the screen under the header (whose height is --site-header, see site.css); the
        // workspace's panes scroll, the page does not. overflow-clip, not hidden: a clipped box cannot be
        // scrolled by a script or by a focused field either.
        Node Page(params Content[] content) =>
            Main(Id("main"), Attr("data-page", "flow"), Attr("data-mode", agent.Length > 0 ? "live" : "scripted"),
                Class("flex h-[calc(100dvh-var(--site-header))] min-h-0 min-w-0 flex-col overflow-clip"), Spread(content));

        if (agent.Length == 0)
        {
            return Page(Workspace(SupportAgent.Blueprint, SupportAgent.Responder(SiteJs.Query("fast") == "1"), null, Support));
        }

        // Live: load the agent's blueprint, then show the workspace on it; or say what to fix.
        var url = LiveAgent.Normalize(agent);
        var state = new Signal<Live>(Live.Connecting);
        var error = new Signal<string>("");
        AgentBlueprint? blueprint = null;
        var http = new HttpClient();

        async Task Connect()
        {
            state.Value = Live.Connecting;
            try
            {
                if (url is null)
                {
                    throw new FormatException($"\"{agent}\" is not an address. Use one like http://localhost:5179.");
                }

                blueprint = await AgUiBlueprint.LoadAsync(http, url + "/blueprint");
                state.Value = Live.Ready;
            }
            catch (Exception ex)
            {
                error.Value = ex is FormatException && url is not null
                    ? $"{url}/blueprint did not answer with a Pawtrace blueprint: {ex.Message}"
                    : ex.Message;
                state.Value = Live.Failed;
            }
        }

        _ = Connect();
        return Page(
            When(() => state.Value == Live.Connecting, () => Div(Attr("data-slot", "live-connecting"), Attr("role", "status"),
                Class("flex flex-1 items-center justify-center gap-3 p-6 text-sm text-muted-foreground"),
                new BzSpinner { Attributes = [Class("size-4")] },
                Span("Connecting to " + LiveAgent.Host(url ?? agent) + "…"))),
            When(() => state.Value == Live.Failed, () => Failure(url ?? agent, () => error.Value, () => _ = Connect())),
            When(() => state.Value == Live.Ready, () => Workspace(blueprint!,
                AgUiResponder.Create(http, url + "/agent", new AgUiOptions
                {
                    Blueprint = blueprint,
                    ViewTools = PawtraceViewTools.Default,
                    DataSource = new HttpChatDataSource(http, url + "/datasets"),
                }),
                url,
                Support with { DataSource = new HttpChatDataSource(http, url + "/datasets") })));
    }

    private static readonly DemoSetup Support = new(
        "Ask the support agent",
        SupportAgent.Suggestions,
        SupportAgent.Scenarios,
        "A scripted agent, no model behind it. Pick a question, then follow it under Flow: guardrails, the model, tools, a hand-off and an approval.");

    // The chat and the debugger on one agent: the scripted one (live is null) or the one at live.
    internal static Node Workspace(AgentBlueprint blueprint, ChatResponder responder, string? live, DemoSetup setup)
    {
        ChatViews? views = null;
        if (setup.DataSource is not null)
        {
            views = new ChatViews();
            PawtraceViews.Register(views, setup.DataSource);
        }

        var session = new ChatSession(responder);
        var mode = live is null ? "scripted demo" : "live: " + LiveAgent.Host(live);

        // The run the debugger shows: a reply picked from the chat, else the latest (live).
        var picked = new Signal<ChatRun?>(null);
        var count = new Computed<int>(() => session.Messages.Value.Count);
        _ = new Effect(() =>
        {
            _ = count.Value;
            picked.Value = null;
        });

        // On a narrow screen the chat and the flow are two panes; a run summary's press opens the flow.
        var pane = new Signal<string>(PtWorkspace.ChatPane);

        Node Chat() => new BzChat
        {
            Session = session,
            Suggestions = setup.Suggestions,
            AllowAttachments = false,
            Placeholder = setup.Placeholder,
            Views = views,
            UsageDetail = ChatUsageDetail.Full,
            OnRunOpen = m =>
            {
                picked.Value = m.Run;
                pane.Value = PtWorkspace.FlowPane;
            },
            Empty = new Slot(() => Div(Class("flex max-w-sm flex-col items-center gap-2"),
                Span(Class("flex size-10 items-center justify-center rounded-xl bg-primary/10 text-primary"), new BzIcon { Icon = BzGlyphs.Sparkles, Attributes = [Class("size-5")] }),
                P(Class("text-sm font-medium"), blueprint.Name),
                P(Class("text-sm text-pretty text-muted-foreground"), live is null
                    ? setup.EmptyText
                    : $"The agent at {LiveAgent.Host(live)}, over AG-UI. Pick a question, then follow it under Flow."))),
            // The subtitle shows only where it fits whole (a narrow chat pane hides it, never cuts it).
            Header = new Slot(() => new Content[]
            {
                new BzIcon { Icon = BzGlyphs.Sparkles, Attributes = [Class("size-4 shrink-0 text-muted-foreground")] },
                Div(Class("@container flex min-w-0 flex-1 items-baseline gap-2"),
                    Span(Class("shrink-0 text-sm font-medium whitespace-nowrap"), blueprint.Name),
                    Span(Attr("data-slot", "chat-subtitle"), Class("hidden text-xs whitespace-nowrap text-muted-foreground @[14rem]:inline"), mode)),
                new BzButton
                {
                    Variant = ButtonVariant.Ghost,
                    Size = ButtonSize.Sm,
                    Attributes = [Id("chat-new"), Class("shrink-0 pointer-coarse:h-10")],
                    OnClick = session.Clear,
                    ChildContent = new Slot(() => "New chat"),
                },
            }),
            Attributes = [Id("chat")],
        }.Render();

        // The scenarios stay one press away once the chat has messages (its own suggestions only show
        // while it is empty): one row above the prompt box that scrolls sideways on a phone.
        Node QuickPrompts() => Div(
            Attr("data-slot", "quick-prompts"),
            Attr("role", "group"),
            Attr("aria-label", "Try a scenario"),
            Class("quick-prompts mx-auto flex w-full max-w-3xl min-w-0 items-center gap-2 overflow-x-auto overscroll-x-contain px-3 pb-2 sm:flex-wrap sm:overflow-visible"),
            Span(Class("shrink-0 text-xs text-muted-foreground"), "Try"),
            Spread(setup.Scenarios.Select(s => (Content)new BzButton
            {
                Variant = ButtonVariant.Outline,
                Size = ButtonSize.Xs,
                Disabled = new Prop<bool>(() => session.Busy.Value),
                OnClick = () => _ = session.SendAsync(s.Prompt),
                Attributes =
                [
                    Attr("data-scenario", s.Key),
                    Attr("title", s.Prompt),
                    Class("h-8 shrink-0 rounded-full px-3 whitespace-nowrap pointer-coarse:h-11 pointer-coarse:px-4"),
                ],
                ChildContent = new Slot(() => s.Label),
            }).ToArray()));

        Node Debugger() => Div(Id("debugger"), Class("flex min-w-0 flex-col gap-3"),
            Div(Class("flex min-w-0 flex-col gap-2"),
                Div(Class("flex min-w-0 items-baseline justify-between gap-3"),
                    H1(Class("text-base font-semibold"), "Agent debugger"),
                    Span(Class("truncate text-xs text-muted-foreground"), Text(() => picked.Value is not null ? "Showing a picked reply" : "Following the latest reply"))),
                setup.Intro is { } intro ? (Content)intro() : Spread(
                    LiveAgent.Bar(live),
                    P(Attr("data-slot", "demo-note"), Class("text-xs text-pretty text-muted-foreground"),
                        live is null
                            ? "This demo is scripted and runs entirely in your browser, with no model behind it. "
                            : $"Connected over AG-UI to {live}/agent; the flow is drawn from {live}/blueprint. ",
                        Link("/how-it-works", Attr("id", "demo-how-it-works"), Class("font-medium text-foreground underline underline-offset-4 pointer-coarse:inline-flex pointer-coarse:min-h-11 pointer-coarse:items-center"),
                            "How it connects to your agent")))),
            new PtAgentDebugger
            {
                Blueprint = blueprint,
                Session = session,
                Run = new Prop<ChatRun?>(() => picked.Value),
            });

        return new PtAgentWorkspace
        {
            Blueprint = blueprint,
            Session = session,
            Pane = pane,
            OnPaneChange = _ => SiteJs.ResetScroll(),
            Chat = new Slot(() => Chat()),
            AbovePrompt = new Slot(() => When(() => session.Messages.Value.Count > 0, QuickPrompts)),
            Debugger = new Slot(() => Div(Class("px-3 py-4 sm:p-6 [@media(max-height:30rem)]:py-3"), Debugger())),
        }.Render();
    }

    // The agent could not be reached: what happened, and how to fix it.
    private static Node Failure(string agent, Func<string> error, Action retry) =>
        Div(Attr("data-slot", "live-error"), Class("flex flex-1 justify-center overflow-y-auto p-4 sm:items-center sm:p-6"),
            Div(Class("flex w-full max-w-xl min-w-0 flex-col gap-4"),
                new BzAlert
                {
                    Variant = AlertVariant.Destructive,
                    ChildContent = new Slot(() => new Content[]
                    {
                        new BzAlertTitle { ChildContent = new Slot(() => "Can't connect to the agent") },
                        new BzAlertDescription { ChildContent = new Slot(() => P(Attr("data-slot", "live-error-message"), Class("break-words"), Text(error))) },
                    }),
                },
                Div(Class("flex flex-col gap-2 text-sm"),
                    P(Class("font-medium"), "To fix it"),
                    Ol(Class("flex list-decimal flex-col gap-2 ps-5 text-pretty text-muted-foreground"),
                        Li("Start the agent. The server sample runs with no key: ",
                            Code(Class("rounded bg-muted px-1 py-0.5 font-mono text-xs break-words text-foreground"), "dotnet run --project samples/Pawtrace.Sample.Server")),
                        Li("Check the address: ", Code(Class("rounded bg-muted px-1 py-0.5 font-mono text-xs break-words text-foreground"), agent), " should answer ",
                            Code(Class("rounded bg-muted px-1 py-0.5 font-mono text-xs text-foreground"), "/blueprint"), " and ", Code(Class("rounded bg-muted px-1 py-0.5 font-mono text-xs text-foreground"), "/agent"), "."),
                        Li("Allow this site's origin on the server (CORS): add ",
                            Code(Class("rounded bg-muted px-1 py-0.5 font-mono text-xs break-words text-foreground"), SiteJs.Origin()), " to ",
                            Code(Class("rounded bg-muted px-1 py-0.5 font-mono text-xs text-foreground"), "Cors:Origins"),
                            ". If the browser asks to let this page reach devices on your network, allow it."))),
                Div(Class("flex flex-wrap items-center gap-2"),
                    new BzButton
                    {
                        Attributes = [Attr("data-slot", "live-retry"), Class("pointer-coarse:h-11")],
                        OnClick = retry,
                        ChildContent = new Slot(() => "Try again"),
                    },
                    new BzButton
                    {
                        Variant = ButtonVariant.Outline,
                        Attributes = [Attr("data-slot", "live-scripted"), Class("pointer-coarse:h-11")],
                        OnClick = () => SiteJs.Navigate("flow"),
                        ChildContent = new Slot(() => "Use the scripted demo"),
                    }),
                LiveAgent.Form(agent, open: true)));
}

/// <summary>What a demo page puts around the shared workspace: its prompts, its datasets and its intro.</summary>
internal sealed record DemoSetup(
    string Placeholder,
    IReadOnlyList<string> Suggestions,
    (string Key, string Label, string Prompt)[] Scenarios,
    string EmptyText)
{
    /// <summary>Where views find their datasets; set, the chat draws chart, table, stats and timeline views.</summary>
    public IChatDataSource? DataSource { get; init; }

    /// <summary>What goes above the debugger instead of the live-agent bar and the note.</summary>
    public Func<Node>? Intro { get; init; }
}
