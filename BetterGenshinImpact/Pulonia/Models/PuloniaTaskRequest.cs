using System.Collections.Generic;
using System;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// Pulonia run requests submitted by page or in-process C# calls.
/// </summary>
public sealed class PuloniaTaskRequest
{
    /// <summary>
    /// The master instance sends the request (<c>pulonia.run.submit</c>) to the request source of this instance in one step. The sub-instance only reports to the main instance and only allows the main instance to cancel the operation of this source.
    /// After reconnecting to the main instance, press it to reissue the unfinished running status.
    /// </summary>
    public const string DispatchSource = "dispatch";

    /// <summary>
    /// ID of the saved plan to run.
    /// </summary>
    public string PlanId { get; init; } = string.Empty;

    // The request no longer carries the account ID: the running account is only determined by the planned running account settings and the current account of the instance at the beginning of the run, and the continued run is determined by the original run.

    /// <summary>
    /// The server's offset in minutes from UTC, used to calculate the daily and weekly reset window for route CD.
    /// When a new run is added to the queue, the task service will uniformly fill in the server time zone (ServerTimeHelper) configured by the application, and the value of the caller will be overwritten; the original request will be used for continued runs.
    /// </summary>
    public int ServerUtcOffsetMinutes { get; init; } = 8 * 60;

    /// <summary>
    /// The total time limit of this run, in seconds; null means no time limit by default. When explicitly set, it must be limited and greater than 0.
    /// </summary>
    public double? TimeoutSeconds { get; init; }

    /// <summary>
    /// The parameters of this call with the preparation node address as the key are overwritten and the plan is not written back.
    /// </summary>
    public Dictionary<string, JObject> ParameterOverrides { get; init; } = new();

    /// <summary>
    /// Short text that facilitates the interface to distinguish sources and does not participate in execution logic.
    /// </summary>
    public string Source { get; init; } = "csharp";

    /// <summary> Optional edit tree subtask/group ID. </summary>
    public string? TargetTaskId { get; init; }
    /// <summary>Automatically trigger identity; empty for manual operation. </summary>
    public string? TriggerId { get; init; }
    /// <summary> is used to persist the time when deduplication occurs. </summary>
    public DateTimeOffset? OccurrenceUtc { get; init; }
    /// <summary>The latest start time, not the total running budget. </summary>
    public DateTimeOffset? DeadlineUtc { get; init; }
    /// <summary>The effective time of the automatic trigger configuration. Old queued requests cannot be started after being disabled or edited. </summary>
    public DateTimeOffset? TriggerActivatedAtUtc { get; init; }
    /// <summary>Busy policy for this automatic request. </summary>
    public PuloniaTaskBusyPolicy BusyPolicy { get; init; }

    /// <summary>
    /// Manual confirmation of pre-switch check (Overall Design 4.6): When the operation of the specified account needs to be switched to an account, and the current account of another online instance is it,
    /// Switching will push that instance offline. It is true only if it is manually run on this instance interface and confirmed before submission; triggers, command lines, and main instance delivery and continuation are always false.
    /// There is no switching at this time and the operation enters pending processing.
    /// </summary>
    public bool AllowDisplaceOnlineInstance { get; init; }

    // The request no longer carries the execution instance: the operation always submits its instance execution, and the execution instance is recorded in the instance of the running record;
    // The main instance must be delivered via pulonia.run.submit when the sub-instance is running, and the sub-instance will submit it locally.
}
