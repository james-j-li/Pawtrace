// The demos' shared screen: a BzChat on the agent and the agent debugger that follows its latest reply
// (or the reply whose run summary was pressed), in a PtAgentWorkspace. Side by side in a resizable split
// on a wide screen, a "Chat | Flow" pane switch on a narrow one; quick prompts above the prompt box once
// the chat has messages. SupportAgentDemo and DataAnalystDemo put their agent and their intro into it;
// a page with its own agent (Pawtrace's live mode) calls Render with its own DemoSetup.
using BlaizioNw.Ui;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using Pawtrace.Data;
using Pawtrace.Views;
using static NetWasm.UI.Html;

namespace Pawtrace.Demos;

/// <summary>How a host page places a demo.</summary>
public sealed class DemoOptions
{
    /// <summary>
    /// True (the default): the demo is the page, as on Pawtrace's site; the debugger's heading is the
    /// page's <c>h1</c>. False: the demo is embedded in a page that has its own <c>h1</c> (the heading
    /// is an <c>h2</c>). Either way the demo fills the height its parent gives it: give it a definite
    /// height (a flex column with a height, say).
    /// </summary>
    public bool FullHeight { get; set; } = true;

    /// <summary>
    /// Where the note above the flow links to for how it works: a path in the host's router
    /// ("/how-it-works") or an absolute URL (opened in a new tab). Null: no link.
    /// </summary>
    public string? HowItWorksHref { get; set; }

    /// <summary>Shortens every wait of the scripted agent (browser checks).</summary>
    public bool Fast { get; set; }

    /// <summary>Called with the pane just shown when a narrow screen's panes switch (see <see cref="PtAgentWorkspace.OnPaneChange"/>).</summary>
    public Action<string>? OnPaneChange { get; set; }

    /// <summary>
    /// The viewport width, in CSS pixels, from which chat and debugger sit side by side (1024 by
    /// default). A host whose content area is narrower than the viewport (a sidebar beside it) raises it.
    /// </summary>
    public double Breakpoint { get; set; } = 1024;

    /// <summary>The chat's share of a wide screen, in percent (32 by default).</summary>
    public double ChatSize { get; set; } = 32;

    /// <summary>
    /// The widest the chat starts, in CSS pixels, measured against the viewport (480 by default; see
    /// <see cref="PtAgentWorkspace.ChatMaxWidth"/>). 0 keeps <see cref="ChatSize"/>: right for a demo in a
    /// content area narrower than the viewport.
    /// </summary>
    public double ChatMaxWidth { get; set; } = 480;

    /// <summary>What goes above the note over the flow, if anything (Pawtrace's site: its live-agent bar).</summary>
    public Func<Node>? Toolbar { get; set; }

    /// <summary>
    /// Where the demo's finished runs are recorded (priced with <see cref="UsageData.Pricing"/>), so the
    /// AI usage demo shows them: <see cref="UsageData.Store"/> by default; null records nothing.
    /// </summary>
    public Pawtrace.Usage.IChatRunStore? RunStore { get; set; } = UsageData.Store;
}

/// <summary>What a demo puts into the shared workspace: its prompts, its datasets and its intro.</summary>
public sealed record DemoSetup(
    string Placeholder,
    IReadOnlyList<string> Suggestions,
    (string Key, string Label, string Prompt)[] Scenarios,
    string EmptyText)
{
    /// <summary>Where views find their datasets; set, the chat draws chart, table, stats and timeline views.</summary>
    public IChatDataSource? DataSource { get; init; }

    /// <summary>What goes above the debugger: the note, the datasets.</summary>
    public Func<Content>? Intro { get; init; }

    /// <summary>The chat header's subtitle, where it fits.</summary>
    public string Mode { get; init; } = "scripted demo";
}

/// <summary>The chat and the debugger on one agent, with the quick prompts: the screen of every demo.</summary>
public static class DemoWorkspace
{
    /// <summary>The workspace on <paramref name="blueprint"/>, answered by <paramref name="responder"/>.</summary>
    public static Node Render(AgentBlueprint blueprint, ChatResponder responder, DemoSetup setup, DemoOptions? options = null)
    {
        options ??= new DemoOptions();
        ChatViews? views = null;
        if (setup.DataSource is not null)
        {
            views = new ChatViews();
            PawtraceViews.Register(views, setup.DataSource);
        }

        var session = new ChatSession(responder);
        if (options.RunStore is { } runStore)
        {
            Pawtrace.Usage.PtRunRecorder.Attach(session, runStore, UsageData.Pricing, blueprint.Name);
        }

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
                P(Class("text-sm text-pretty text-muted-foreground"), setup.EmptyText))),
            // The subtitle shows only where it fits whole (a narrow chat pane hides it, never cuts it).
            Header = new Slot(() => new Content[]
            {
                new BzIcon { Icon = BzGlyphs.Sparkles, Attributes = [Class("size-4 shrink-0 text-muted-foreground")] },
                Div(Class("@container flex min-w-0 flex-1 items-baseline gap-2"),
                    Span(Class("shrink-0 text-sm font-medium whitespace-nowrap"), blueprint.Name),
                    Span(Attr("data-slot", "chat-subtitle"), Class("hidden text-xs whitespace-nowrap text-muted-foreground @[14rem]:inline"), setup.Mode)),
                new BzButton
                {
                    Variant = ButtonVariant.Ghost,
                    Size = ButtonSize.Sm,
                    Attributes = [Id("chat-new"), Class("shrink-0 pointer-coarse:h-11")],
                    OnClick = session.Clear,
                    ChildContent = new Slot(() => "New chat"),
                },
            }),
            // A suggestion longer than a narrow chat wraps (the button's own whitespace-nowrap otherwise
            // wins over BzChat's whitespace-normal, and the text runs out of the pane). On a touch screen
            // Approve and Reject are 44px tall, as every other control of the demo.
            Attributes =
            [
                Id("chat"),
                Class("[&_[data-slot=chat-suggestions]>button]:whitespace-normal pointer-coarse:[&_[data-slot=approval-actions]_button]:h-11 pointer-coarse:[&_[data-slot=approval-actions]_button]:px-4"),
            ],
        }.Render();

        // The scenarios stay one press away once the chat has messages (its own suggestions only show
        // while it is empty): one row above the prompt box that scrolls sideways on a phone.
        Node QuickPrompts() => Div(
            Attr("data-slot", "quick-prompts"),
            Attr("role", "group"),
            Attr("aria-label", "Try a scenario"),
            Class("pt-quick-prompts mx-auto flex w-full max-w-3xl min-w-0 items-center gap-2 overflow-x-auto overscroll-x-contain px-3 pb-2 sm:flex-wrap sm:overflow-visible"),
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

        const string HeadingClasses = "text-base font-semibold";
        Node Debugger() => Div(Id("debugger"), Class("flex min-w-0 flex-col gap-3"),
            Div(Class("flex min-w-0 flex-col gap-2"),
                Div(Class("flex min-w-0 items-baseline justify-between gap-3"),
                    options.FullHeight ? H1(Class(HeadingClasses), "Agent debugger") : H2(Class(HeadingClasses), "Agent debugger"),
                    Span(Class("truncate text-xs text-muted-foreground"), Text(() => picked.Value is not null ? "Showing a picked reply" : "Following the latest reply"))),
                setup.Intro is { } intro ? intro() : Spread()),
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
            Breakpoint = options.Breakpoint,
            ChatSize = options.ChatSize,
            ChatMaxWidth = options.ChatMaxWidth,
            OnPaneChange = options.OnPaneChange,
            Chat = new Slot(() => Chat()),
            AbovePrompt = new Slot(() => When(() => session.Messages.Value.Count > 0, QuickPrompts)),
            Debugger = new Slot(() => Div(Class("px-3 py-4 sm:p-6 [@media(max-height:30rem)]:py-3"), Debugger())),
        }.Render();
    }

    /// <summary>
    /// The link to how it works, at the end of a note: a route of the host's (<c>/how-it-works</c>) or
    /// an absolute URL, opened in a new tab. Nothing when <paramref name="href"/> is null.
    /// </summary>
    public static Content HowItWorks(string? href, string label)
    {
        if (href is null)
        {
            return Spread();
        }

        const string Classes = "font-medium text-foreground underline underline-offset-4 pointer-coarse:inline-flex pointer-coarse:min-h-11 pointer-coarse:items-center";
        return href.StartsWith("http://", StringComparison.Ordinal) || href.StartsWith("https://", StringComparison.Ordinal)
            ? A(Href(href), Attr("target", "_blank"), Attr("rel", "noopener"), Attr("id", "demo-how-it-works"), Class(Classes), label)
            : Link(href, Attr("id", "demo-how-it-works"), Class(Classes), label);
    }
}
