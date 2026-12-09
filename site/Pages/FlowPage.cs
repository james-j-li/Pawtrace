using BlaizioNw.Ui;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using Pawtrace;
using Pawtrace.AgUi;
using Pawtrace.Demos;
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
/// that agent serves at <c>/blueprint</c>. The scripted demo itself is <see cref="SupportAgentDemo"/>
/// (samples/Pawtrace.Demos).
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
            return Page(SupportAgentDemo.Render(Options(() => LiveAgent.Bar(null))));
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
            When(() => state.Value == Live.Ready, () => LiveWorkspace(blueprint!, http, url!)));
    }

    // How the site places a demo: the page is the demo, its guide is /how-it-works, and switching panes
    // resets a scroll the iPhone's keyboard can leave behind.
    internal static DemoOptions Options(Func<Node>? toolbar) => new()
    {
        HowItWorksHref = "/how-it-works",
        Fast = SiteJs.Query("fast") == "1",
        OnPaneChange = _ => SiteJs.ResetScroll(),
        Toolbar = toolbar,
    };

    // The chat and the debugger on the agent at url, with the support demo's prompts.
    private static Node LiveWorkspace(AgentBlueprint blueprint, HttpClient http, string url)
    {
        var data = new HttpChatDataSource(http, url + "/datasets");
        var options = Options(null);
        var setup = SupportAgentDemo.Setup(options) with
        {
            DataSource = data,
            Mode = "live: " + LiveAgent.Host(url),
            EmptyText = $"The agent at {LiveAgent.Host(url)}, over AG-UI. Pick a question, then follow it under Flow.",
            Intro = () => Spread(
                LiveAgent.Bar(url),
                P(Attr("data-slot", "demo-note"), Class("text-xs text-pretty text-muted-foreground"),
                    $"Connected over AG-UI to {url}/agent; the flow is drawn from {url}/blueprint. ",
                    DemoWorkspace.HowItWorks(options.HowItWorksHref, "How it connects to your agent"))),
        };
        return DemoWorkspace.Render(
            blueprint,
            AgUiResponder.Create(http, url + "/agent", new AgUiOptions
            {
                Blueprint = blueprint,
                ViewTools = PawtraceViewTools.Default,
                DataSource = data,
            }),
            setup,
            options);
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
