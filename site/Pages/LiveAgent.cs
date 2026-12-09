using BlaizioNw.Ui;
using NetWasm.UI;
using NetWasm.UI.Reactive;
using static NetWasm.UI.Html;

namespace Site;

/// <summary>
/// The demo's two modes and the way between them: the badge that says which agent the page runs
/// ("scripted demo" or "live: localhost:5179") and the "Connect to your agent" form, which reloads
/// /flow with <c>?agent=</c>.
/// </summary>
internal static class LiveAgent
{
    public const string Example = "http://localhost:5179";

    /// <summary>The agent's base address ("localhost:5179" becomes "http://localhost:5179"), or null when it is not one.</summary>
    public static string? Normalize(string text)
    {
        var value = text.Trim();
        if (value.Length == 0)
        {
            return null;
        }

        if (!value.Contains("://", StringComparison.Ordinal))
        {
            value = "http://" + value;
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https") || uri.Host.Length == 0)
        {
            return null;
        }

        // The agent's base: an address that ends with the AG-UI endpoint (/agent) or /blueprint is cut back.
        var path = uri.AbsolutePath.TrimEnd('/');
        foreach (var end in new[] { "/agent", "/blueprint" })
        {
            if (path.EndsWith(end, StringComparison.OrdinalIgnoreCase))
            {
                path = path.Substring(0, path.Length - end.Length);
            }
        }

        return uri.GetLeftPart(UriPartial.Authority) + path;
    }

    /// <summary>The host (and port) to show: "localhost:5179".</summary>
    public static string Host(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Authority : url;

    /// <summary>The mode badge, and Connect (scripted) or Disconnect (live).</summary>
    public static Node Bar(string? live)
    {
        var open = new Signal<bool>(false);
        return Div(Attr("data-slot", "agent-mode-bar"), Class("flex min-w-0 flex-col gap-2"),
            Div(Class("flex min-w-0 flex-wrap items-center gap-2"),
                new BzBadge
                {
                    Variant = live is null ? BadgeVariant.Secondary : BadgeVariant.Success,
                    Attributes = [Attr("data-slot", "agent-mode"), Attr("data-mode", live is null ? "scripted" : "live"), Class("max-w-full")],
                    ChildContent = new Slot(() => live is null
                        ? Text("Scripted demo")
                        : Spread(Span(Class("size-1.5 shrink-0 rounded-full bg-current"), Attr("aria-hidden", "true")), Span(Class("truncate"), "Live: " + Host(live)))),
                },
                live is null
                    ? new BzButton
                    {
                        Variant = ButtonVariant.Outline,
                        Size = ButtonSize.Xs,
                        Attributes = [Attr("data-slot", "agent-connect-toggle"), Attr("aria-expanded", () => open.Value ? "true" : "false"), Class("pointer-coarse:h-11 pointer-coarse:px-3")],
                        OnClick = () => open.Value = !open.Value,
                        ChildContent = new Slot(() => "Connect to your agent"),
                    }
                    : new BzButton
                    {
                        Variant = ButtonVariant.Outline,
                        Size = ButtonSize.Xs,
                        Attributes = [Attr("data-slot", "agent-disconnect"), Class("pointer-coarse:h-11 pointer-coarse:px-3")],
                        OnClick = () => SiteJs.Navigate("flow"),
                        ChildContent = new Slot(() => "Back to the scripted demo"),
                    }),
            When(() => open.Value, () => Form(null, open: true)));
    }

    /// <summary>The address field and Connect: reloads /flow on that agent.</summary>
    public static Node Form(string? current, bool open)
    {
        var address = new Signal<string>(current ?? Example);
        void Go() => SiteJs.Navigate("flow?agent=" + Uri.EscapeDataString(address.Peek().Trim()));
        return Div(Attr("data-slot", "agent-connect"), Class("flex min-w-0 flex-col gap-1.5 rounded-lg border border-border bg-card p-3"),
            Label(Attr("for", "agent-url"), Class("text-xs font-medium"), "Your agent's address"),
            Div(Class("flex min-w-0 gap-2"),
                new BzInputText
                {
                    Value = address,
                    Type = "url",
                    Placeholder = Example,
                    OnKeyDown = e =>
                    {
                        if (e.Key == "Enter")
                        {
                            Go();
                        }
                    },
                    Attributes = [Id("agent-url"), Attr("autocomplete", "off"), Attr("spellcheck", "false"), Class("h-9 min-w-0 flex-1 font-mono text-xs pointer-coarse:h-11")],
                },
                new BzButton
                {
                    Attributes = [Attr("data-slot", "agent-connect-go"), Class("shrink-0 pointer-coarse:h-11")],
                    OnClick = Go,
                    ChildContent = new Slot(() => "Connect"),
                }),
            P(Class("text-xs text-pretty text-muted-foreground"),
                "An agent that speaks AG-UI and serves its blueprint at /blueprint, such as the server sample: ",
                Code(Class("font-mono break-words"), "dotnet run --project samples/Pawtrace.Sample.Server"), "."));
    }
}
