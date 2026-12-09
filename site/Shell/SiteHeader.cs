using BlaizioNw.Ui;
using NetWasm.UI;
using NetWasm.UI.Routing;
using static NetWasm.UI.Html;

namespace Site;

/// <summary>
/// The sticky top bar: the mark, the pages (demo, data, usage, guide), the colour preset (Nova / Nova Calm, labelled "Calm" so the bar fits a phone) and light or dark. Its
/// height is --site-header (site.css), compact on a short screen; on a touch screen every control is at
/// least 40px square. Below 400px the gaps and paddings shrink so the four pages fit 360px.
/// </summary>
public sealed class SiteHeader : Component
{
    protected override Node Build() =>
        // Its border is inside --site-header (border-box), so a page that fills the rest of the screen
        // (the demo) adds up to the screen exactly.
        Header(Class("sticky top-0 z-40 h-(--site-header) border-b border-border bg-background/85 backdrop-blur"),
            Div(Class("mx-auto flex h-full max-w-screen-2xl items-center gap-0.5 px-2 min-[400px]:gap-2 min-[400px]:px-3 sm:gap-3 sm:px-6"),
                Logo(),
                Nav(Class("ms-0 flex min-w-0 items-center text-sm whitespace-nowrap min-[400px]:gap-0.5 sm:ms-4 sm:gap-1"), Attr("aria-label", "Main"),
                    NavItem("/flow", "Demo", "Demo"),
                    NavItem("/data", "Ask your data", "Data"),
                    NavItem("/usage", "AI usage", "Usage"),
                    NavItem("/how-it-works", "How it works", "Guide")),
                Div(Class("ms-auto flex items-center gap-0.5 min-[400px]:gap-1.5 sm:gap-2"),
                    new BzPresetSwitcher
                    {
                        Presets = [new Segment(ThemePresets.Nova, "Nova"), new Segment(ThemePresets.Calm, "Calm")],
                        Attributes = [Id("preset"), Class("pointer-coarse:h-11 pointer-coarse:*:h-10 pointer-coarse:*:min-w-10 max-[399px]:*:px-1.5")],
                    },
                    A(Href(Links.Repository), Attr("target", "_blank"), Attr("rel", "noopener"), Attr("aria-label", "Pawtrace on GitHub"),
                        Class("hidden size-9 items-center justify-center rounded-md text-muted-foreground transition-colors hover:bg-accent hover:text-foreground sm:inline-flex pointer-coarse:size-10"),
                        new BzIcon { Icon = SiteIcons.Github, Attributes = [Class("size-5")] }),
                    new BzThemeToggle { Attributes = [Id("theme"), Class("pointer-coarse:size-10")] })));

    public static Node Logo() =>
        Link("/", Class("flex items-center gap-2 font-semibold tracking-tight pointer-coarse:min-h-10 pointer-coarse:min-w-10 pointer-coarse:justify-center"), Attr("aria-label", "Pawtrace home"),
            Span(Class("flex size-7 items-center justify-center rounded-lg bg-primary text-primary-foreground"), Attr("aria-hidden", "true"),
                new BzIcon { Icon = SiteIcons.Paw, Attributes = [Class("size-4.5")] }),
            Span(Class("hidden min-[400px]:inline"), "Pawtrace"));

    // Below md the shorter label, so the bar fits 360px (and a 640px tablet with the GitHub link).
    private static Node NavItem(string href, string label, string shortLabel) =>
        Link(href, Attr("data-nav", href.TrimStart('/')), Class(() => "inline-flex items-center justify-center rounded-md px-1 py-1.5 transition-colors hover:text-foreground min-[400px]:px-1.5 sm:px-2.5 pointer-coarse:min-h-11 pointer-coarse:min-w-10 min-[400px]:pointer-coarse:min-w-11 " +
                (Router.Current is { } r && r.IsActive(href) ? "text-foreground" : "text-muted-foreground")),
            Attr("aria-current", () => Router.Current is { } r && r.IsActive(href) ? "page" : null),
            label == shortLabel ? Text(label) : Spread(Span(Class("md:hidden"), shortLabel), Span(Class("hidden md:inline"), label)));
}
