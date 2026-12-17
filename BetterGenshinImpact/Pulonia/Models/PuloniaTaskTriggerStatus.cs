using System;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// The runtime feedback of the latest trigger scheduling processing is only maintained in the service memory and is not written to state.json.
/// After restarting, the latest request is deduced from the running record; feedback such as skipping and merging that did not result in running will not be retained across restarts.
/// </summary>
public sealed record PuloniaTaskTriggerStatus
{
    /// <summary>The plan ID to which it belongs. </summary>
    public required string PlanId { get; init; }
    /// <summary>Trigger ID. </summary>
    public required string TriggerId { get; init; }
    /// <summary> Feedback the corresponding trigger configuration version; if it is inconsistent with the current configuration, the interface will not be displayed. </summary>
    public DateTimeOffset TriggerActivatedAtUtc { get; init; }
    /// <summary>The category of the latest processing result. Only this enumeration is used for logical judgment and the copy is not compared. </summary>
    public PuloniaTaskTriggerOutcome Outcome { get; init; }
    /// <summary>Specific reason; associated runtime is the current message for this run. </summary>
    public string Message { get; init; } = string.Empty;
    /// <summary>The latest submitted run ID, empty when no run is generated. </summary>
    public string? RunId { get; init; }
    /// <summary>The current status of the associated run, which is read from the run record when querying; it is empty when it is not associated or the run does not exist. </summary>
    public PuloniaTaskRunStatus? RunStatus { get; init; }
    /// <summary>Next schedule moment; hotkey entry or empty when there is no valid time in the future. </summary>
    public DateTimeOffset? NextOccurrenceUtc { get; init; }
}

/// <summary>The result category of the trigger’s latest scheduling processing. </summary>
public enum PuloniaTaskTriggerOutcome
{
    /// <summary>The configuration has taken effect, waiting for the next schedule moment. </summary>
    Waiting,
    /// <summary>The running request has been submitted. For specific progress, see the associated running status. </summary>
    Submitted,
    /// The time of occurrence of <summary> has been missed (the allowed delayed start time has been exceeded or supplementary triggering has not been enabled), and the task has not been started. </summary>
    Missed,
    /// <summary>There are already requests for the same plan/account. This trigger will be merged according to the busy policy. </summary>
    Merged,
    /// <summary>Snapshot preparation or request submission failed, and there will be no retry at this time. </summary>
    PrepareFailed
}
