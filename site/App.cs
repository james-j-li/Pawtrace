using BlaizioNw;
using NetWasm.UI;
using static NetWasm.UI.Html;

namespace Site;

/// <summary>The site: the header on every page, then the routed page.</summary>
public sealed class App : Component
{
    protected override Node Build()
    {
        ThemeService.Current.Follow();
        return Div(Class("flex min-h-dvh flex-col"),
            new SiteHeader(),
            Routes(
                NotFoundPage.Build,
                Route("/", LandingPage.Build),
                Route("/flow", FlowPage.Build),
                Route("/data", DataPage.Build),
                Route("/usage", UsagePage.Build),
                Route("/how-it-works", HowItWorksPage.Build)));
    }
}
