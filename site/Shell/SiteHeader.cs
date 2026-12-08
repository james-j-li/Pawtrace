using BlaizioNw.Ui;
using NetWasm.UI;
using NetWasm.UI.Routing;
using static NetWasm.UI.Html;

namespace Site;

/// <summary>The sticky top bar: the mark, the pages, the colour preset (Nova / Nova Calm) and light or dark.</summary>
public sealed class SiteHeader : Component
{
    protected override Node Build() =>
        Header(Class("sticky top-0 z-40 border-b border-border bg-background/85 backdrop-blur"),
            Div(Class("mx-auto flex h-14 max-w-screen-2xl items-center gap-2 px-3 sm:gap-3 sm:px-6"),
                Logo(),
                Nav(Class("ms-1 flex items-center gap-1 text-sm whitespace-nowrap sm:ms-4"), Attr("aria-label", "Main"),
                    NavItem("/flow", "Demo")),
                Div(Class("ms-auto flex items-center gap-1.5 sm:gap-2"),
                    new BzPresetSwitcher
                    {
                        Presets = [new Segment(ThemePresets.Nova, "Nova"), new Segment(ThemePresets.Calm, "Nova Calm")],
                        Attributes = [Id("preset")],
                    },
                    A(Href(Links.Repository), Attr("target", "_blank"), Attr("rel", "noopener"), Attr("aria-label", "Pawtrace on GitHub"),
                        Class("hidden size-9 items-center justify-center rounded-md text-muted-foreground transition-colors hover:bg-accent hover:text-foreground sm:inline-flex"),
                        new BzIcon { Icon = SiteIcons.Github, Attributes = [Class("size-5")] }),
                    new BzThemeToggle { Attributes = [Id("theme")] })));

    public static Node Logo() =>
        Link("/", Class("flex items-center gap-2 font-semibold tracking-tight"), Attr("aria-label", "Pawtrace home"),
            Span(Class("flex size-7 items-center justify-center rounded-lg bg-primary text-primary-foreground"), Attr("aria-hidden", "true"),
                new BzIcon { Icon = SiteIcons.Paw, Attributes = [Class("size-4.5")] }),
            Span(Class("hidden min-[400px]:inline"), "Pawtrace"));

    private static Node NavItem(string href, string label) =>
        Link(href, Class(() => "rounded-md px-2.5 py-1.5 transition-colors hover:text-foreground " +
                (Router.Current is { } r && r.IsActive(href) ? "text-foreground" : "text-muted-foreground")),
            label);
}
