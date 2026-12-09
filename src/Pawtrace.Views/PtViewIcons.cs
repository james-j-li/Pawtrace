using BlaizioNw.Ui;

namespace Pawtrace.Views;

/// <summary>The glyphs of the view cards (Tabler Icons, MIT, outline). Replace any to restyle.</summary>
public static class PtViewIcons
{
    public static Icon Chart { get; set; } = new("""<path d="M4 19l16 0" /><path d="M4 15l4 -6l4 2l4 -5l4 4" />""", IconKind.Outline);

    public static Icon BarChart { get; set; } = new("""<path d="M3 13a1 1 0 0 1 1 -1h4a1 1 0 0 1 1 1v6a1 1 0 0 1 -1 1h-4a1 1 0 0 1 -1 -1z" /><path d="M15 9a1 1 0 0 1 1 -1h4a1 1 0 0 1 1 1v10a1 1 0 0 1 -1 1h-4a1 1 0 0 1 -1 -1z" /><path d="M9 5a1 1 0 0 1 1 -1h4a1 1 0 0 1 1 1v14a1 1 0 0 1 -1 1h-4a1 1 0 0 1 -1 -1z" /><path d="M4 20h14" />""", IconKind.Outline);

    public static Icon Scatter { get; set; } = new("""<path d="M3 3v18h18" /><path d="M8 15.015v.015" /><path d="M16 16.015v.015" /><path d="M8 7.03v.015" /><path d="M12 11.03v.015" /><path d="M19 11.03v.015" />""", IconKind.Outline);

    public static Icon Table { get; set; } = new("""<path d="M3 5a2 2 0 0 1 2 -2h14a2 2 0 0 1 2 2v14a2 2 0 0 1 -2 2h-14a2 2 0 0 1 -2 -2v-14z" /><path d="M3 10h18" /><path d="M10 3v18" />""", IconKind.Outline);

    public static Icon Stats { get; set; } = new("""<path d="M3 12h4l3 8l4 -16l3 8h4" />""", IconKind.Outline);

    public static Icon Timeline { get; set; } = new("""<path d="M4 16l6 -7l5 5l5 -6" /><path d="M15 14m-1 0a1 1 0 1 0 2 0a1 1 0 1 0 -2 0" /><path d="M10 9m-1 0a1 1 0 1 0 2 0a1 1 0 1 0 -2 0" /><path d="M4 16m-1 0a1 1 0 1 0 2 0a1 1 0 1 0 -2 0" /><path d="M20 8m-1 0a1 1 0 1 0 2 0a1 1 0 1 0 -2 0" />""", IconKind.Outline);

    public static Icon TrendUp { get; set; } = new("""<path d="M3 17l6 -6l4 4l8 -8" /><path d="M14 7l7 0l0 7" />""", IconKind.Outline);

    public static Icon TrendDown { get; set; } = new("""<path d="M3 7l6 6l4 -4l8 8" /><path d="M21 10l0 7l-7 0" />""", IconKind.Outline);

    public static Icon Maximize { get; set; } = new("""<path d="M16 4l4 0l0 4" /><path d="M14 10l6 -6" /><path d="M8 20l-4 0l0 -4" /><path d="M4 20l6 -6" /><path d="M16 20l4 0l0 -4" /><path d="M14 14l6 6" /><path d="M8 4l-4 0l0 4" /><path d="M4 4l6 6" />""", IconKind.Outline);
}
