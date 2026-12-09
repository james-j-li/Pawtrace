// A stats view: up to four figures in a row, two by two where the card is narrow (a phone, a narrow
// chat pane). A change shows an arrow and its sign as well as its colour.
using System;
using System.Globalization;
using System.Linq;
using BlaizioNw.Ui;
using NetWasm.UI;
using Pawtrace.Data;
using static NetWasm.UI.Html;

namespace Pawtrace.Views;

internal static class PtStatsBody
{
    public static Node Build(StatSpec spec, bool expanded)
    {
        var columns = spec.Stats.Count switch
        {
            1 => "grid-cols-1",
            2 => "grid-cols-2",
            3 => "grid-cols-2 @md/view:grid-cols-3 [&>:nth-child(3)]:col-span-2 @md/view:[&>:nth-child(3)]:col-span-1",
            _ => "grid-cols-2 @xl/view:grid-cols-4",
        };
        return Div(
            Attr("data-slot", "pt-stats"),
            Class("grid min-w-0 " + columns + (expanded ? " gap-3 p-4 sm:p-6" : " gap-2 p-3")),
            Spread(spec.Stats.Select(s => (Content)Tile(s, expanded)).ToArray()));
    }

    internal static Node Tile(StatItem s, bool expanded)
    {
        var tone = ToneOf(s);
        var (prefix, suffix) = UnitParts(s.Unit);
        return Div(
            Attr("data-slot", "pt-stat"),
            Attr("data-tone", ViewEnumConverter<ViewTone>.Name(tone)),
            Class("flex min-w-0 flex-col gap-1 rounded-lg border border-border/70 bg-muted/40 px-3 py-2.5"),
            Span(Attr("data-slot", "pt-stat-label"), Class("truncate text-xs font-medium text-muted-foreground"), s.Label),
            Div(Class("flex min-w-0 items-baseline gap-1"),
                Span(Attr("data-slot", "pt-stat-value"), Class("truncate font-semibold tracking-tight tabular-nums " + (expanded ? "text-3xl" : "text-2xl")),
                    prefix + Value(s)),
                suffix is null ? Spread() : Span(Class("shrink-0 text-sm text-muted-foreground"), suffix)),
            s.Delta is { } delta
                ? Div(Class("flex min-w-0 flex-wrap items-center gap-x-1.5 gap-y-0.5 text-xs"),
                    Span(Attr("data-slot", "pt-stat-delta"), Class("inline-flex shrink-0 items-center gap-0.5 rounded-md px-1.5 py-0.5 font-medium tabular-nums " + ToneClasses(tone)),
                        delta != 0 ? new BzIcon { Icon = delta > 0 ? PtViewIcons.TrendUp : PtViewIcons.TrendDown, Attributes = [Class("size-3.5")] }.Render() : Spread(),
                        (delta > 0 ? "+" : delta < 0 ? "−" : "") + Math.Abs(delta).ToString("P1", CultureInfo.InvariantCulture).Replace(" ", "")),
                    s.DeltaLabel is { Length: > 0 } against ? Span(Class("truncate text-muted-foreground"), against) : Spread())
                : s.DeltaLabel is { Length: > 0 } note
                    // No change, only a note: a dot in the tone's colour when it has one.
                    ? Div(Attr("data-slot", "pt-stat-note"), Class("flex min-w-0 items-center gap-1.5 text-xs text-muted-foreground"),
                        tone != ViewTone.Neutral ? Span(Attr("aria-hidden", "true"), Class("size-1.5 shrink-0 rounded-full " + DotClass(tone))) : Spread(),
                        Span(Class("truncate"), note))
                    : Spread());
    }

    internal static string Value(StatItem s) =>
        s.Format is { Length: > 0 } format ? ChatValues.Number(s.Value, format)
        : Math.Abs(s.Value) >= 10_000 ? ChatValues.Compact(s.Value)
        : ChatValues.Number(s.Value);

    // A currency symbol goes before the number; other units after it.
    internal static (string Prefix, string? Suffix) UnitParts(string? unit) =>
        unit is null ? ("", null)
        : unit.Length == 1 && "$€£¥₹".IndexOf(unit[0]) >= 0 ? (unit, null)
        : ("", unit);

    internal static ViewTone ToneOf(StatItem s) =>
        s.Tone ?? (s.Delta is { } d ? d > 0 ? ViewTone.Positive : d < 0 ? ViewTone.Negative : ViewTone.Neutral : ViewTone.Neutral);

    private static string DotClass(ViewTone tone) => tone switch
    {
        ViewTone.Positive => "bg-success",
        ViewTone.Negative => "bg-destructive",
        ViewTone.Warning => "bg-warning",
        _ => "bg-info",
    };

    internal static string ToneClasses(ViewTone tone) => tone switch
    {
        ViewTone.Positive => "bg-success/10 text-success",
        ViewTone.Negative => "bg-destructive/10 text-destructive",
        ViewTone.Warning => "bg-warning/15 text-warning",
        ViewTone.Info => "bg-info/10 text-info",
        _ => "bg-muted text-muted-foreground",
    };
}
