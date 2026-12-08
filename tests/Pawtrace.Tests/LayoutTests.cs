using static Pawtrace.Tests.Samples;

namespace Pawtrace.Tests;

public class LayoutTests
{
    public static TheoryData<double> Widths => new() { 320, 390, 640, 760, 900, 1100, 1400 };

    [Theory]
    [MemberData(nameof(Widths))]
    public void Nodes_do_not_overlap_and_fit_the_width(double width)
    {
        var layout = FlowLayout.Compute(Support(), width, withApproval: true, withOther: true);

        foreach (var a in layout.Nodes)
        {
            Assert.True(a.Box.X >= 0 && a.Box.Right <= width, $"{a.Id} leaves the canvas at {width}px: {a.Box}");
            Assert.True(a.Box.Y >= 0 && a.Box.Bottom <= layout.Height, $"{a.Id} below the canvas: {a.Box}");
            foreach (var b in layout.Nodes)
            {
                Assert.True(ReferenceEquals(a, b) || !a.Box.Overlaps(b.Box), $"{a.Id} overlaps {b.Id} at {width}px");
            }
        }

        foreach (var group in layout.Groups)
        {
            Assert.True(group.Box.X >= 0 && group.Box.Right <= width, $"{group.Id} leaves the canvas");
        }
    }

    [Theory]
    [MemberData(nameof(Widths))]
    public void No_edge_runs_through_a_node(double width)
    {
        var layout = FlowLayout.Compute(Support(), width, withOther: true);

        foreach (var edge in layout.Edges)
        {
            for (var i = 1; i < edge.Points.Count; i++)
            {
                var (a, b) = (edge.Points[i - 1], edge.Points[i]);
                for (var t = 0d; t <= 1; t += 0.02)
                {
                    var (x, y) = (a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
                    foreach (var node in layout.Nodes)
                    {
                        Assert.False(node.Box.Contains(x, y, inset: 1), $"{edge.From}->{edge.To} crosses {node.Id} at ({x:0},{y:0}), {width}px");
                    }
                }
            }
        }
    }

    [Fact]
    public void Every_node_of_the_blueprint_is_placed_and_linked()
    {
        var layout = FlowLayout.Compute(Support(), 1100);

        var expected = new[]
        {
            FlowIds.Input, FlowIds.Agent, FlowIds.Reply,
            FlowIds.Guardrail("PII filter"), FlowIds.Guardrail("Prompt-injection check"), FlowIds.Guardrail("Policy and tone check"),
            FlowIds.Tool("lookup_customer"), FlowIds.Tool("issue_refund"), FlowIds.SubAgent("Billing specialist"), FlowIds.DataSource("Help centre"),
        };
        foreach (var id in expected)
        {
            Assert.NotNull(layout.Find(id));
            Assert.True(id == FlowIds.Input || layout.Edges.Any(e => e.To == id), $"no edge into {id}");
        }

        Assert.Null(layout.Find(FlowIds.Other));
        Assert.Equal(2, layout.Groups.Count);
    }

    [Fact]
    public void Wide_runs_left_to_right_and_narrow_top_to_bottom()
    {
        var wide = FlowLayout.Compute(Support(), 1100);
        Assert.False(wide.Vertical);
        Assert.True(wide.Find(FlowIds.Reply)!.Box.X > wide.Find(FlowIds.Agent)!.Box.Right);
        Assert.True(wide.Find(FlowIds.Tool("query_orders"))!.Box.Y > wide.Find(FlowIds.Agent)!.Box.Bottom);

        var phone = FlowLayout.Compute(Support(), 390);
        Assert.True(phone.Vertical);
        Assert.True(phone.Find(FlowIds.Reply)!.Box.Y > phone.Find(FlowIds.Agent)!.Box.Bottom);
        Assert.True(FlowLayout.MinHorizontalWidth(Support()) > 640);
    }

    [Fact]
    public void A_blueprint_with_no_guardrails_or_tools_still_lays_out()
    {
        var layout = FlowLayout.Compute(new AgentBlueprint("Bare"), 800);

        Assert.Equal(3, layout.Nodes.Count);
        Assert.Empty(layout.Groups);
        Assert.Equal(2, layout.Edges.Count);
    }
}
