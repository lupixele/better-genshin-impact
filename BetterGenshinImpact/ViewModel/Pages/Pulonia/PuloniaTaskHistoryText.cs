using System;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>
/// The Chinese status and time formats shared by history lists and details do not equate scheduling status with business verification results.
/// </summary>
public static class PuloniaTaskHistoryText
{
    /// <summary>
    /// The scheduling status and business completion level of a node attempt are combined into one display status, and the interface no longer displays two sets of status side by side.
    /// </summary>
    /// <param name="result">Node attempt result. </param>
    /// <returns>
    /// Text: the status displayed in the node row; Bucket: the category classified in the running summary; Category: coloring classification.
    /// The execution is completed but the game result cannot be confirmed, partially completed and pending are all classified as "to be verified".
    /// </returns>
    public static (string Text, string Bucket, PuloniaTaskRunStatusCategory Category) AttemptStatus(PuloniaTaskNodeResult result)
    {
        // 1. Skip given directly by the orchestration layer: not enabled, continued running, route CD
        if (result.ReasonCode == PuloniaTaskRunClassifier.DisabledReason)
            return ("Not enabled", "Not enabled", PuloniaTaskRunStatusCategory.Neutral);
        if (result.ReasonCode == PuloniaTaskRunClassifier.ResumeSkippedReason)
            return ("Completed before", "Completed before", PuloniaTaskRunStatusCategory.Neutral);
        if (PuloniaRouteCooldown.IsCooldownSkip(result))
            return ("Route CD", "Route CD Skip", PuloniaTaskRunStatusCategory.Neutral);

        // 2. The scheduling status itself explains the result
        switch (result.Status)
        {
            case PuloniaTaskNodeStatus.Skipped:
                return ("skipped", "skipped", PuloniaTaskRunStatusCategory.Neutral);
            case PuloniaTaskNodeStatus.Cancelled:
                return ("Stopped", "Stopped", PuloniaTaskRunStatusCategory.Neutral);
            case PuloniaTaskNodeStatus.TimedOut:
                return ("time out", "fail", PuloniaTaskRunStatusCategory.Failed);
            case PuloniaTaskNodeStatus.NeedsAttention:
                return ("To be verified", "To be verified", PuloniaTaskRunStatusCategory.Attention);
        }

        // 3. When the execution is completed or fails, it is broken down according to the degree of business completion reported by the executor.
        return result.OutcomeKind switch
        {
            PuloniaTaskOutcomeKind.ExecutedUnverified => ("Executed, pending verification", "To be verified", PuloniaTaskRunStatusCategory.Attention),
            PuloniaTaskOutcomeKind.PartiallySucceeded => ("partially completed", "To be verified", PuloniaTaskRunStatusCategory.Attention),
            PuloniaTaskOutcomeKind.NeedsAttention => ("To be verified", "To be verified", PuloniaTaskRunStatusCategory.Attention),
            PuloniaTaskOutcomeKind.Cancelled => ("Stopped", "Stopped", PuloniaTaskRunStatusCategory.Neutral),
            _ when result.Status == PuloniaTaskNodeStatus.Succeeded => ("success", "success", PuloniaTaskRunStatusCategory.Success),
            _ => ("fail", "fail", PuloniaTaskRunStatusCategory.Failed)
        };
    }

    /// <summary>
    /// The order in which categories appear in the run summary, with unlisted categories last.
    /// </summary>
    public static readonly string[] BucketOrder = ["success", "To be verified", "fail", "Stopped", "Route CD Skip", "skipped", "Completed before"];

    /// <summary>
    /// The view trigger keys corresponding to the coloring classification are: running, success, failed, attention, and the rest are neutral.
    /// </summary>
    public static string CategoryKey(PuloniaTaskRunStatusCategory category) => category switch
    {
        PuloniaTaskRunStatusCategory.Running => "running",
        PuloniaTaskRunStatusCategory.Success => "success",
        PuloniaTaskRunStatusCategory.Failed => "failed",
        PuloniaTaskRunStatusCategory.Attention => "attention",
        _ => "neutral"
    };

    /// <summary>
    /// Status icons corresponding to colored categories; neutral status is distinguished by the caller from queued to skipped.
    /// </summary>
    /// <param name="category">Coloring classification. </param>
    /// <param name="neutral">The icon used in the neutral state. </param>
    public static SymbolRegular CategoryIcon(PuloniaTaskRunStatusCategory category, SymbolRegular neutral) => category switch
    {
        PuloniaTaskRunStatusCategory.Running => SymbolRegular.ArrowSync24,
        PuloniaTaskRunStatusCategory.Success => SymbolRegular.CheckmarkCircle24,
        PuloniaTaskRunStatusCategory.Failed => SymbolRegular.DismissCircle24,
        PuloniaTaskRunStatusCategory.Attention => SymbolRegular.Warning24,
        _ => neutral
    };

    /// <summary>
    /// Chinese description of the calling source; unknown sources are displayed as is.
    /// </summary>
    public static string Source(string source) => source switch
    {
        "ui" => "Manual execution",
        "schedule" => "Timing trigger",
        "hotkey" => "Shortcut key trigger",
        "resume" => "Continue running",
        "cli" => "Command line startup",
        "csharp" => "program call",
        PuloniaTaskRequest.DispatchSource => "Delivery to master instance",
        _ => source
    };

    /// <summary>
    /// The Chinese display text of the running status; the running list is shared with the main instance display and delivery runtime.
    /// </summary>
    /// <param name="status">Running status</param>
    public static string Status(PuloniaTaskRunStatus status) => status switch
    {
        PuloniaTaskRunStatus.Queued => "Queuing",
        PuloniaTaskRunStatus.Running => "Running",
        PuloniaTaskRunStatus.Cancelling => "Stopping",
        PuloniaTaskRunStatus.Succeeded => "Completed",
        PuloniaTaskRunStatus.Failed => "failed",
        PuloniaTaskRunStatus.Cancelled => "Stopped",
        PuloniaTaskRunStatus.TimedOut => "Timed out",
        PuloniaTaskRunStatus.Interrupted => "Interrupted",
        PuloniaTaskRunStatus.NeedsAttention => "Pending",
        PuloniaTaskRunStatus.Expired => "Expired (not executed)",
        _ => status.ToString()
    };

    /// <summary>
    /// The Chinese description of the behavior after failure corresponds one-to-one with the value during execution; if it is not set, press to stop the entire plan.
    /// </summary>
    public static string FailureBehavior(string? behavior) => behavior switch
    {
        "continue" => "Continue with follow-up tasks",
        "skip_group" => "skip group",
        _ => "stop the whole plan"
    };

    /// <summary>
    /// The time is displayed according to the local time zone, and missing times are not calculated.
    /// </summary>
    public static string Time(DateTimeOffset? value) => value?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") ?? "—";

    /// <summary>
    /// The short time used in the list: today only shows the moment, this year omits the year.
    /// </summary>
    public static string ShortTime(DateTimeOffset value)
    {
        var local = value.ToLocalTime();
        var today = DateTimeOffset.Now.Date;
        if (local.Date == today)
            return "today" + local.ToString("HH:mm");
        if (local.Date == today.AddDays(-1))
            return "yesterday" + local.ToString("HH:mm");
        return local.Year == today.Year ? local.ToString("MM-dd HH:mm") : local.ToString("yyyy-MM-dd HH:mm");
    }

    /// <summary>
    /// Displays the execution time that has ended. The pseudo-fixed time that changes with the reading time is not used.
    /// </summary>
    public static string Duration(DateTimeOffset? start, DateTimeOffset? end)
    {
        if (start is null)
            return "Not started yet";
        if (end is null)
            return "Executing";
        return Duration(end.Value - start.Value);
    }

    /// <summary>
    /// Format the duration as a short text in seconds, minutes, or hours. Seconds are omitted for hours.
    /// </summary>
    public static string Duration(TimeSpan elapsed)
    {
        if (elapsed < TimeSpan.Zero)
            elapsed = TimeSpan.Zero;
        if (elapsed.TotalSeconds < 1)
            return "less than 1 second";
        if (elapsed.TotalMinutes < 1)
            return $"{(int)elapsed.TotalSeconds} seconds";
        if (elapsed.TotalHours < 1)
            return $"{elapsed.Minutes} minutes {elapsed.Seconds} seconds";
        return $"{(int)elapsed.TotalHours} hours {elapsed.Minutes} minutes";
    }
}
