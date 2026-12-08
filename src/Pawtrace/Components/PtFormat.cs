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
        _ => "idle",
    };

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
