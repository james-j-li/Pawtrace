using BlaizioNw.Ui;
using NetWasm.UI;
using static NetWasm.UI.Html;

namespace Site;

/// <summary>
/// How Pawtrace connects to a real agent: the agent on the server, an AG-UI event stream, Pawtrace in
/// the browser, what you see; how Microsoft Agent Framework's concepts map; a server and a browser
/// sample. The long version is docs/agent-framework.md. Says plainly that the demo is scripted.
/// </summary>
public static class HowItWorksPage
{
    private const string ServerCode = """
        // dotnet add package Microsoft.Agents.AI.Hosting.AGUI.AspNetCore --prerelease
        using Azure.AI.Projects;
        using Azure.Identity;
        using Microsoft.Agents.AI;
        using Microsoft.Agents.AI.Hosting.AGUI.AspNetCore;
        using Microsoft.Extensions.AI;

        var builder = WebApplication.CreateBuilder(args);
        builder.Services.AddAGUIServer();

        AIFunction lookupCustomer = AIFunctionFactory.Create(
            (string accountId) => LookUp(accountId), name: "lookup_customer");
        AIFunction issueRefund = AIFunctionFactory.Create(
            (string orderId, decimal amount) => Refund(orderId, amount), name: "issue_refund");

        // On Azure AI Foundry; the credentials stay on the server.
        AIAgent agent = new AIProjectClient(new Uri("<your-foundry-project-endpoint>"), new DefaultAzureCredential())
            .AsAIAgent(model: "gpt-4o-mini",
                instructions: "You are the support agent of an online shop.",
                tools: [lookupCustomer, new ApprovalRequiredAIFunction(issueRefund)]);

        var app = builder.Build();
        app.MapAGUIServer("/agent", agent); // AG-UI: HTTP POST in, server-sent events out
        app.Run();
        """;

    private const string BrowserCode = """
        // A ChatResponder: the conversation in, ChatUpdates out (full version in the guide).
        static async IAsyncEnumerable<ChatUpdate> Run(HttpClient http, ChatRequest request,
            [EnumeratorCancellation] CancellationToken ct)
        {
            await foreach (var e in PostAgUi(http, "https://your-agent.example/agent", request, ct))
            {
                switch (e.Type)
                {
                    case "TEXT_MESSAGE_CONTENT": yield return e.Delta ?? ""; break;
                    case "TOOL_CALL_START": yield return ChatUpdate.ToolStarted(e.ToolCallId!, e.ToolCallName!); break;
                    case "TOOL_CALL_ARGS": yield return ChatUpdate.ToolArgs(e.ToolCallId!, e.Delta ?? ""); break;
                    case "TOOL_CALL_RESULT": yield return ChatUpdate.ToolEnded(e.ToolCallId!, e.Content); break;
                    case "RUN_ERROR": throw new InvalidOperationException(e.Message);
                    // RUN_FINISHED with an interrupt: an approval. Ask in the chat, then resume:
                    //   yield return ChatUpdate.ApprovalAsked(id, title, toolName);
                    //   var ok = await request.WaitForApprovalAsync(id, ct);
                }
            }
        }

        var session = new ChatSession((request, ct) => Run(http, request, ct));
        """;

    private static readonly (string Agent, string Pawtrace, string Note)[] Mapping =
    [
        ("Agent: model and instructions", "AgentBlueprint", "Name, Model, Instructions"),
        ("Tool (AIFunction)", "AgentTool", "Same name on both sides"),
        ("ApprovalRequiredAIFunction", "AgentTool { RequiresApproval = true }", "The node says \"asks first\""),
        ("Middleware, guardrails", "AgentGuardrail", "Input, Output or Tool stage"),
        ("Streaming text", "ChatUpdate.Text", "TEXT_MESSAGE_CONTENT"),
        ("FunctionCallContent, tool call events", "ChatUpdate.ToolStarted / ToolArgs / ToolEnded", "TOOL_CALL_START, _ARGS, _RESULT"),
        ("ToolApprovalRequestContent", "ChatUpdate.ApprovalAsked + WaitForApprovalAsync", "Answered with CreateResponse(true | false)"),
        ("Usage", "ChatUpdate.Usage", "Tokens per model call"),
        ("Steps, sub-agents, workflows", "ChatUpdate.StepStarted / StepEnded", "Nested by parentId"),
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
                            Span(Class("text-muted-foreground"), " runs entirely in your browser, with no model and no server behind it. A real agent connects as shown below."))))),
            Section(Attr("aria-labelledby", "steps-title"), Class("mx-auto max-w-5xl px-5 py-14 sm:px-6"),
                H2(Id("steps-title"), Class("text-xl font-semibold tracking-tight"), "Four steps, end to end"),
                Ol(Attr("data-slot", "how-steps"), Class("mt-6 grid gap-4 sm:grid-cols-2 lg:grid-cols-4"),
                    Step(1, SiteIcons.Server, "Your agent on the server", "An AIAgent from Microsoft Agent Framework, on Azure AI Foundry or any IChatClient, with its tools and approvals."),
                    Step(2, SiteIcons.Stream, "An event stream", "MapAGUIServer serves it over AG-UI: the browser POSTs the conversation, the server streams events back (SSE)."),
                    Step(3, SiteIcons.Browser, "Pawtrace in the browser", "A ChatResponder turns each event into a ChatUpdate. The ChatSession records the run: steps, tools, approvals, tokens."),
                    Step(4, SiteIcons.Eye, "What you see", "The chat, and beside it the flow: where the agent is, what each tool returned, which guardrail stopped it. Replay it later."))),
            Section(Attr("aria-labelledby", "map-title"), Class("border-y border-border bg-muted/30"),
                Div(Class("mx-auto max-w-5xl px-5 py-14 sm:px-6"),
                    H2(Id("map-title"), Class("text-xl font-semibold tracking-tight"), "How the concepts map"),
                    P(Class("mt-2 max-w-2xl text-sm text-pretty text-muted-foreground"),
                        "Steps land on the flow's nodes by kind and name, so the blueprint uses the same tool and guardrail names as the server."),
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
                    "The Agent Framework packages are prerelease, and the AG-UI event shapes should be checked against the ",
                    A(Href(Links.AgUi), Attr("target", "_blank"), Attr("rel", "noopener"), Class("text-foreground underline underline-offset-4"), "AG-UI spec"),
                    ". The browser code is hand-written today; a ready-made adapter, Pawtrace.AgUi, is on the roadmap."),
                Div(Class("mt-6 grid min-w-0 gap-6"),
                    Sample("Server: an agent on Azure AI Foundry", "how-code-server", ServerCode),
                    Sample("Browser: a ChatResponder that reads AG-UI", "how-code-browser", BrowserCode))),
            Section(Class("mx-auto flex max-w-5xl flex-col gap-6 px-5 pb-20 sm:px-6"),
                Div(Class("flex flex-col gap-3 rounded-xl border border-border bg-card p-5 text-card-foreground sm:flex-row sm:items-center"),
                    Div(Class("flex min-w-0 flex-1 flex-col gap-1"),
                        H2(Class("text-base font-medium"), "The whole guide"),
                        P(Class("text-sm text-pretty text-muted-foreground"),
                            "Using Pawtrace with Microsoft Agent Framework: the diagram, every mapping, the full responder with its source-generated JSON, building the blueprint, other backends.")),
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
