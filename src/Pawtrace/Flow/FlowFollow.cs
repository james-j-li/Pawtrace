// The small rules the views follow on a phone, kept apart from rendering so they can be tested: when
// the flow scrolls to the node the agent is in, when the workspace's status pill shows, and how far a
// scroller moves to bring an item (a step chip) into view.
using System;

namespace Pawtrace;

/// <summary>Rules for following a live run on a small screen.</summary>
public static class FlowFollow
{
    /// <summary>How long a manual scroll stops the flow from following the active node.</summary>
    public static readonly TimeSpan Quiet = TimeSpan.FromSeconds(4);

    /// <summary>How long the status pill stays after a run ends.</summary>
    public static readonly TimeSpan Linger = TimeSpan.FromSeconds(12);

    /// <summary>
    /// The flow scrolls <paramref name="activeNode"/> into view: the run is live, the layout runs top to
    /// bottom, there is a node to show, and the person has not scrolled in the last <paramref name="quiet"/>
    /// (<see cref="Quiet"/> by default).
    /// </summary>
    public static bool ShouldScroll(bool live, bool vertical, string? activeNode, DateTimeOffset now, DateTimeOffset? lastManualScroll, TimeSpan? quiet = null) =>
        live && vertical && activeNode is { Length: > 0 } &&
        (lastManualScroll is not { } last || now - last >= (quiet ?? Quiet));

    /// <summary>
    /// The workspace's status pill shows: while the run is live, and for <paramref name="linger"/>
    /// (<see cref="Linger"/> by default) after it ended.
    /// </summary>
    public static bool ShowsStatus(FlowRun? run, DateTimeOffset now, TimeSpan? linger = null) => run switch
    {
        null => false,
        { EndedAt: null } => true,
        { EndedAt: { } end } => now - end < (linger ?? Linger),
    };

    /// <summary>
    /// How far to scroll a horizontal scroller (visible from <paramref name="viewStart"/> to
    /// <paramref name="viewEnd"/>) so that an item from <paramref name="itemStart"/> to
    /// <paramref name="itemEnd"/> shows whole, clear of <paramref name="startPad"/> at the start and of
    /// <paramref name="endPad"/> (a fading edge) at the end. 0 when it already does; an item wider than
    /// the view is aligned to its start.
    /// </summary>
    public static double RevealDelta(double viewStart, double viewEnd, double itemStart, double itemEnd, double startPad = 12, double endPad = 40)
    {
        var start = viewStart + startPad;
        var end = viewEnd - endPad;
        if (itemStart < start || itemEnd - itemStart > end - start)
        {
            return Math.Round(itemStart - start);
        }

        return itemEnd > end ? Math.Round(itemEnd - end) : 0;
    }
}
