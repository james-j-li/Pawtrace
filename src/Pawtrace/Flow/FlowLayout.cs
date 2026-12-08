// The flow's fixed, layered layout, computed in C# (no measuring, no dragging): a spine
// Input -> input guardrails -> agent -> output guardrails -> Reply, and the tools, sub-agents and data
// sources in a grid under the agent, each linked to it. Wide: the spine runs left to right in one row.
// Medium (a split pane beside a chat): still left to right, in three columns, Input above the input
// checks on the left and the output checks above Reply on the right. Narrow (a phone): it runs top to
// bottom, the grid under the agent and the agent's edge to the output checks around it on the left.
// Names are never cut: cards are wide enough for a name's longest part and tall enough for the lines it
// wraps to (estimated from its length, with room to spare). Pure, so it is unit-tested (no overlaps,
// fits the width, no edge through a node).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Pawtrace;

/// <summary>A rectangle on the canvas, in CSS pixels.</summary>
public readonly record struct FlowBox(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;

    public double Bottom => Y + Height;

    public double CenterX => X + Width / 2;

    public double CenterY => Y + Height / 2;

    /// <summary>The boxes share some area (touching edges do not count).</summary>
    public bool Overlaps(FlowBox other) =>
        X < other.Right - 0.01 && other.X < Right - 0.01 && Y < other.Bottom - 0.01 && other.Y < Bottom - 0.01;

    /// <summary>The point is strictly inside, at least <paramref name="inset"/> from every side.</summary>
    public bool Contains(double x, double y, double inset = 0) =>
        x > X + inset && x < Right - inset && y > Y + inset && y < Bottom - inset;
}

/// <summary>A node's place on the canvas.</summary>
public sealed record FlowLayoutNode(string Id, FlowNodeKind Kind, FlowBox Box);

/// <summary>The frame around a stage's guardrails ("Input guardrails").</summary>
public sealed record FlowLayoutGroup(string Id, string Label, FlowBox Box);

/// <summary>
/// A link between two nodes. <see cref="To"/> is the node it leads into: the edge into the node the
/// agent is in is the one drawn active. <see cref="Points"/> trace the path (curves sampled) for checks.
/// </summary>
public sealed record FlowLayoutEdge(string From, string To, string Path, IReadOnlyList<(double X, double Y)> Points)
{
    /// <summary>A small open chevron at the end of the edge, pointing along its last stretch.</summary>
    public string ArrowPath
    {
        get
        {
            var tip = Points[Points.Count - 1];
            var back = Points[Points.Count - 2];
            var (dx, dy) = (tip.X - back.X, tip.Y - back.Y);
            var length = Math.Sqrt(dx * dx + dy * dy);
            if (length < 0.001)
            {
                return "";
            }

            (dx, dy) = (dx / length, dy / length);
            const double along = 5.5, across = 4;
            string P(double x, double y) => Math.Round(x, 1).ToString("0.#", CultureInfo.InvariantCulture) + " " + Math.Round(y, 1).ToString("0.#", CultureInfo.InvariantCulture);
            return "M" + P(tip.X - dx * along - dy * across, tip.Y - dy * along + dx * across) + "L" + P(tip.X, tip.Y) + "L" + P(tip.X - dx * along + dy * across, tip.Y - dy * along - dx * across);
        }
    }
}

/// <summary>The canvas: its size, the nodes, the guardrail frames and the edges.</summary>
public sealed class FlowLayout
{
    // Sizes, in CSS pixels. The node cards are drawn with fixed heights and clamped text to match.
    internal const double Pad = 16;
    internal const double TerminalWidth = 84, TerminalHeight = 44;
    internal const double GuardHeight = 64, GuardGap = 12, GroupLabel = 26, GroupPad = 8;
    internal const double AgentHeight = 176;
    internal const double ToolHeight = 84, SubAgentHead = 64, SubAgentRow = 26;
    internal const double CardGap = 16, BusGap = 28, MaxColumns = 6;
    private const double MinGroup = 140, MaxGroup = 196, MinAgent = 200, MaxAgent = 300, MinGap = 24, MaxGap = 56, MinTerminal = 92, MaxTerminal = 104;
    private const double MinCard = 184, MaxCard = 232, PhoneCard = 168, Gutter = 16, StackGap = 24;

    // Text metrics for the estimates, a little wider than the fonts measure so a name rather gets a
    // line too many than a line too few: 13px medium sans, 12px mono (tool names) and 11px mono (a
    // sub-agent's tools), and the lines they take.
    private const double SansChar = 7.3, MonoChar = 7.3, SmallMonoChar = 6.8, SansLine = 18, MonoLine = 16, SmallLine = 14;

    // Everything in a card's title row that is not its name: padding, icon, gaps and the state mark.
    private const double CardChrome = 24 + 16 + 8 + 14 + 8, SubToolChrome = 24 + 12 + 12 + 12 + 14;

    // A guardrail's box around its name: the frame's padding, the box's, the shield and the gap.
    private const double GuardChrome = 2 * GroupPad + 20 + 16 + 8;

    private FlowLayout(double width, double height, bool vertical, IReadOnlyList<FlowLayoutNode> nodes, IReadOnlyList<FlowLayoutGroup> groups, IReadOnlyList<FlowLayoutEdge> edges, bool compact = false)
    {
        Width = width;
        Height = height;
        Vertical = vertical;
        Compact = compact;
        Nodes = nodes;
        Groups = groups;
        Edges = edges;
    }

    public double Width { get; }

    public double Height { get; }

    /// <summary>The spine runs top to bottom (a narrow canvas).</summary>
    public bool Vertical { get; }

    /// <summary>The spine runs left to right in three columns (a medium canvas): the ends sit above and under the checks.</summary>
    public bool Compact { get; }

    /// <summary>"horizontal", "compact" or "vertical".</summary>
    public string Mode => Vertical ? "vertical" : Compact ? "compact" : "horizontal";

    public IReadOnlyList<FlowLayoutNode> Nodes { get; }

    public IReadOnlyList<FlowLayoutGroup> Groups { get; }

    public IReadOnlyList<FlowLayoutEdge> Edges { get; }

    /// <summary>The node with this id, or null.</summary>
    public FlowLayoutNode? Find(string id) => Nodes.FirstOrDefault(n => n.Id == id);

    /// <summary>The narrowest canvas the one-row, left-to-right layout fits; narrower ones use <see cref="Compact"/> or run top to bottom.</summary>
    public static double MinHorizontalWidth(AgentBlueprint blueprint)
    {
        var (inputs, outputs) = Stages(blueprint);
        var groups = (inputs.Count > 0 ? 1 : 0) + (outputs.Count > 0 ? 1 : 0);
        var columns = 3 + groups;
        return 2 * Pad + 2 * MinTerminal + groups * GroupMin(blueprint) + MinAgent + (columns - 1) * MinGap;
    }

    /// <summary>The narrowest canvas the three-column layout fits; narrower ones run top to bottom.</summary>
    public static double MinCompactWidth(AgentBlueprint blueprint) =>
        2 * Pad + 2 * Math.Max(MinTerminal, GroupMin(blueprint)) + MinAgent + 2 * MinGap;

    // The narrowest guardrail frame in which every guardrail's name takes at most two lines, no word cut.
    private static double GroupMin(AgentBlueprint blueprint)
    {
        var width = MinGroup;
        foreach (var guardrail in blueprint.Guardrails)
        {
            while (width < 320 && Lines(guardrail.Name, SansChar, width - GuardChrome, words: true) > 2)
            {
                width += 4;
            }
        }

        return width;
    }

    /// <summary>The height a sub-agent's card needs for its tools (with every name on one line).</summary>
    public static double SubAgentHeight(AgentBlueprint agent) => SubAgentHead + Math.Max(1, agent.Tools.Count) * SubAgentRow + 10;

    // A card's height at a width: a tool-like card grows a line for each extra line its name takes; a
    // sub-agent's card for its name's and each tool name's.
    private static double CardHeight(AgentBlueprint blueprint, string id, FlowNodeKind kind, double width)
    {
        if (kind == FlowNodeKind.SubAgent && blueprint.FindSubAgent(id.Substring(4)) is { } agent)
        {
            var height = SubAgentHead + 10 + (Lines(agent.Name, SansChar, width - CardChrome, words: true) - 1) * SansLine;
            foreach (var tool in agent.Tools)
            {
                height += SubAgentRow + (Lines(tool.Name, SmallMonoChar, width - SubToolChrome, words: false) - 1) * SmallLine;
            }

            return agent.Tools.Count == 0 ? height + SubAgentRow : height;
        }

        var (name, mono) = kind switch
        {
            FlowNodeKind.Tool => (id.Substring(5), true),
            FlowNodeKind.DataSource => (id.Substring(5), false),
            FlowNodeKind.Approval => ("Approval", false),
            _ => ("Other steps", false),
        };
        var lines = Lines(name, mono ? MonoChar : SansChar, width - CardChrome, words: !mono);
        return ToolHeight + (lines - 1) * (mono ? MonoLine : SansLine);
    }

    /// <summary>
    /// How many lines <paramref name="text"/> takes in <paramref name="width"/> pixels at
    /// <paramref name="charWidth"/> a character: wrapped at spaces and after hyphens (<paramref name="words"/>),
    /// or for a code name after '_', '.', '-' and '/' (the card renders those as break points), a part
    /// wider than the line breaking anywhere. At most 3, the most a card shows.
    /// </summary>
    internal static int Lines(string text, double charWidth, double width, bool words)
    {
        var perLine = Math.Max(1, (int)Math.Floor(width / charWidth));
        var parts = BreakParts(text, words);
        var lines = 1;
        var used = 0;
        foreach (var part in parts)
        {
            var length = part.Length;
            if (used > 0 && used + length > perLine)
            {
                lines++;
                used = 0;
                // A space at a line's end takes no room.
                if (words && part.StartsWith(" ", StringComparison.Ordinal))
                {
                    length--;
                }
            }

            while (length > perLine)
            {
                lines++;
                length -= perLine;
            }

            used += length;
        }

        return Math.Min(3, lines);
    }

    /// <summary>The pieces a name may break between: after '_', '.', '-' and '/' (and before spaces, for words).</summary>
    public static IReadOnlyList<string> BreakParts(string text, bool words)
    {
        var parts = new List<string>();
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (words && c == ' ' && i > start)
            {
                parts.Add(text.Substring(start, i - start));
                start = i;
            }
            else if ((c == '-' || (!words && (c == '_' || c == '.' || c == '/'))) && i + 1 < text.Length)
            {
                parts.Add(text.Substring(start, i + 1 - start));
                start = i + 1;
            }
        }

        if (start < text.Length)
        {
            parts.Add(text.Substring(start));
        }

        return parts;
    }

    /// <summary>
    /// Lays out <paramref name="blueprint"/> on a canvas <paramref name="width"/> wide. The grid also
    /// gets a generic approval node and an "Other" node when the run needs them.
    /// </summary>
    public static FlowLayout Compute(AgentBlueprint blueprint, double width, bool withApproval = false, bool withOther = false)
    {
        if (blueprint is null)
        {
            throw new ArgumentNullException(nameof(blueprint));
        }

        width = Math.Max(280, width);
        return width >= MinHorizontalWidth(blueprint) ? Horizontal(blueprint, width, withApproval, withOther)
            : width >= MinCompactWidth(blueprint) && blueprint.Guardrails.Count > 0 ? CompactLayout(blueprint, width, withApproval, withOther)
            : VerticalLayout(blueprint, width, withApproval, withOther);
    }

    private static (List<AgentGuardrail> Inputs, List<AgentGuardrail> Outputs) Stages(AgentBlueprint blueprint)
    {
        var inputs = new List<AgentGuardrail>();
        var outputs = new List<AgentGuardrail>();
        foreach (var guardrail in blueprint.Guardrails)
        {
            // Tool-stage checks sit with the input checks: they run before a tool acts.
            (guardrail.Stage == GuardrailStage.Output ? outputs : inputs).Add(guardrail);
        }

        return (inputs, outputs);
    }

    // The grid's items, in order: tools, sub-agents, data sources, then the extras; each with its
    // height at a card width.
    private static List<(string Id, FlowNodeKind Kind, Func<double, double> Height)> GridItems(AgentBlueprint blueprint, bool withApproval, bool withOther)
    {
        var items = new List<(string, FlowNodeKind, Func<double, double>)>();
        void Item(string id, FlowNodeKind kind) => items.Add((id, kind, w => CardHeight(blueprint, id, kind, w)));
        foreach (var tool in blueprint.Tools)
        {
            Item(FlowIds.Tool(tool.Name), FlowNodeKind.Tool);
        }

        foreach (var agent in blueprint.SubAgents)
        {
            Item(FlowIds.SubAgent(agent.Name), FlowNodeKind.SubAgent);
        }

        foreach (var source in blueprint.DataSources)
        {
            Item(FlowIds.DataSource(source.Name), FlowNodeKind.DataSource);
        }

        if (withApproval)
        {
            Item(FlowIds.Approval, FlowNodeKind.Approval);
        }

        if (withOther)
        {
            Item(FlowIds.Other, FlowNodeKind.Other);
        }

        return items;
    }

    // ---- left to right --------------------------------------------------------------------------

    private static FlowLayout Horizontal(AgentBlueprint blueprint, double width, bool withApproval, bool withOther)
    {
        var (inputs, outputs) = Stages(blueprint);
        var groups = (inputs.Count > 0 ? 1 : 0) + (outputs.Count > 0 ? 1 : 0);
        var gaps = 2 + groups;

        // Share the room past the minimum: the frames first (their names are longest), the ends, the agent, then the gaps.
        var spare = width - MinHorizontalWidth(blueprint);
        double Take(double max, int count)
        {
            var take = Math.Min(spare, max * count);
            spare -= take;
            return count == 0 ? 0 : take / count;
        }

        var minGroup = GroupMin(blueprint);
        var groupWidth = minGroup + Take(Math.Max(0, MaxGroup - minGroup), groups);
        var terminal = MinTerminal + Take(MaxTerminal - MinTerminal, 2);
        var agentWidth = MinAgent + Take(MaxAgent - MinAgent, 1);
        var gap = MinGap + Take(MaxGap - MinGap, gaps);
        var spineWidth = 2 * terminal + groups * groupWidth + agentWidth + gaps * gap;
        var x = Math.Floor((width - spineWidth) / 2);

        double GroupHeight(int count) => count == 0 ? 0 : GroupLabel + count * GuardHeight + (count - 1) * GuardGap + GroupPad;
        var rowHeight = Math.Max(AgentHeight, Math.Max(GroupHeight(inputs.Count), GroupHeight(outputs.Count)));
        var centerY = Pad + rowHeight / 2;

        var nodes = new List<FlowLayoutNode>();
        var frames = new List<FlowLayoutGroup>();
        var edges = new List<FlowLayoutEdge>();

        var input = new FlowBox(x, centerY - TerminalHeight / 2, terminal, TerminalHeight);
        nodes.Add(new FlowLayoutNode(FlowIds.Input, FlowNodeKind.Input, input));
        x = input.Right + gap;

        // The previous node on the spine: its id and the point an edge leaves it from.
        var (prevId, prevX, prevY) = (FlowIds.Input, input.Right, centerY);

        void Stage(List<AgentGuardrail> guardrails, string groupId, string label)
        {
            if (guardrails.Count == 0)
            {
                return;
            }

            var height = GroupHeight(guardrails.Count);
            var frame = new FlowBox(x, centerY - height / 2, groupWidth, height);
            frames.Add(new FlowLayoutGroup(groupId, label, frame));
            var y = frame.Y + GroupLabel;
            FlowBox? previous = null;
            foreach (var guardrail in guardrails)
            {
                var id = FlowIds.Guardrail(guardrail.Name);
                var box = new FlowBox(frame.X + GroupPad, y, groupWidth - 2 * GroupPad, GuardHeight);
                nodes.Add(new FlowLayoutNode(id, FlowNodeKind.Guardrail, box));
                if (previous is { } p)
                {
                    edges.Add(Line(prevId, id, (p.CenterX, p.Bottom), (box.CenterX, box.Y)));
                }
                else
                {
                    edges.Add(Curve(prevId, id, (prevX, prevY), (box.X, box.CenterY), horizontal: true));
                }

                (prevId, prevX, prevY) = (id, box.Right, box.CenterY);
                previous = box;
                y = box.Bottom + GuardGap;
            }

            x = frame.Right + gap;
        }

        Stage(inputs, "group:input", "Input guardrails");

        var agent = new FlowBox(x, centerY - AgentHeight / 2, agentWidth, AgentHeight);
        nodes.Add(new FlowLayoutNode(FlowIds.Agent, FlowNodeKind.Agent, agent));
        edges.Add(Curve(prevId, FlowIds.Agent, (prevX, prevY), (agent.X, agent.CenterY), horizontal: true));
        (prevId, prevX, prevY) = (FlowIds.Agent, agent.Right, centerY);
        x = agent.Right + gap;

        Stage(outputs, "group:output", "Output guardrails");

        var reply = new FlowBox(x, centerY - TerminalHeight / 2, terminal, TerminalHeight);
        nodes.Add(new FlowLayoutNode(FlowIds.Reply, FlowNodeKind.Reply, reply));
        edges.Add(Curve(prevId, FlowIds.Reply, (prevX, prevY), (reply.X, reply.CenterY), horizontal: true));

        // The grid under the agent.
        var height = Grid(GridItems(blueprint, withApproval, withOther), agent, Pad, width - Pad, Pad + rowHeight + BusGap * 2, nodes, edges, MinCard);
        return new FlowLayout(width, Math.Max(Pad + rowHeight + Pad, height + Pad), false, nodes, frames, edges);
    }

    // ---- left to right, in three columns --------------------------------------------------------

    // Input above the input checks on the left, the agent in the middle, the output checks above Reply
    // on the right; the grid under all three.
    private static FlowLayout CompactLayout(AgentBlueprint blueprint, double width, bool withApproval, bool withOther)
    {
        var (inputs, outputs) = Stages(blueprint);
        var minSide = Math.Max(MinTerminal, GroupMin(blueprint));
        var spare = width - MinCompactWidth(blueprint);
        double Take(double max)
        {
            var take = Math.Max(0, Math.Min(spare, max));
            spare -= take;
            return take;
        }

        var side = minSide + Take(2 * Math.Max(0, MaxGroup - minSide)) / 2;
        var agentWidth = MinAgent + Take(MaxAgent - MinAgent);
        var gap = MinGap + Take(2 * (MaxGap - MinGap)) / 2;
        var x0 = Math.Floor((width - (2 * side + agentWidth + 2 * gap)) / 2);
        var terminal = Math.Min(side, MaxTerminal);

        double GroupHeight(int count) => GroupLabel + count * GuardHeight + (count - 1) * GuardGap + GroupPad;

        var nodes = new List<FlowLayoutNode>();
        var frames = new List<FlowLayoutGroup>();
        var edges = new List<FlowLayoutEdge>();

        var agent = new FlowBox(x0 + side + gap, Pad, agentWidth, AgentHeight);

        // The left column: Input, then the input checks under it.
        var input = new FlowBox(Math.Floor(x0 + (side - terminal) / 2), Pad, terminal, TerminalHeight);
        nodes.Add(new FlowLayoutNode(FlowIds.Input, FlowNodeKind.Input, input));
        var (prevId, prev) = (FlowIds.Input, input);
        var bottom = input.Bottom;
        if (inputs.Count > 0)
        {
            var frame = new FlowBox(x0, input.Bottom + StackGap, side, GroupHeight(inputs.Count));
            frames.Add(new FlowLayoutGroup("group:input", "Input guardrails", frame));
            var y = frame.Y + GroupLabel;
            foreach (var guardrail in inputs)
            {
                var id = FlowIds.Guardrail(guardrail.Name);
                var box = new FlowBox(frame.X + GroupPad, y, side - 2 * GroupPad, GuardHeight);
                nodes.Add(new FlowLayoutNode(id, FlowNodeKind.Guardrail, box));
                edges.Add(Line(prevId, id, (prev.CenterX, prev.Bottom), (box.CenterX, box.Y)));
                (prevId, prev) = (id, box);
                y = box.Bottom + GuardGap;
            }

            bottom = frame.Bottom;
        }

        nodes.Add(new FlowLayoutNode(FlowIds.Agent, FlowNodeKind.Agent, agent));
        edges.Add(Curve(prevId, FlowIds.Agent, (prev.Right, prev.CenterY), (agent.X, agent.CenterY), horizontal: true));

        // The right column: the output checks, then Reply under them.
        var right = agent.Right + gap;
        (prevId, prev) = (FlowIds.Agent, agent);
        var top = Pad;
        if (outputs.Count > 0)
        {
            var frame = new FlowBox(right, Pad, side, GroupHeight(outputs.Count));
            frames.Add(new FlowLayoutGroup("group:output", "Output guardrails", frame));
            var y = frame.Y + GroupLabel;
            foreach (var guardrail in outputs)
            {
                var id = FlowIds.Guardrail(guardrail.Name);
                var box = new FlowBox(frame.X + GroupPad, y, side - 2 * GroupPad, GuardHeight);
                nodes.Add(new FlowLayoutNode(id, FlowNodeKind.Guardrail, box));
                edges.Add(prevId == FlowIds.Agent
                    ? Curve(prevId, id, (agent.Right, agent.CenterY), (box.X, box.CenterY), horizontal: true)
                    : Line(prevId, id, (prev.CenterX, prev.Bottom), (box.CenterX, box.Y)));
                (prevId, prev) = (id, box);
                y = box.Bottom + GuardGap;
            }

            top = frame.Bottom + StackGap;
        }

        FlowBox reply;
        if (prevId == FlowIds.Agent)
        {
            reply = new FlowBox(Math.Floor(right + (side - terminal) / 2), agent.CenterY - TerminalHeight / 2, terminal, TerminalHeight);
            edges.Add(Curve(prevId, FlowIds.Reply, (agent.Right, agent.CenterY), (reply.X, reply.CenterY), horizontal: true));
        }
        else
        {
            reply = new FlowBox(Math.Floor(right + (side - terminal) / 2), top, terminal, TerminalHeight);
            edges.Add(Line(prevId, FlowIds.Reply, (prev.CenterX, prev.Bottom), (reply.CenterX, reply.Y)));
        }

        nodes.Add(new FlowLayoutNode(FlowIds.Reply, FlowNodeKind.Reply, reply));

        var rowBottom = Math.Max(agent.Bottom, Math.Max(bottom, reply.Bottom));
        var height = Grid(GridItems(blueprint, withApproval, withOther), agent, Pad, width - Pad, rowBottom + BusGap * 2, nodes, edges, MinCard);
        return new FlowLayout(width, Math.Max(rowBottom + Pad, height + Pad), false, nodes, frames, edges, compact: true);
    }

    // ---- top to bottom --------------------------------------------------------------------------

    private static FlowLayout VerticalLayout(AgentBlueprint blueprint, double width, bool withApproval, bool withOther)
    {
        var (inputs, outputs) = Stages(blueprint);
        var items = GridItems(blueprint, withApproval, withOther);
        const double pad = 12, gap = 28;

        // The column, with a gutter on the left for the agent's edge around the grid.
        var left = pad + (items.Count > 0 ? Gutter : 0);
        var right = width - pad;
        var column = right - left;
        var centerX = left + column / 2;

        var nodes = new List<FlowLayoutNode>();
        var frames = new List<FlowLayoutGroup>();
        var edges = new List<FlowLayoutEdge>();

        var terminalWidth = Math.Min(160, column);
        var input = new FlowBox(Math.Floor(centerX - terminalWidth / 2), pad, terminalWidth, TerminalHeight);
        nodes.Add(new FlowLayoutNode(FlowIds.Input, FlowNodeKind.Input, input));
        var y = input.Bottom + gap;
        var (prevId, prevX, prevY) = (FlowIds.Input, input.CenterX, input.Bottom);

        void Stage(List<AgentGuardrail> guardrails, string groupId, string label)
        {
            if (guardrails.Count == 0)
            {
                return;
            }

            var height = GroupLabel + guardrails.Count * GuardHeight + (guardrails.Count - 1) * GuardGap + GroupPad;
            var frame = new FlowBox(left, y, column, height);
            frames.Add(new FlowLayoutGroup(groupId, label, frame));
            var top = frame.Y + GroupLabel;
            foreach (var guardrail in guardrails)
            {
                var id = FlowIds.Guardrail(guardrail.Name);
                var box = new FlowBox(frame.X + GroupPad, top, column - 2 * GroupPad, GuardHeight);
                nodes.Add(new FlowLayoutNode(id, FlowNodeKind.Guardrail, box));
                edges.Add(Line(prevId, id, (prevX, prevY), (box.CenterX, box.Y)));
                (prevId, prevX, prevY) = (id, box.CenterX, box.Bottom);
                top = box.Bottom + GuardGap;
            }

            y = frame.Bottom + gap;
        }

        Stage(inputs, "group:input", "Input guardrails");

        var agent = new FlowBox(left, y, column, AgentHeight);
        nodes.Add(new FlowLayoutNode(FlowIds.Agent, FlowNodeKind.Agent, agent));
        edges.Add(Line(prevId, FlowIds.Agent, (prevX, prevY), (agent.CenterX, agent.Y)));
        y = agent.Bottom + BusGap * 2;

        if (items.Count > 0)
        {
            y = Grid(items, agent, left, right, y, nodes, edges, PhoneCard) + gap;
        }

        // From the agent on, around the grid on the left when there is one.
        (prevId, prevX, prevY) = (FlowIds.Agent, agent.CenterX, agent.Bottom);
        var around = items.Count > 0;

        void Next(string id, FlowBox box)
        {
            if (around && prevId == FlowIds.Agent)
            {
                var gutterX = pad + Gutter / 2;
                edges.Add(Orthogonal(prevId, id, new[]
                {
                    (agent.X, agent.CenterY), (gutterX, agent.CenterY), (gutterX, box.CenterY), (box.X, box.CenterY),
                }));
            }
            else
            {
                edges.Add(Line(prevId, id, (prevX, prevY), (box.CenterX, box.Y)));
            }

            (prevId, prevX, prevY) = (id, box.CenterX, box.Bottom);
        }

        if (outputs.Count > 0)
        {
            var height = GroupLabel + outputs.Count * GuardHeight + (outputs.Count - 1) * GuardGap + GroupPad;
            var frame = new FlowBox(left, y, column, height);
            frames.Add(new FlowLayoutGroup("group:output", "Output guardrails", frame));
            var top = frame.Y + GroupLabel;
            foreach (var guardrail in outputs)
            {
                var id = FlowIds.Guardrail(guardrail.Name);
                var box = new FlowBox(frame.X + GroupPad, top, column - 2 * GroupPad, GuardHeight);
                nodes.Add(new FlowLayoutNode(id, FlowNodeKind.Guardrail, box));
                Next(id, box);
                top = box.Bottom + GuardGap;
            }

            y = frame.Bottom + gap;
        }

        var reply = new FlowBox(Math.Floor(centerX - terminalWidth / 2), y, terminalWidth, TerminalHeight);
        nodes.Add(new FlowLayoutNode(FlowIds.Reply, FlowNodeKind.Reply, reply));
        if (around && prevId == FlowIds.Agent)
        {
            // Straight down the gutter, then in at the reply's left side.
            var gutterX = pad + Gutter / 2;
            edges.Add(Orthogonal(prevId, FlowIds.Reply, new[]
            {
                (agent.X, agent.CenterY), (gutterX, agent.CenterY), (gutterX, reply.CenterY), (reply.X, reply.CenterY),
            }));
        }
        else
        {
            edges.Add(Line(prevId, FlowIds.Reply, (prevX, prevY), (reply.CenterX, reply.Y)));
        }

        return new FlowLayout(width, reply.Bottom + pad, true, nodes, frames, edges);
    }

    // ---- the grid -------------------------------------------------------------------------------

    // Lays the items out in rows between left and right from top; each gets an edge from the agent's
    // bottom: down to a bus above its row, along it, and down into the card. Rows past the first are
    // reached through the gutter between two columns nearest the agent, so no edge crosses a card.
    // Returns the bottom of the last row.
    private static double Grid(List<(string Id, FlowNodeKind Kind, Func<double, double> Height)> items, FlowBox agent, double left, double right, double top,
        List<FlowLayoutNode> nodes, List<FlowLayoutEdge> edges, double minCard)
    {
        if (items.Count == 0)
        {
            return agent.Bottom;
        }

        var room = right - left;
        var columns = Math.Max(1, Math.Min(Math.Min(items.Count, (int)MaxColumns), (int)Math.Floor((room + CardGap) / (minCard + CardGap))));

        // Rows of equal length where that takes no more rows (6 items in 5 columns: two rows of 3).
        var rows = (items.Count + columns - 1) / columns;
        columns = (items.Count + rows - 1) / rows;
        var card = Math.Min(MaxCard, Math.Floor((room - (columns - 1) * CardGap) / columns));
        var gridWidth = columns * card + (columns - 1) * CardGap;
        var x0 = left + Math.Floor((room - gridWidth) / 2);

        // The gutter the trunk takes to rows below the first: the one nearest the agent's centre
        // (between two columns, or beside the grid when there is one column).
        var gutters = new List<double>();
        for (var c = 1; c < columns; c++)
        {
            gutters.Add(x0 + c * (card + CardGap) - CardGap / 2);
        }

        if (gutters.Count == 0)
        {
            gutters.Add(x0 - CardGap / 2);
        }

        var trunk = gutters.OrderBy(g => Math.Abs(g - agent.CenterX)).First();
        var start = (agent.CenterX, agent.Bottom);
        var y = top;
        var firstBus = top - BusGap;
        for (var i = 0; i < items.Count; i += columns)
        {
            var row = items.Skip(i).Take(columns).ToList();
            var heights = row.Select(r => r.Height(card)).ToArray();
            var rowHeight = heights.Max();
            var bus = y - BusGap;

            // A short last row is centred.
            var rowWidth = row.Count * card + (row.Count - 1) * CardGap;
            var rx = x0 + Math.Floor((gridWidth - rowWidth) / 2);
            for (var c = 0; c < row.Count; c++)
            {
                var box = new FlowBox(rx + c * (card + CardGap), y, card, heights[c]);
                nodes.Add(new FlowLayoutNode(row[c].Id, row[c].Kind, box));
                var points = i == 0
                    ? new[] { start, (start.CenterX, bus), (box.CenterX, bus), (box.CenterX, box.Y) }
                    : new[] { start, (start.CenterX, firstBus), (trunk, firstBus), (trunk, bus), (box.CenterX, bus), (box.CenterX, box.Y) };
                edges.Add(Orthogonal(FlowIds.Agent, row[c].Id, points));
            }

            y += rowHeight + BusGap * 2;
        }

        return y - BusGap * 2;
    }

    // ---- paths ----------------------------------------------------------------------------------

    private static string N(double v) => Math.Round(v, 1).ToString("0.#", CultureInfo.InvariantCulture);

    private static FlowLayoutEdge Line(string from, string to, (double X, double Y) a, (double X, double Y) b) =>
        Math.Abs(a.X - b.X) < 0.5
            ? new FlowLayoutEdge(from, to, "M" + N(a.X) + " " + N(a.Y) + "V" + N(b.Y), new[] { a, b })
            : Curve(from, to, a, b, horizontal: false);

    // A smooth S from a to b, leaving and arriving along the axis (horizontal or vertical).
    private static FlowLayoutEdge Curve(string from, string to, (double X, double Y) a, (double X, double Y) b, bool horizontal)
    {
        if (horizontal && Math.Abs(a.Y - b.Y) < 0.5)
        {
            return new FlowLayoutEdge(from, to, "M" + N(a.X) + " " + N(a.Y) + "H" + N(b.X), new[] { a, b });
        }

        var (c1, c2) = horizontal
            ? ((a.X + (b.X - a.X) / 2, a.Y), (a.X + (b.X - a.X) / 2, b.Y))
            : ((a.X, a.Y + (b.Y - a.Y) / 2), (b.X, a.Y + (b.Y - a.Y) / 2));
        var path = "M" + N(a.X) + " " + N(a.Y) + "C" + N(c1.Item1) + " " + N(c1.Item2) + " " + N(c2.Item1) + " " + N(c2.Item2) + " " + N(b.X) + " " + N(b.Y);
        var points = new List<(double, double)>();
        for (var i = 0; i <= 16; i++)
        {
            var t = i / 16d;
            var u = 1 - t;
            points.Add((
                u * u * u * a.X + 3 * u * u * t * c1.Item1 + 3 * u * t * t * c2.Item1 + t * t * t * b.X,
                u * u * u * a.Y + 3 * u * u * t * c1.Item2 + 3 * u * t * t * c2.Item2 + t * t * t * b.Y));
        }

        return new FlowLayoutEdge(from, to, path, points);
    }

    // Straight segments through the points, with rounded corners.
    private static FlowLayoutEdge Orthogonal(string from, string to, IReadOnlyList<(double X, double Y)> raw)
    {
        // Drop repeated and collinear points.
        var points = new List<(double X, double Y)>();
        foreach (var p in raw)
        {
            if (points.Count > 0 && Math.Abs(points[points.Count - 1].X - p.X) < 0.5 && Math.Abs(points[points.Count - 1].Y - p.Y) < 0.5)
            {
                continue;
            }

            if (points.Count >= 2)
            {
                var (a, b) = (points[points.Count - 2], points[points.Count - 1]);
                if ((Math.Abs(a.X - b.X) < 0.5 && Math.Abs(b.X - p.X) < 0.5) || (Math.Abs(a.Y - b.Y) < 0.5 && Math.Abs(b.Y - p.Y) < 0.5))
                {
                    points[points.Count - 1] = p;
                    continue;
                }
            }

            points.Add(p);
        }

        const double radius = 8;
        var sb = new StringBuilder("M" + N(points[0].X) + " " + N(points[0].Y));
        for (var i = 1; i < points.Count; i++)
        {
            var p = points[i];
            if (i == points.Count - 1)
            {
                sb.Append("L" + N(p.X) + " " + N(p.Y));
                break;
            }

            var prev = points[i - 1];
            var next = points[i + 1];
            var r = Math.Min(radius, Math.Min(Distance(prev, p) / 2, Distance(p, next) / 2));
            var (inX, inY) = Toward(p, prev, r);
            var (outX, outY) = Toward(p, next, r);
            sb.Append("L" + N(inX) + " " + N(inY) + "Q" + N(p.X) + " " + N(p.Y) + " " + N(outX) + " " + N(outY));
        }

        return new FlowLayoutEdge(from, to, sb.ToString(), points);

        static double Distance((double X, double Y) a, (double X, double Y) b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y);

        static (double, double) Toward((double X, double Y) from, (double X, double Y) to, double r)
        {
            var d = Distance(from, to);
            return d < 0.01 ? from : (from.X + (to.X - from.X) / d * r, from.Y + (to.Y - from.Y) / d * r);
        }
    }
}
