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
            Header = new Slot(() => new Content[]
            {
                new BzIcon { Icon = BzGlyphs.Sparkles, Attributes = [Class("size-4 text-muted-foreground")] },
                Span(Class("text-sm font-medium"), "Support agent"),
                Span(Class("truncate text-xs text-muted-foreground"), "scripted demo"),
                Div(Class("ms-auto")),
                new BzButton
                {
                    Variant = ButtonVariant.Ghost,
                    Size = ButtonSize.Sm,
                    Attributes = [Id("chat-new")],
                    OnClick = session.Clear,
                    ChildContent = new Slot(() => "New chat"),
                },
            }),
            Attributes = [Id("chat")],
        }.Render();

        Node Debugger() => Div(Id("debugger"), Class("flex min-w-0 flex-col gap-3"),
            Div(Class("flex min-w-0 items-baseline justify-between gap-3"),
                H1(Class("text-base font-semibold"), "Agent debugger"),
                Span(Class("truncate text-xs text-muted-foreground"), Text(() => picked.Value is not null ? "Showing a picked reply" : "Following the latest reply"))),
            new PtAgentDebugger
            {
                Blueprint = SupportAgent.Blueprint,
                Session = session,
                Run = new Prop<ChatRun?>(() => picked.Value),
            });

        // The page fills the screen under the header (whose height is --site-header, see site.css); the
        // workspace's panes scroll, the page does not.
        return Main(Id("main"), Attr("data-page", "flow"), Class("flex h-[calc(100dvh-var(--site-header))] min-h-0 min-w-0 flex-col overflow-hidden"),
            new PtAgentWorkspace
            {
                Blueprint = SupportAgent.Blueprint,
                Session = session,
                Pane = pane,
                Chat = new Slot(() => Chat()),
                Debugger = new Slot(() => Div(Class("px-3 py-4 sm:p-6 [@media(max-height:30rem)]:py-3"), Debugger())),
            });
    }
}
