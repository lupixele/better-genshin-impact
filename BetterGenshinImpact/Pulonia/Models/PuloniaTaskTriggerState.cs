using System;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// The timed trigger cursor in state.json is submitted in the same state as the queued request.
/// Only the facts necessary to prevent duplication and supplementary triggering are saved; the latest results, next time and other running feedback are maintained in memory by the service (see <see cref="PuloniaTaskTriggerStatus"/>).
/// The hotkey entry does not write a cursor.
/// </summary>
public sealed class PuloniaTaskTriggerState
{
    /// <summary>The plan ID to which it belongs. </summary>
    public string PlanId { get; set; } = string.Empty;
    /// <summary>Trigger ID. </summary>
    public string TriggerId { get; set; } = string.Empty;
    /// <summary>The effective time of the trigger configuration; the waiting time to be triggered will be rebuilt after editing, and the old waiting conditions will not be used. </summary>
    public DateTimeOffset TriggerActivatedAtUtc { get; set; }
    /// <summary>The latest schedule moment that has been processed; continue from here after restarting, and the clock is set back and cannot be replayed. </summary>
    public DateTimeOffset? LastOccurrenceUtc { get; set; }

    /// <summary>Create an independent copy for state submission. </summary>
    public PuloniaTaskTriggerState Clone() => new()
    {
        PlanId = PlanId,
        TriggerId = TriggerId,
        TriggerActivatedAtUtc = TriggerActivatedAtUtc,
        LastOccurrenceUtc = LastOccurrenceUtc
    };
}
