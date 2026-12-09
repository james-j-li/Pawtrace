using BlaizioNw.Ui;
using NetWasm.UI;
using static NetWasm.UI.Html;

namespace Site;

/// <summary>The home page: what Pawtrace is, honestly an early preview, and the way to the demo.</summary>
public static class LandingPage
{
    public static Node Build()
    {
        SiteJs.SetTitle("Pawtrace - see what your AI agent is doing");
        return Main(Id("main"), Class("flex-1"),
            Section(Class("hero-glow border-b border-border"),
                Div(Class("mx-auto flex max-w-3xl flex-col items-center gap-6 px-6 py-20 text-center sm:py-28"),
                    new BzBadge { Variant = BadgeVariant.Outline, ChildContent = new Slot(() => "Early preview · not on NuGet yet") },
                    H1(Class("text-4xl font-semibold tracking-tight text-balance sm:text-5xl"), "See what your AI agent is doing"),
                    P(Class("max-w-2xl text-lg text-pretty text-muted-foreground"),
                        "Pawtrace is a C# UI kit for agent-powered apps on NetWasm.UI. It shows how an agent is built, " +
                        "where it is in a run, which tools it called, what each layer returned and which guardrail stopped it."),
                    Div(Class("flex flex-wrap items-center justify-center gap-3"),
                        new BzButton
                        {
                            Size = ButtonSize.Lg,
                            RenderAs = new Slot<BlaizioNw.BzRenderProps>(p => Link("/flow", Spread(p.Attributes), Attr("id", "open-demo"),
                                "Open the demo", new BzIcon { Icon = SiteIcons.ArrowRight, Attributes = [Class("size-4")] })),
                        },
                        new BzButton
                        {
                            Size = ButtonSize.Lg,
                            Variant = ButtonVariant.Outline,
                            RenderAs = new Slot<BlaizioNw.BzRenderProps>(p => Link("/data", Spread(p.Attributes), Attr("id", "open-data"),
                                "Ask your data")),
                        },
                        new BzButton
                        {
                            Size = ButtonSize.Lg,
                            Variant = ButtonVariant.Outline,
                            RenderAs = new Slot<BlaizioNw.BzRenderProps>(p => Link("/usage", Spread(p.Attributes), Attr("id", "open-usage"),
                                "AI usage")),
                        },
                        new BzButton
                        {
                            Size = ButtonSize.Lg,
                            Variant = ButtonVariant.Outline,
                            RenderAs = new Slot<BlaizioNw.BzRenderProps>(p => Link("/how-it-works", Spread(p.Attributes), Attr("id", "open-how-it-works"),
                                "How it connects to your agent")),
                        },
                        new BzButton
                        {
                            Size = ButtonSize.Lg,
                            Variant = ButtonVariant.Ghost,
                            RenderAs = new Slot<BlaizioNw.BzRenderProps>(p => A(Href(Links.Repository), Attr("target", "_blank"), Attr("rel", "noopener"), Spread(p.Attributes),
                                new BzIcon { Icon = SiteIcons.Github, Attributes = [Class("size-4")] }, "GitHub")),
                        }))),
            Section(Class("mx-auto grid max-w-5xl gap-4 px-6 py-16 sm:grid-cols-2 lg:grid-cols-3"),
                Feature("Agent flow", "The agent as it is built: input guardrails, the model, its tools and sub-agents, output checks. " +
                    "A run lights up the path live; pick any node to see its calls."),
                Feature("Run inspector", "Every step of a reply on a time axis, nested by parent, with duration, tokens, input and output."),
                Feature("Replay", "Scrub a finished run to see the state at any moment, or play it back at up to four times speed."),
                Feature("Views in the chat", "The agent answers with a chart, a table, figures or a timeline it asks for by tool call; checked first, drawn from a million rows if need be."),
                Feature("AI usage", "Tokens, cost, errors and latency over every run, by model and agent, against the period before; any run opens in its waterfall. 100,000 runs in the demo."),
                Feature("Your own agent", "Pawtrace.AgUi connects the chat and the flow to an agent on your server over AG-UI, approvals included; a sample runs on Microsoft Agent Framework.")),
            Section(Class("mx-auto max-w-3xl px-6 pb-20 text-sm text-muted-foreground"),
                P(Class("text-pretty"),
                    "Pawtrace reads the chat model of ", A(Href(Links.Blaizio), Class("text-foreground underline underline-offset-4"), "BlaizioNw"),
                    " (a reply's parts and its run record) and follows its theme. It holds no model SDK, key or endpoint: your server talks to the model. " +
                    "Built with ", A(Href(Links.NetWasmUi), Class("text-foreground underline underline-offset-4"), "NetWasm.UI"),
                    ": C# compiled ahead of time to WebAssembly, no Blazor. MIT licensed.")));
    }

    private static Node Feature(string title, string text) =>
        Div(Class("flex flex-col gap-2 rounded-xl border border-border bg-card p-5"),
            H2(Class("text-base font-medium"), title),
            P(Class("text-sm text-pretty text-muted-foreground"), text));
}
