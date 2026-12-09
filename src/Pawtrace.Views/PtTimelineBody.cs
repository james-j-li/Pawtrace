// A timeline view: dated items in date order, top to bottom, on a line. A tone shows as the dot's icon as
// well as its colour.
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BlaizioNw.Ui;
using NetWasm.UI;
using Pawtrace.Data;
using static NetWasm.UI.Html;

namespace Pawtrace.Views;

internal static class PtTimelineBody
{
    public static Node Build(TimelineSpec spec, bool expanded)
    {
        var items = Sorted(spec);
        return Ol(
            Attr("data-slot", "pt-timeline"),
            Class("flex min-w-0 flex-col " + (expanded ? "overflow-y-auto overscroll-contain p-4 sm:p-6" : "max-h-96 overflow-y-auto overscroll-contain px-3 py-3")),
            Spread(items.Select((item, i) => (Content)Item(item, i == items.Count - 1)).ToArray()));
    }

    internal static List<TimelineItem> Sorted(TimelineSpec spec) =>
        spec.Items.Select((item, i) => (item, i, ms: ChatValues.TryParseDate(item.Date, out var ms) ? ms : double.MaxValue))
            .OrderBy(t => t.ms).ThenBy(t => t.i).Select(t => t.item).ToList();

    internal static string Range(TimelineSpec spec)
    {
        var dates = spec.Items.Select(i => ChatValues.TryParseDate(i.Date, out var ms) ? ms : double.NaN).Where(d => !double.IsNaN(d)).ToList();
        var count = spec.Items.Count == 1 ? "1 event" : spec.Items.Count.ToString(CultureInfo.InvariantCulture) + " events";
        if (dates.Count == 0)
        {
            return count;
        }

        var (first, last) = (dates.Min(), dates.Max());
        return count + " · " + (first == last ? ChatValues.Date(first, "MMM d, yyyy") : ChatValues.Date(first, "MMM d") + " – " + ChatValues.Date(last, "MMM d, yyyy"));
    }

    private static Node Item(TimelineItem item, bool last)
    {
        var tone = item.Tone ?? ViewTone.Neutral;
        var timed = ChatValues.TryParseDate(item.Date, out var ms) && ms % 86_400_000d != 0;
        return Li(
            Attr("data-slot", "pt-timeline-item"),
            Attr("data-tone", ViewEnumConverter<ViewTone>.Name(tone)),
            Class("relative grid min-w-0 grid-cols-[1.5rem_minmax(0,1fr)] gap-x-3 " + (last ? "" : "pb-4")),
            last ? Spread() : Span(Class("absolute start-[0.6875rem] top-7 bottom-0.5 w-px bg-border"), Attr("aria-hidden", "true")),
            Span(Class("relative mt-0.5 flex size-6 items-center justify-center rounded-full " + PtStatsBody.ToneClasses(tone == ViewTone.Neutral ? ViewTone.Info : tone)
                    .Replace("bg-info/10 text-info", tone == ViewTone.Neutral ? "bg-primary/10 text-primary" : "bg-info/10 text-info")),
                Attr("aria-hidden", "true"),
                new BzIcon { Icon = IconOf(tone), Attributes = [Class(tone == ViewTone.Neutral ? "size-2.5" : "size-3.5")] }),
            Div(Class("flex min-w-0 flex-col gap-0.5"),
                Span(Attr("data-slot", "pt-timeline-date"), Class("text-xs text-muted-foreground tabular-nums"),
                    double.IsNaN(ms) ? item.Date : ChatValues.Date(ms, timed ? "MMM d, yyyy · HH:mm" : "MMM d, yyyy")),
                Span(Attr("data-slot", "pt-timeline-title"), Class("text-sm font-medium text-pretty break-words"), item.Title),
                item.Detail is { Length: > 0 } detail ? P(Class("text-xs text-pretty break-words text-muted-foreground"), detail) : Spread(),
                tone == ViewTone.Neutral ? Spread() : Span(Class("sr-only"), "(" + ViewEnumConverter<ViewTone>.Name(tone) + ")")));
    }

    private static Icon IconOf(ViewTone tone) => tone switch
    {
        ViewTone.Positive => BzGlyphs.CircleCheck,
        ViewTone.Negative => BzGlyphs.AlertCircle,
        ViewTone.Warning => BzGlyphs.AlertTriangle,
        ViewTone.Info => BzGlyphs.InfoCircle,
        _ => BzGlyphs.Circle,
    };
}
