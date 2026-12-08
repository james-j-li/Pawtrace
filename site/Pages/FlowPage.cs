using BlaizioNw.Ui;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using Pawtrace;
using static NetWasm.UI.Html;

namespace Site;

/// <summary>
/// The demo: the scripted support agent's chat beside the agent debugger, which follows the latest
/// reply live (or the reply whose run summary was pressed). Side by side in a resizable split on a wide
/// screen; stacked, chat first, on a narrow one.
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

        var wide = new Signal<bool?>(null);
        void Measure() => wide.Value = Viewport().Width >= 1024;
        OnMount(Measure);
        OnWindow("resize", _ => Measure());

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
                if (wide.Peek() == false)
                {
                    _ = SiteJs.ScrollTo("debugger");
                }
            },
            Empty = new Slot(() => Div(Class("flex max-w-sm flex-col items-center gap-2"),
                Span(Class("flex size-10 items-center justify-center rounded-xl bg-primary/10 text-primary"), new BzIcon { Icon = BzGlyphs.Sparkles, Attributes = [Class("size-5")] }),
                P(Class("text-sm font-medium"), "Support agent"),
                P(Class("text-sm text-pretty text-muted-foreground"), "A scripted agent, no model behind it. Pick a question and watch the flow on the right: guardrails, the model, tools, a hand-off and an approval."))),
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

        return Main(Id("main"), Attr("data-page", "flow"), Class("flex min-h-0 min-w-0 flex-1 flex-col"),
            Each(() => new[] { wide.Value }, w => w?.ToString() ?? "unknown", w => w switch
            {
                true => Div(Class("flex h-[calc(100dvh-3.5rem)] min-h-0 min-w-0"),
                    new BzResizablePanelGroup
                    {
                        Attributes = [Class("min-h-0 flex-1")],
                        ChildContent = new Slot(() => new Content[]
                        {
                            new BzResizablePanel
                            {
                                DefaultSize = 32,
                                MinSize = 24,
                                MaxSize = 50,
                                Attributes = [Class("flex min-h-0 min-w-0 flex-col")],
                                ChildContent = new Slot(() => Chat()),
                            },
                            new BzResizableHandle { Handle = ResizableHandleVariant.Line, AriaLabel = "Resize the chat" },
                            new BzResizablePanel
                            {
                                DefaultSize = 68,
                                MinSize = 40,
                                Attributes = [Class("min-h-0 min-w-0 overflow-y-auto")],
                                ChildContent = new Slot(() => Div(Class("p-4 sm:p-6"), Debugger())),
                            },
                        }),
                    }),
                false => Div(Class("flex min-w-0 flex-col"),
                    Div(Class("flex h-[34rem] max-h-[78dvh] min-h-0 flex-col border-b border-border"), Chat()),
                    Div(Class("min-w-0 px-3 py-5 sm:px-6"), Debugger())),
                _ => Div(Class("flex-1")),
            }));
    }
}
