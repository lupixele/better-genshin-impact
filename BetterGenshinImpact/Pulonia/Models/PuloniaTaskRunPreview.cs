using System;
using System.Collections.Generic;
using System.Linq;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// Run the prediction result of a leaf node in the preview.
/// </summary>
public enum PuloniaTaskPreviewOutcome
{
    /// <summary>Estimated execution. </summary>
    Execute,

    /// <summary>The node itself or an ancestor is down. </summary>
    Disabled,

    /// <summary>Route still in CD, skipped. </summary>
    CoolingDown,

    /// <summary>The one-time route was successfully executed and skipped. </summary>
    Completed,

    /// <summary> is the same file as the previous node this time, and will be skipped after the previous one is successful. </summary>
    RepeatedInRun
}

/// <summary>
/// Run a leaf node in the preview.
/// </summary>
public sealed class PuloniaTaskRunPreviewItem
{
    /// <summary>The node address in the snapshot. </summary>
    public required string TaskAddress { get; init; }

    /// <summary>Node name. </summary>
    public required string Name { get; init; }

    /// <summary>Task type. </summary>
    public required string TaskType { get; init; }

    /// <summary>Prediction results. </summary>
    public required PuloniaTaskPreviewOutcome Outcome { get; init; }

    /// <summary>Fixed refresh rules for map tracking nodes; other types are empty. </summary>
    public PuloniaRouteRefreshRule? Rule { get; init; }

    /// <summary>The map tracking node determines the route CD status based on the current time and the completion record of the preview account; other types are empty. </summary>
    public PuloniaRouteCooldownStatus? Cooldown { get; init; }

    /// <summary> is predicted to be the node name of the same file in the previous repetition. </summary>
    public string? RepeatedTaskName { get; init; }
}

/// <summary>
/// Item-by-item predictions for a run based on the current configuration of the plan; read-only, not queued, and not written to the running status.
/// </summary>
/// <param name="PlanName">Plan name. </param>
/// <param name="AccountId">The account ID of the completed record of reading this prediction. </param>
/// <param name="AccountName">The name of this account. </param>
/// <param name="AccountNotice">Instructions when the account is not selected according to the plan settings (for example, the current account in this example is not determined, and the first account list is returned); it is empty when it is selected normally. </param>
/// <param name="ServerUtcOffsetMinutes">Determine the server offset used by Riqie (the server time zone of the account), in minutes. </param>
/// <param name="PreparedAt">Prediction time. </param>
/// <param name="Items">Leaf nodes arranged in execution order. </param>
public sealed record PuloniaTaskRunPreview(string PlanName, string AccountId, string AccountName, string? AccountNotice,
    int ServerUtcOffsetMinutes, DateTimeOffset PreparedAt, IReadOnlyList<PuloniaTaskRunPreviewItem> Items)
{
    /// <summary>The number of nodes expected to be executed. </summary>
    public int ExecuteCount => Items.Count(item => item.Outcome == PuloniaTaskPreviewOutcome.Execute);

    /// <summary>The number of nodes expected to be skipped due to route CD, including this repetition. </summary>
    public int CooldownSkipCount => Items.Count(item => item.Outcome is PuloniaTaskPreviewOutcome.CoolingDown
        or PuloniaTaskPreviewOutcome.Completed or PuloniaTaskPreviewOutcome.RepeatedInRun);

    /// <summary>The number of map tracking nodes expected to be executed but not recognized by the refresh rule. </summary>
    public int UnmatchedCount => Items.Count(item => item.Outcome == PuloniaTaskPreviewOutcome.Execute
        && item.Cooldown?.State == PuloniaRouteCooldownState.Unmatched);
}
