using BlaizioNw.Ui;
using NetWasm.UI;
using static NetWasm.UI.Html;

namespace Site;

/// <summary>
/// How Pawtrace connects to a real agent: the agent on the server, an AG-UI event stream, Pawtrace.AgUi in
/// the browser, what you see; how Microsoft Agent Framework's concepts map; a server and a browser
/// sample. The long version is docs/agent-framework.md. Says plainly that the demo is scripted, and how
/// to switch it to a live agent.
/// </summary>
public static class HowItWorksPage
{
    private const string ServerCode = """
        // samples/Pawtrace.Sample.Server has it all (dotnet run, no key: a scripted model).
        // dotnet add package Microsoft.Agents.AI.Hosting.AGUI.AspNetCore --prerelease
        var builder = WebApplication.CreateBuilder(args);
        builder.Services.AddAGUIServer();
        builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
            .WithOrigins("https://your-pawtrace-site.example").AllowAnyHeader().WithMethods("GET", "POST")));

        AIFunction[] tools =
        [
            AIFunctionFactory.Create(LookupCustomer, name: "lookup_customer"),
            new ApprovalRequiredAIFunction(AIFunctionFactory.Create(IssueRefund, name: "issue_refund")),
        ];

        // On Azure AI Foundry, or any IChatClient; the credentials stay on the server.
        AIAgent agent = chatClient.AsAIAgent(new ChatClientAgentOptions
        {
            Name = "Support agent",
            ChatOptions = new() { Instructions = "You are the support agent of an online shop.", Tools = tools },
            DisableApprovalResponseBinding = true, // the browser sends the approval back with the history
        });

        var app = builder.Build();
        app.UseCors();
        // The blueprint the flow is drawn from, built from the same tools: the names always match.
        app.MapGet("/blueprint", () => Results.Text(Blueprint(agent, tools).ToJson(), "application/json"));
        app.MapAGUIServer("/agent", agent); // AG-UI: HTTP POST in, server-sent events out
        app.Run();
        """;

    private const string BrowserCode = """
        // Pawtrace.AgUi: the blueprint from the server, and a ChatResponder that speaks AG-UI.
        var http = new HttpClient();
        AgentBlueprint blueprint = await AgUiBlueprint.LoadAsync(http, "https://your-agent.example/blueprint");
        var session = new ChatSession(AgUiResponder.Create(http, "https://your-agent.example/agent",
            new AgUiOptions { Blueprint = blueprint }));

        // The chat beside the debugger: text, tool calls, approvals (Approve resumes the run), guardrails.
        new PtAgentWorkspace
        {
            Blueprint = blueprint,
            Session = session,
            Chat = new Slot(() => new BzChat { Session = session }.Render()),
            Debugger = new Slot(() => new PtAgentDebugger { Blueprint = blueprint, Session = session }.Render()),
        };
        """;

    private static readonly (string Agent, string Pawtrace, string Note)[] Mapping =
    [
        ("Agent: model and instructions", "AgentBlueprint", "Name, Model, Instructions"),
        ("Tool (AIFunction)", "AgentTool", "Same name on both sides"),
        ("ApprovalRequiredAIFunction", "AgentTool { RequiresApproval = true }", "The node says \"asks first\""),
        ("Middleware, guardrails", "AgentGuardrail", "Input, Output or Tool stage"),
        ("Streaming text", "ChatUpdate.Text", "TEXT_MESSAGE_CONTENT"),
        ("FunctionCallContent, tool call events", "ChatUpdate.ToolStarted / ToolArgs / ToolEnded", "TOOL_CALL_START, _ARGS, _RESULT"),
        ("ApprovalRequiredAIFunction asks first", "ChatUpdate.ApprovalAsked + WaitForApprovalAsync", "An AG-UI interrupt; the answer resumes the run"),
        ("Guardrail middleware", "A pawtrace.guardrail CUSTOM event", "Lights the guardrail: passed or blocked"),
        ("UsageContent", "A pawtrace.usage CUSTOM event", "Tokens per model call"),
        ("A sub-agent as a tool (AsAIFunction)", "AgentBlueprint.SubAgents, ToolName", "Its tool call lights the sub-agent"),
    ];

    public static Node Build()
    {
        SiteJs.SetTitle("How it connects to your agent - Pawtrace");
        return Main(Id("main"), Attr("data-page", "how-it-works"), Class("flex-1"),
            Section(Class("hero-glow border-b border-border"),
                Div(Class("mx-auto flex max-w-3xl flex-col items-center gap-5 px-5 py-14 text-center sm:px-6 sm:py-20"),
                    new BzBadge { Variant = BadgeVariant.Outline, ChildContent = new Slot(() => "Microsoft Agent Framework · AG-UI") },
                    H1(Class("text-3xl font-semibold tracking-tight text-balance sm:text-5xl"), "How it connects to your agent"),
                    P(Class("max-w-2xl text-base text-pretty text-muted-foreground sm:text-lg"),
                        "Your agent runs on your server, with its model, keys and tools. Pawtrace runs in the browser, C# compiled to " +
                        "WebAssembly, and only receives a stream of events: what the agent says, which tools it calls, what it asks first."),
                    Div(Attr("data-slot", "scripted-note"), Class("flex max-w-2xl items-start gap-3 rounded-xl border border-border bg-card px-4 py-3 text-start text-sm text-card-foreground"),
                        new BzIcon { Icon = BzGlyphs.InfoCircle, Attributes = [Class("mt-0.5 size-4 shrink-0 text-primary")] },
                        P(Class("text-pretty"),
                            Span(Class("font-medium"), "The demo is scripted. "),
                            Span(Class("text-muted-foreground"), "The "),
                            Link("/flow", Class("font-medium underline underline-offset-4"), "agent flow demo"),
                            Span(Class("text-muted-foreground"), " runs entirely in your browser, with no model and no server behind it. Its "),
                            Span(Class("font-medium"), "Connect to your agent"),
                            Span(Class("text-muted-foreground"), " button switches it to live mode against an agent that speaks AG-UI, such as the server sample in the repository."))))),
            Section(Attr("aria-labelledby", "steps-title"), Class("mx-auto max-w-5xl px-5 py-14 sm:px-6"),
                H2(Id("steps-title"), Class("text-xl font-semibold tracking-tight"), "Four steps, end to end"),
                Ol(Attr("data-slot", "how-steps"), Class("mt-6 grid gap-4 sm:grid-cols-2 lg:grid-cols-4"),
                    Step(1, SiteIcons.Server, "Your agent on the server", "An AIAgent from Microsoft Agent Framework, on Azure AI Foundry or any IChatClient, with its tools and approvals."),
                    Step(2, SiteIcons.Stream, "An event stream", "MapAGUIServer serves it over AG-UI: the browser POSTs the conversation, the server streams events back (SSE)."),
                    Step(3, SiteIcons.Browser, "Pawtrace in the browser", "Pawtrace.AgUi turns each event into a ChatUpdate. The ChatSession records the run: steps, tools, approvals, tokens."),
                    Step(4, SiteIcons.Eye, "What you see", "The chat, and beside it the flow: where the agent is, what each tool returned, which guardrail stopped it. Replay it later."))),
            Section(Attr("aria-labelledby", "map-title"), Class("border-y border-border bg-muted/30"),
                Div(Class("mx-auto max-w-5xl px-5 py-14 sm:px-6"),
                    H2(Id("map-title"), Class("text-xl font-semibold tracking-tight"), "How the concepts map"),
                    P(Class("mt-2 max-w-2xl text-sm text-pretty text-muted-foreground"),
                        "Steps land on the flow's nodes by kind and name. The server serves its blueprint at /blueprint, built from the same tools and guardrails, so the names match."),
                    Ul(Attr("data-slot", "how-mapping"), Class("mt-6 grid gap-3 md:grid-cols-2 lg:grid-cols-3"),
                        Spread(Mapping.Select(m => (Content)Li(Class("flex min-w-0 flex-col gap-2 rounded-xl border border-border bg-card p-4 text-card-foreground"),
                            Span(Class("text-xs font-medium tracking-wide text-muted-foreground uppercase"), "Agent Framework"),
                            Span(Class("text-sm font-medium text-pretty"), m.Agent),
                            Div(Class("flex min-w-0 items-start gap-2 border-t border-border pt-2"),
                                new BzIcon { Icon = SiteIcons.ArrowRight, Attributes = [Class("mt-0.5 size-3.5 shrink-0 text-primary")] },
                                Div(Class("flex min-w-0 flex-col gap-0.5"),
                                    Code(Class("font-mono text-xs font-medium break-words text-foreground"), m.Pawtrace),
                                    Span(Class("text-xs text-pretty text-muted-foreground"), m.Note))))).ToArray())))),
            Section(Attr("aria-labelledby", "code-title"), Class("mx-auto max-w-5xl px-5 py-14 sm:px-6"),
                H2(Id("code-title"), Class("text-xl font-semibold tracking-tight"), "The code, in short"),
                P(Class("mt-2 max-w-2xl text-sm text-pretty text-muted-foreground"),
                    "Checked against Agent Framework 1.29 (prerelease) and ",
                    A(Href(Links.AgUi), Attr("target", "_blank"), Attr("rel", "noopener"), Class("text-foreground underline underline-offset-4"), "AG-UI"),
                    " 1.0, with a scripted model; a real model was not tried. The guide lists where Agent Framework's wire output differs from the docs."),
                Div(Class("mt-6 grid min-w-0 gap-6"),
                    Sample("Server: an agent on Microsoft Agent Framework", "how-code-server", ServerCode),
                    Sample("Browser: Pawtrace.AgUi", "how-code-browser", BrowserCode))),
            Section(Attr("aria-labelledby", "views-title"), Attr("data-slot", "how-views"), Class("mx-auto max-w-5xl px-5 pb-14 sm:px-6"),
                Div(Class("flex flex-col gap-4 rounded-xl border border-border bg-card p-5 text-card-foreground sm:flex-row sm:items-center"),
                    Div(Class("flex min-w-0 flex-1 flex-col gap-1"),
                        H2(Id("views-title"), Class("text-base font-medium"), "Views in the chat"),
                        P(Class("text-sm text-pretty text-muted-foreground"),
                            "Give the agent the tools show_chart, show_table, show_stats and show_timeline (PawtraceViewTools). " +
                            "It names a dataset and its columns; Pawtrace checks the call, then draws a chart (WebGL past 2,000 points), a sortable table, " +
                            "figures or a timeline in the reply. A bad call shows an error card, and the same text goes back to the model so it can correct itself. " +
                            "Each call is a tool on the flow.")),
                    Div(Class("flex flex-wrap gap-2"),
                        new BzButton
                        {
                            Variant = ButtonVariant.Outline,
                            RenderAs = new Slot<BlaizioNw.BzRenderProps>(p => A(Href(Links.ViewsGuide), Attr("target", "_blank"), Attr("rel", "noopener"), Attr("id", "read-views-guide"), Splat(p.Attributes, "pointer-coarse:h-11"),
                                new BzIcon { Icon = SiteIcons.Book, Attributes = [Class("size-4")] }, "Views guide")),
                        },
                        new BzButton
                        {
                            RenderAs = new Slot<BlaizioNw.BzRenderProps>(p => Link("/data", Splat(p.Attributes, "pointer-coarse:h-11"), Attr("id", "how-open-data"),
                                "Ask your data", new BzIcon { Icon = SiteIcons.ArrowRight, Attributes = [Class("size-4")] })),
                        }))),
            Section(Attr("aria-labelledby", "usage-title"), Attr("data-slot", "how-usage"), Class("mx-auto max-w-5xl px-5 pb-14 sm:px-6"),
                Div(Class("flex flex-col gap-4 rounded-xl border border-border bg-card p-5 text-card-foreground sm:flex-row sm:items-center"),
                    Div(Class("flex min-w-0 flex-1 flex-col gap-1"),
                        H2(Id("usage-title"), Class("text-base font-medium"), "AI usage"),
                        P(Class("text-sm text-pretty text-muted-foreground"),
                            "PtRunRecorder.Attach(session, store, pricing, agentName) saves every finished run (tokens and cost per model, how it ended, its steps) " +
                            "into a run store: in memory, or your server's behind five endpoints (HttpChatRunStore). PtAiUsage shows tokens, cost, errors and latency " +
                            "over them, by model and agent, against the period before, and opens any run in the waterfall and the flow.")),
                    Div(Class("flex flex-wrap gap-2"),
                        new BzButton
                        {
                            Variant = ButtonVariant.Outline,
                            RenderAs = new Slot<BlaizioNw.BzRenderProps>(p => A(Href(Links.UsageGuide), Attr("target", "_blank"), Attr("rel", "noopener"), Attr("id", "read-usage-guide"), Splat(p.Attributes, "pointer-coarse:h-11"),
                                new BzIcon { Icon = SiteIcons.Book, Attributes = [Class("size-4")] }, "Usage guide")),
                        },
                        new BzButton
                        {
                            RenderAs = new Slot<BlaizioNw.BzRenderProps>(p => Link("/usage", Splat(p.Attributes, "pointer-coarse:h-11"), Attr("id", "how-open-usage"),
                                "AI usage", new BzIcon { Icon = SiteIcons.ArrowRight, Attributes = [Class("size-4")] })),
                        }))),
            Section(Class("mx-auto flex max-w-5xl flex-col gap-6 px-5 pb-20 sm:px-6"),
                Div(Class("flex flex-col gap-3 rounded-xl border border-border bg-card p-5 text-card-foreground sm:flex-row sm:items-center"),
                    Div(Class("flex min-w-0 flex-1 flex-col gap-1"),
                        H2(Class("text-base font-medium"), "The whole guide"),
                        P(Class("text-sm text-pretty text-muted-foreground"),
                            "Using Pawtrace with Microsoft Agent Framework: the server sample, Pawtrace.AgUi's API, the blueprint JSON, the two custom events, every mapping, and what Agent Framework really sends.")),
                    Div(Class("flex flex-wrap gap-2"),
                        new BzButton
                        {
                            Variant = ButtonVariant.Outline,
                            RenderAs = new Slot<BlaizioNw.BzRenderProps>(p => A(Href(Links.Guide), Attr("target", "_blank"), Attr("rel", "noopener"), Attr("id", "read-guide"), Splat(p.Attributes, "pointer-coarse:h-11"),
                                new BzIcon { Icon = SiteIcons.Book, Attributes = [Class("size-4")] }, "Read the guide")),
                        },
                        new BzButton
                        {
                            RenderAs = new Slot<BlaizioNw.BzRenderProps>(p => Link("/flow", Splat(p.Attributes, "pointer-coarse:h-11"), Attr("id", "how-open-demo"),
                                "Open the demo", new BzIcon { Icon = SiteIcons.ArrowRight, Attributes = [Class("size-4")] })),
                        })),
                Div(Class("flex flex-col gap-2 text-sm text-muted-foreground"),
                    H2(Class("text-sm font-medium text-foreground"), "Microsoft's documentation"),
                    Ul(Class("flex flex-col gap-1"),
                        DocLink(Links.AgUiGettingStarted, "AG-UI integration: getting started"),
                        DocLink(Links.ToolApproval, "Tool approval"),
                        DocLink(Links.HumanInTheLoop, "Human in the loop over AG-UI")))));
    }

    private static Node Step(int number, Icon icon, string title, string text) =>
        Li(Class("relative flex flex-col gap-3 rounded-xl border border-border bg-card p-5 text-card-foreground"),
            Div(Class("flex items-center gap-3"),
                Span(Class("flex size-9 shrink-0 items-center justify-center rounded-lg bg-primary/10 text-primary"), new BzIcon { Icon = icon, Attributes = [Class("size-4.5")] }),
                Span(Class("text-xs font-medium tabular-nums text-muted-foreground"), "Step " + number)),
            H3(Class("text-base font-medium"), title),
            P(Class("text-sm text-pretty text-muted-foreground"), text));

    private static Node Sample(string title, string slot, string code) =>
        Div(Attr("data-slot", slot), Class("flex min-w-0 flex-col"),
            new BzCodeBlock
            {
                Size = CodeBlockSize.Sm,
                Attributes = [Class("min-w-0")],
                ChildContent = new Slot(() => new Content[]
                {
                    new BzCodeBlockHeader
                    {
                        ChildContent = new Slot(() => new Content[]
                        {
                            new BzCodeBlockTitle { ChildContent = new Slot(() => title) },
                            new BzCodeBlockActions
                            {
                                ChildContent = new Slot(() => new BzCodeBlockCopyButton { AriaLabel = "Copy the code", Attributes = [Class("pointer-coarse:size-11")] }),
                            },
                        }),
                    },
                    new BzCodeBlockContent { Code = code, Language = "csharp", Attributes = [Class("max-h-[32rem]")] },
                }),
            }.Render());

    private static Node DocLink(string href, string label) =>
        Li(A(Href(href), Attr("target", "_blank"), Attr("rel", "noopener"),
            Class("inline-flex items-center gap-1.5 underline underline-offset-4 hover:text-foreground pointer-coarse:min-h-11"),
            label));
}
