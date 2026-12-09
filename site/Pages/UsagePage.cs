using NetWasm.UI;
using Pawtrace.Demos;
using static NetWasm.UI.Html;

namespace Site;

/// <summary>
/// "AI usage": the usage dashboard over 100,000 runs made in the browser, with the runs made in /flow
/// and /data during the visit on top. The page scrolls; the dashboard is <see cref="AiUsageDemo"/>
/// (samples/Pawtrace.Demos).
/// </summary>
public static class UsagePage
{
    public static Node Build()
    {
        SiteJs.SetTitle("AI usage - Pawtrace");
        // The overlay-tap guard (a tap that closes the run sheet must not reach what lies under it).
        SiteJs.GuardKeyboardScroll();
        return Main(Id("main"), Attr("data-page", "usage"),
            Class("mx-auto w-full max-w-screen-2xl min-w-0 flex-1 px-3 pt-5 pb-16 sm:px-6 sm:pt-8"),
            AiUsageDemo.Render(new DemoOptions { HowItWorksHref = "/how-it-works" }));
    }
}
