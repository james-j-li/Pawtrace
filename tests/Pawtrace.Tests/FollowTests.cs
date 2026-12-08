using static Pawtrace.Tests.Samples;

namespace Pawtrace.Tests;

public class FollowTests
{
    [Fact]
    public void The_flow_follows_a_live_run_on_a_vertical_layout()
    {
        Assert.True(FlowFollow.ShouldScroll(live: true, vertical: true, "tool:query_orders", At(10), lastManualScroll: null));
        Assert.False(FlowFollow.ShouldScroll(live: false, vertical: true, "tool:query_orders", At(10), null));
        Assert.False(FlowFollow.ShouldScroll(live: true, vertical: false, "tool:query_orders", At(10), null));
        Assert.False(FlowFollow.ShouldScroll(live: true, vertical: true, null, At(10), null));
    }

    [Fact]
    public void A_manual_scroll_pauses_following_for_a_while()
    {
        Assert.False(FlowFollow.ShouldScroll(true, true, "agent", At(10), lastManualScroll: At(8)));
        Assert.True(FlowFollow.ShouldScroll(true, true, "agent", At(10), lastManualScroll: At(10) - FlowFollow.Quiet));
        Assert.True(FlowFollow.ShouldScroll(true, true, "agent", At(10), lastManualScroll: At(9), quiet: TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void The_status_pill_shows_while_live_and_lingers_after_the_end()
    {
        Assert.False(FlowFollow.ShowsStatus(null, At(1)));
        Assert.True(FlowFollow.ShowsStatus(FullRun(ended: false), At(100)));

        var run = FullRun(); // ends at 5.6 s
        Assert.True(FlowFollow.ShowsStatus(run, At(5.6)));
        Assert.True(FlowFollow.ShowsStatus(run, At(5.6) + FlowFollow.Linger - TimeSpan.FromMilliseconds(1)));
        Assert.False(FlowFollow.ShowsStatus(run, At(5.6) + FlowFollow.Linger));
    }

    [Theory]
    [InlineData(150, 250, 0)] // already clear of both edges
    [InlineData(5, 80, -7)] // under the start padding: back to it
    [InlineData(300, 380, 120)] // past the fading end: forward until clear of it
    [InlineData(-200, -120, -212)] // scrolled out to the left
    [InlineData(20, 500, 8)] // wider than the view: its start shows
    public void A_chip_is_brought_clear_of_the_strip_s_edges(double start, double end, double delta) =>
        Assert.Equal(delta, FlowFollow.RevealDelta(0, 300, start, end));

    [Fact]
    public void The_status_tone_names_each_kind_of_status()
    {
        Assert.Equal("blueprint", AgentFlowState.Compute(Support(), null).Tone);
        Assert.Equal("active", AgentFlowState.Compute(Support(), FullRun(), asOf: At(1.9)).Tone);
        Assert.Equal("waiting", AgentFlowState.Compute(Support(), FullRun(), asOf: At(3.8)).Tone);
        Assert.Equal("done", AgentFlowState.Compute(Support(), FullRun()).Tone);
    }
}
