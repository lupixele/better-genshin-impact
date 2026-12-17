using System;
using System.Collections.Generic;
using System.Linq;
using BetterGenshinImpact.Model;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>Trigger list item displays the saved configuration and the latest scheduling feedback separately. </summary>
public partial class PuloniaTaskTriggerItemViewModel : ObservableObject
{
    /// An independent copy of the <summary> configuration. </summary>
    public PuloniaTaskTrigger Trigger { get; }
    /// <summary>The saved enabled state of the card; the switch is submitted independently through page commands and does not write back edit drafts in both directions. </summary>
    public bool Enabled => Trigger.Enabled;
    /// <summary>Type, enabled status, time rule (scheduled display of Mandarin description), and execution instance when the scheduled trigger selects an execution instance other than the main instance. </summary>
    public string Summary => (Trigger.Enabled ? "Enabled ·" : "Not enabled ·") + (Trigger.Kind == PuloniaTaskTriggerKind.Hotkey
        ? Trigger.HotkeyType.ToLocalizedName() + " · " + Trigger.Hotkey : Trigger.DisplayText)
        + (Trigger.Instances.Count > 0 ? " · " + string.Join("、", Trigger.Instances.Select(PuloniaInstanceKey.Describe)) : "");
    /// <summary>Cursor status and next execution time. </summary>
    [ObservableProperty] private string _runtimeText = "Reading running status...";
    /// <summary>Create list items that do not affect the editing model. </summary>
    public PuloniaTaskTriggerItemViewModel(PuloniaTaskTrigger trigger)
        => Trigger = trigger.Clone();
    /// <summary> Allow one-way binding to restore the true switch value after confirmation cancellation or verification failure, without leaving a misleading selected appearance. </summary>
    public void RefreshEnabledBinding() => OnPropertyChanged(nameof(Enabled));
    /// <summary>
    /// Only feedback consistent with the current configuration version will be displayed. Disabling the configuration will not pretend to be executed (Coordinated Design 9.5):
    /// The part responsible for this instance displays the real-time status; other execution instances only display the last processing time of the cursor record and whether it is online, which are given line by line by the caller.
    /// </summary>
    /// <param name="status">Feedback during runtime of this instance; ignore </param> if this instance is not responsible
    /// <param name="handledHere">Whether this instance is responsible for this trigger (timing that this instance is responsible for, or hotkey on the main instance) </param>
    /// <param name="otherInstances">Status lines of other execution instances, such as "Yun Yuanshen·Small a: Online, processed until 04:30" </param>
    public void Update(PuloniaTaskTriggerStatus? status, bool handledHere = true, IReadOnlyList<string>? otherInstances = null)
    {
        if (!Trigger.Enabled) { RuntimeText = "Disabled, can be enabled using the card switch."; return; }
        var lines = new List<string>();
        // 1. The part responsible for this example: real-time feedback
        if (handledHere)
        {
            if (status is null || status.TriggerActivatedAtUtc != Trigger.ActivatedAtUtc)
                lines.Add("Saved and will take effect later.");
            else
            {
                var next = status.NextOccurrenceUtc is { } utc
                    ? "\nNext time:" + utc.ToOffset(PuloniaTaskSchedule.GetUtcOffset(Trigger.ServerTimeZone)).ToString("MM-dd HH:mm zzz") : "";
                lines.Add((otherInstances is { Count: > 0 } ? "This example:" : "") + GetStatusText(status) + " · " + status.Message + next);
            }
        }
        // 2. Other execution instances: last processing time and whether it is online
        if (otherInstances is { Count: > 0 })
            lines.AddRange(otherInstances);
        if (lines.Count == 0)
            lines.Add(Trigger.Kind == PuloniaTaskTriggerKind.Hotkey
                ? "The scheduled hotkey only takes effect on the master instance, and this instance will not respond."
                : "The execution instance does not contain this instance, and this instance does not check this timing.");
        RuntimeText = string.Join("\n", lines);
    }

    /// <summary>Map the result category or associated running status into interface copy; the copy is only used for display and does not participate in logical judgment. </summary>
    private static string GetStatusText(PuloniaTaskTriggerStatus status) => status.RunStatus switch
    {
        PuloniaTaskRunStatus.Queued => "Already queued",
        PuloniaTaskRunStatus.Running => "Running",
        PuloniaTaskRunStatus.Cancelling => "Stopping",
        PuloniaTaskRunStatus.Succeeded => "Completed",
        PuloniaTaskRunStatus.Failed => "failed",
        PuloniaTaskRunStatus.Cancelled => "Canceled",
        PuloniaTaskRunStatus.TimedOut => "Timed out",
        PuloniaTaskRunStatus.Expired => "Expired",
        PuloniaTaskRunStatus.Interrupted => "Interrupted",
        PuloniaTaskRunStatus.NeedsAttention => "Pending",
        _ => status.Outcome switch
        {
            PuloniaTaskTriggerOutcome.Waiting => "wait",
            PuloniaTaskTriggerOutcome.Submitted => "Already queued",
            PuloniaTaskTriggerOutcome.Missed => "Expired",
            PuloniaTaskTriggerOutcome.Merged => "Merged",
            _ => "prepare to fail"
        }
    };
}
