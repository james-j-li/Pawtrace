using static Pawtrace.Tests.Samples;

namespace Pawtrace.Tests;

public class LayoutTests
{
    public static TheoryData<double> Widths => new() { 320, 360, 390, 520, 640, 700, 760, 822, 900, 1024, 1100, 1257, 1400, 1920 };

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
    public void A_medium_canvas_keeps_left_to_right_in_three_columns()
    {
        var width = 650;
        Assert.InRange(width, FlowLayout.MinCompactWidth(Support()), FlowLayout.MinHorizontalWidth(Support()) - 1);

        var layout = FlowLayout.Compute(Support(), width);

        Assert.True(layout.Compact);
        Assert.False(layout.Vertical);
        Assert.Equal("compact", layout.Mode);
        var (input, agent, reply) = (layout.Find(FlowIds.Input)!.Box, layout.Find(FlowIds.Agent)!.Box, layout.Find(FlowIds.Reply)!.Box);
        Assert.True(input.Right < agent.X && agent.Right < reply.X, "Input, the agent and Reply are not left to right");
        Assert.True(layout.Find(FlowIds.Guardrail("PII filter"))!.Box.Y > input.Bottom, "the input checks are not under Input");
        Assert.True(reply.Y > layout.Find(FlowIds.Guardrail("Policy and tone check"))!.Box.Bottom, "Reply is not under the output checks");
    }

    [Theory]
    [MemberData(nameof(Widths))]
    public void Twenty_four_tools_lay_out_without_overlaps_or_crossings(double width)
    {
        var blueprint = new AgentBlueprint("Many")
        {
            Tools = Enumerable.Range(1, 24).Select(i => new AgentTool("tool_number_" + i + "_with_a_long_name")).ToArray(),
            Guardrails = [new AgentGuardrail("Input check", GuardrailStage.Input), new AgentGuardrail("Output check", GuardrailStage.Output)],
        };

        var layout = FlowLayout.Compute(blueprint, width, withApproval: true, withOther: true);

        Assert.Equal(24 + 2 + 3 + 2, layout.Nodes.Count);
        foreach (var a in layout.Nodes)
        {
            Assert.True(a.Box.X >= 0 && a.Box.Right <= width + 0.01, $"{a.Id} leaves the canvas at {width}px");
            Assert.All(layout.Nodes, b => Assert.True(ReferenceEquals(a, b) || !a.Box.Overlaps(b.Box), $"{a.Id} overlaps {b.Id} at {width}px"));
        }

        foreach (var edge in layout.Edges)
        {
            for (var i = 1; i < edge.Points.Count; i++)
            {
                var (p, q) = (edge.Points[i - 1], edge.Points[i]);
                for (var t = 0d; t <= 1; t += 0.05)
                {
                    var (x, y) = (p.X + (q.X - p.X) * t, p.Y + (q.Y - p.Y) * t);
                    Assert.DoesNotContain(layout.Nodes, n => n.Box.Contains(x, y, inset: 1));
                }
            }
        }
    }

    [Theory]
    [InlineData("search_help_center", 184, 2)]
    [InlineData("lookup_customer", 184, 1)]
    [InlineData("issue_refund", 160, 1)]
    public void A_long_name_gets_another_line_rather_than_an_ellipsis(string name, double card, int lines)
    {
        // A card's name has its width less 70px (padding, icon, state mark), at about 7.3px a character.
        Assert.Equal(lines, FlowLayout.Lines(name, 7.3, card - 70, words: false));
        Assert.Equal(["search_", "help_", "center"], FlowLayout.BreakParts("search_help_center", words: false));
    }

    [Fact]
    public void A_wide_canvas_never_squeezes_cards_below_their_minimum()
    {
        foreach (var width in new double[] { 822, 931, 1024, 1257, 1600 })
        {
            var layout = FlowLayout.Compute(Support(), width);
            var cards = layout.Nodes.Where(n => n.Kind is FlowNodeKind.Tool or FlowNodeKind.SubAgent or FlowNodeKind.DataSource).ToArray();
            Assert.All(cards, c => Assert.True(c.Box.Width >= 184, $"{c.Id} is {c.Box.Width}px at {width}px"));
        }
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
