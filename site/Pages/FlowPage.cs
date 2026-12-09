using BlaizioNw.Ui;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using Pawtrace;
using static NetWasm.UI.Html;

namespace Site;

/// <summary>
/// The demo: the scripted support agent's chat beside the agent debugger, which follows the latest
/// reply live (or the reply whose run summary was pressed), in a <see cref="PtAgentWorkspace"/>: side by
/// side in a resizable split on a wide screen, a "Chat | Flow" pane switch on a narrow one.
/// </summary>
public static class FlowPage
{
    public static Node Build()
    {
        SiteJs.SetTitle("Agent flow demo - Pawtrace");
        var fast = SiteJs.Query("fast") == "1";
        SiteJs.GuardKeyboardScroll();
        var session = new ChatSession(SupportAgent.Responder(fast));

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
            Suggestions = SupportAgent.Suggestions,
            AllowAttachments = false,
            Placeholder = "Ask the support agent",
            UsageDetail = ChatUsageDetail.Full,
            OnRunOpen = m =>
            {
                picked.Value = m.Run;
                pane.Value = PtWorkspace.FlowPane;
            },
            Empty = new Slot(() => Div(Class("flex max-w-sm flex-col items-center gap-2"),
                Span(Class("flex size-10 items-center justify-center rounded-xl bg-primary/10 text-primary"), new BzIcon { Icon = BzGlyphs.Sparkles, Attributes = [Class("size-5")] }),
                P(Class("text-sm font-medium"), "Support agent"),
                P(Class("text-sm text-pretty text-muted-foreground"), "A scripted agent, no model behind it. Pick a question, then follow it under Flow: guardrails, the model, tools, a hand-off and an approval."))),
            // The subtitle shows only where it fits whole (a narrow chat pane hides it, never cuts it).
            Header = new Slot(() => new Content[]
            {
                new BzIcon { Icon = BzGlyphs.Sparkles, Attributes = [Class("size-4 shrink-0 text-muted-foreground")] },
                Div(Class("@container flex min-w-0 flex-1 items-baseline gap-2"),
                    Span(Class("shrink-0 text-sm font-medium whitespace-nowrap"), "Support agent"),
                    Span(Attr("data-slot", "chat-subtitle"), Class("hidden text-xs whitespace-nowrap text-muted-foreground @[12rem]:inline"), "scripted demo")),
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
            Spread(SupportAgent.Scenarios.Select(s => (Content)new BzButton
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
            Div(Class("flex min-w-0 flex-col gap-1"),
                Div(Class("flex min-w-0 items-baseline justify-between gap-3"),
                    H1(Class("text-base font-semibold"), "Agent debugger"),
                    Span(Class("truncate text-xs text-muted-foreground"), Text(() => picked.Value is not null ? "Showing a picked reply" : "Following the latest reply"))),
                P(Attr("data-slot", "demo-note"), Class("text-xs text-pretty text-muted-foreground"),
                    "This demo is scripted and runs entirely in your browser, with no model behind it. ",
                    Link("/how-it-works", Attr("id", "demo-how-it-works"), Class("font-medium text-foreground underline underline-offset-4 pointer-coarse:inline-flex pointer-coarse:min-h-11 pointer-coarse:items-center"),
                        "How it connects to your agent"))),
            new PtAgentDebugger
            {
                Blueprint = SupportAgent.Blueprint,
                Session = session,
                Run = new Prop<ChatRun?>(() => picked.Value),
            });

        // The page fills the screen under the header (whose height is --site-header, see site.css); the
        // workspace's panes scroll, the page does not. overflow-clip, not hidden: a clipped box cannot be
        // scrolled by a script or by a focused field either.
        return Main(Id("main"), Attr("data-page", "flow"), Class("flex h-[calc(100dvh-var(--site-header))] min-h-0 min-w-0 flex-col overflow-clip"),
            new PtAgentWorkspace
            {
                Blueprint = SupportAgent.Blueprint,
                Session = session,
                Pane = pane,
                OnPaneChange = _ => SiteJs.ResetScroll(),
                Chat = new Slot(() => Chat()),
                AbovePrompt = new Slot(() => When(() => session.Messages.Value.Count > 0, QuickPrompts)),
                Debugger = new Slot(() => Div(Class("px-3 py-4 sm:p-6 [@media(max-height:30rem)]:py-3"), Debugger())),
            });
    }
}
