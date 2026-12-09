// One call registers Pawtrace's views on a BlaizioNw ChatViews registry, so a BzChat draws the views a
// reply carries (ChatUpdate.View("chart", spec, title)) with BlaizioNw's chart and grid.
using System;
using BlaizioNw.Ui;
using Pawtrace.Data;

namespace Pawtrace.Views;

/// <summary>How Pawtrace's views look and behave. All optional.</summary>
public sealed class PawtraceViewOptions
{
    /// <summary>
    /// From this many points (rows times series) a chart is drawn by BzPlot (WebGL, level of detail, zoom)
    /// rather than the SVG chart. 2,000 by default.
    /// </summary>
    public int PlotThreshold { get; set; } = 2_000;

    /// <summary>The most rows "Copy data" puts on the clipboard (a note says when there were more). 10,000 by default.</summary>
    public int CopyMaxRows { get; set; } = 10_000;

    /// <summary>Below this viewport width (CSS pixels) Expand opens a bottom sheet rather than a dialog. 640 by default.</summary>
    public double SheetBelow { get; set; } = 640;

    public string ExpandLabel { get; set; } = "Expand";

    public string CopyLabel { get; set; } = "Copy data";

    public string CopiedLabel { get; set; } = "Copied";

    public string LoadingLabel { get; set; } = "Loading data";
}

/// <summary>Registers Pawtrace's views (chart, table, stats, timeline and the error card) on a <see cref="ChatViews"/>.</summary>
public static class PawtraceViews
{
    /// <summary>
    /// Registers the renderers for <see cref="ViewKinds.Chart"/>, <see cref="ViewKinds.Table"/>,
    /// <see cref="ViewKinds.Stats"/>, <see cref="ViewKinds.Timeline"/> and <see cref="ViewKinds.Error"/>
    /// on <paramref name="views"/> (give the same registry to <c>BzChat.Views</c>). Dataset ids in specs
    /// are resolved from <paramref name="source"/>. Returns <paramref name="views"/>.
    /// </summary>
    public static ChatViews Register(ChatViews views, IChatDataSource? source, PawtraceViewOptions? options = null)
    {
        if (views is null)
        {
            throw new ArgumentNullException(nameof(views));
        }

        var o = options ?? new PawtraceViewOptions();
        views.Register<ChartSpec>(ViewKinds.Chart, spec => new PtChatView { Spec = spec, Source = source, Options = o }.Render());
        views.Register<TableSpec>(ViewKinds.Table, spec => new PtChatView { Spec = spec, Source = source, Options = o }.Render());
        views.Register<StatSpec>(ViewKinds.Stats, spec => new PtChatView { Spec = spec, Source = source, Options = o }.Render());
        views.Register<TimelineSpec>(ViewKinds.Timeline, spec => new PtChatView { Spec = spec, Source = source, Options = o }.Render());
        views.Register<ViewErrorSpec>(ViewKinds.Error, spec => new PtChatView { Spec = spec, Source = source, Options = o }.Render());
        return views;
    }
}
