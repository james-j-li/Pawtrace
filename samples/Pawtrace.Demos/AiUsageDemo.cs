// The AI usage demo, ready to place: the dashboard (Pawtrace.Views' PtAiUsage) over a quarter of made-up
// runs (UsageData), made in the browser on first show, with the runs of the other demos of the session
// on top. A run opens in the inspector, beside its agent's flow.
using System.Globalization;
using NetWasm.UI;
using Pawtrace.Usage;
using Pawtrace.Views;
using static NetWasm.UI.Html;

namespace Pawtrace.Demos;

/// <summary>
/// The "AI usage" demo: tokens, cost, errors and latency over 100,000 runs made in the browser, with a
/// cost spike and an error burst to find, and every run one press from its waterfall.
/// </summary>
public static class AiUsageDemo
{
    /// <summary>
    /// The demo's screen. It grows with its content (the page scrolls); with
    /// <see cref="DemoOptions.FullHeight"/> its heading is the page's <c>h1</c>.
    /// </summary>
    public static Node Render(DemoOptions? options = null)
    {
        options ??= new DemoOptions();
        _ = UsageData.EnsureAsync();
        return new PtAiUsage
        {
            Store = UsageData.Store,
            Pricing = UsageData.Pricing,
            Blueprints = Blueprint,
            Title = "AI usage",
            PageHeading = options.FullHeight,
            Pending = new Prop<bool>(() => UsageData.Milliseconds.Value is null),
            PendingText = new Prop<string?>(() => "Making the demo's runs in your browser: " +
                UsageData.Made.Value.ToString("N0", CultureInfo.InvariantCulture) + " of " + UsageData.RunCount.ToString("N0", CultureInfo.InvariantCulture) + "…"),
            Note = new Slot(() => Note(options)),
            Attributes = [Attr("id", "ai-usage")],
        }.Render();
    }

    /// <summary>The agents of the demos, by name, for the flow beside a run.</summary>
    public static AgentBlueprint? Blueprint(string? agent) =>
        agent == SupportAgent.Blueprint.Name ? SupportAgent.Blueprint
        : agent == DataAnalyst.Blueprint.Name ? DataAnalyst.Blueprint
        : null;

    // Under the heading: where the runs come from, how long they took to make, and the guide.
    private static Node Note(DemoOptions options) => Span(Attr("data-slot", "demo-note"), Class("text-pretty"),
        Text(() => UsageData.Milliseconds.Value is { } ms
            ? "Demo data: " + UsageData.RunCount.ToString("N0", CultureInfo.InvariantCulture) + " runs made in your browser in " + ms.ToString("N0", CultureInfo.InvariantCulture) + " ms, plus the runs you make in the other demos. "
            : "Demo data, made in your browser. "),
        DemoWorkspace.HowItWorks(options.HowItWorksHref, "How it works"));
}
