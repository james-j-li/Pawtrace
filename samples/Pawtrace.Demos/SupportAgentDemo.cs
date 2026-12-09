// The support agent's demo, ready to place: the scripted agent (SupportAgent) in the shared workspace,
// with its three scenarios as quick prompts and a note over the flow.
using NetWasm.UI;
using static NetWasm.UI.Html;

namespace Pawtrace.Demos;

/// <summary>
/// The agent flow demo: a scripted support agent's chat beside the agent debugger (the live flow view,
/// the waterfall, replay, an approval, guardrails). Runs entirely in the browser, no model behind it.
/// </summary>
public static class SupportAgentDemo
{
    /// <summary>The demo's screen; place it in a box with a definite height.</summary>
    public static Node Render(DemoOptions? options = null)
    {
        options ??= new DemoOptions();
        return DemoWorkspace.Render(SupportAgent.Blueprint, SupportAgent.Responder(options.Fast), Setup(options), options);
    }

    /// <summary>
    /// What the demo puts around the workspace: its prompts, its scenarios and its note. A page that runs
    /// the same prompts against another agent (Pawtrace's live mode) starts from it.
    /// </summary>
    public static DemoSetup Setup(DemoOptions options) => new(
        "Ask the support agent",
        SupportAgent.Suggestions,
        SupportAgent.Scenarios,
        "A scripted agent, no model behind it. Pick a question, then follow it under Flow: guardrails, the model, tools, a hand-off and an approval.")
    {
        Intro = () => Spread(
            options.Toolbar is { } toolbar ? toolbar() : Spread(),
            P(Attr("data-slot", "demo-note"), Class("text-xs text-pretty text-muted-foreground"),
                "This demo is scripted and runs entirely in your browser, with no model behind it. ",
                DemoWorkspace.HowItWorks(options.HowItWorksHref, "How it connects to your agent"))),
    };
}
