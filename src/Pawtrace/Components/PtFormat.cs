using System;
using BlaizioNw.Ui;

namespace Pawtrace;

/// <summary>Words and icons the components share.</summary>
internal static class PtFormat
{
    public static Icon KindIcon(ChatRunStepKind kind) => kind switch
    {
        ChatRunStepKind.Model => BzGlyphs.Sparkles,
        ChatRunStepKind.Tool => BzGlyphs.Tool,
        ChatRunStepKind.Agent => PtIcons.Robot,
        ChatRunStepKind.Approval => PtIcons.Hand,
        _ => BzGlyphs.Shield,
    };

    public static string KindName(ChatRunStepKind kind) => kind switch
    {
        ChatRunStepKind.Model => "Model call",
        ChatRunStepKind.Tool => "Tool call",
        ChatRunStepKind.Agent => "Hand-off",
        ChatRunStepKind.Approval => "Approval",
        _ => "Step",
    };

    public static string StatusName(ChatRunStepStatus status) => status switch
    {
        ChatRunStepStatus.Running => "running",
        ChatRunStepStatus.Error => "failed",
        _ => "done",
    };

    public static string StateName(FlowState state) => state switch
    {
        FlowState.Active => "active",
        FlowState.Done => "done",
        FlowState.Error => "error",
        FlowState.Stopped => "stopped",
        FlowState.Rejected => "rejected",
        _ => "idle",
    };

    /// <summary>
    /// The step at a moment of the run, in one word: "running", "done", "failed", "stopped" (cut short
    /// by Stop, or an approval never answered) or "rejected" (an approval the person declined).
    /// </summary>
    public static string StepState(FlowStep step, DateTimeOffset at) =>
        step.RunningAt(at) || step.Status == ChatRunStepStatus.Running ? "running"
        : step.Outcome == FlowStepOutcome.Stopped ? "stopped"
        : step.Outcome == FlowStepOutcome.Rejected ? "rejected"
        : step.Status == ChatRunStepStatus.Error ? "failed"
        : "done";

    /// <summary>The words a call card says for a step's state (a check passes or blocks; an approval waits).</summary>
    public static string StepWords(string state, ChatRunStepKind kind) => state switch
    {
        "running" => kind == ChatRunStepKind.Approval ? "Waiting" : "Running",
        "stopped" => kind == ChatRunStepKind.Approval ? "Not answered" : "Stopped",
        "rejected" => "Rejected",
        "failed" => kind == ChatRunStepKind.Custom ? "Blocked" : "Failed",
        _ => kind == ChatRunStepKind.Custom ? "Passed" : kind == ChatRunStepKind.Approval ? "Approved" : "Done",
    };

    /// <summary>The longest text a code block renders; past it the output is cut, with a note.</summary>
    public const int MaxShown = 20_000;

    /// <summary>
    /// <paramref name="text"/> cut to <see cref="MaxShown"/> characters (a huge tool output would stall
    /// the highlighter), with a note of how much was left out.
    /// </summary>
    public static string? Clip(string? text)
    {
        if (text is null || text.Length <= MaxShown)
        {
            return text;
        }

        var left = text.Length - MaxShown;
        return text.Substring(0, MaxShown) + "\n\n… " + left.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " more characters not shown";
    }

    /// <summary>The text looks like JSON (for the code blocks' highlighting).</summary>
    public static bool IsJson(string? text)
    {
        var t = text?.TrimStart();
        return t is { Length: > 0 } && (t[0] == '{' || t[0] == '[');
    }

    /// <summary>The step's status at a moment of a replay.</summary>
    public static ChatRunStepStatus StatusAt(FlowStep step, DateTimeOffset at) =>
        step.RunningAt(at) ? ChatRunStepStatus.Running : step.Status;
}
