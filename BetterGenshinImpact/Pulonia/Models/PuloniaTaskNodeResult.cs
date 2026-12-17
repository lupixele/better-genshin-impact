using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// Read-only results of an execution attempt by a single prepare node.
/// </summary>
public sealed class PuloniaTaskNodeResult
{
    /// <summary>
    /// Stable task address in the snapshot, including reference path and repeat round.
    /// </summary>
    public string TaskAddress { get; }

    /// <summary>
    /// Snapshot pinned node name.
    /// </summary>
    public string TaskName { get; }

    /// <summary>
    /// Node task type.
    /// </summary>
    public string TaskType { get; }

    /// <summary>
    /// Number of attempts starting from 1 for this node; 0 for disabled nodes.
    /// </summary>
    public int Attempt { get; }

    /// <summary>
    /// The final state of this attempt.
    /// </summary>
    public PuloniaTaskNodeStatus Status { get; }

    /// <summary>
    /// Execution results, exceptions, cancellation or timeout reasons.
    /// </summary>
    public string Message { get; }

    /// <summary>
    /// Try the start time, using UTC.
    /// </summary>
    public DateTimeOffset StartedAt { get; }

    /// <summary>
    /// Try the end time, using UTC.
    /// </summary>
    public DateTimeOffset FinishedAt { get; }

    /// <summary>
    /// A copy of the structured results shipped with the executor.
    /// </summary>
    public JObject Data { get; }

    /// <summary>
    /// The level of business completion reported by the executor.
    /// </summary>
    public PuloniaTaskOutcomeKind OutcomeKind { get; }

    /// <summary>
    /// Structured evidence retained in this attempt.
    /// </summary>
    public IReadOnlyList<PuloniaTaskEvidence> Evidence { get; }

    /// <summary>
    /// The machine-readable reason code given by the executor; null if none.
    /// </summary>
    public string? ReasonCode { get; }

    /// <summary>
    /// Create immutable node results.
    /// </summary>
    public PuloniaTaskNodeResult(string taskAddress, string taskName, string taskType, int attempt,
        PuloniaTaskNodeStatus status, string message, DateTimeOffset startedAt, DateTimeOffset finishedAt,
        JObject? data = null, PuloniaTaskOutcomeKind? outcomeKind = null,
        IEnumerable<PuloniaTaskEvidence>? evidence = null, string? reasonCode = null)
    {
        ReasonCode = reasonCode;
        TaskAddress = taskAddress;
        TaskName = taskName;
        TaskType = taskType;
        Attempt = attempt;
        Status = status;
        Message = message;
        StartedAt = startedAt;
        FinishedAt = finishedAt;
        Data = data is null ? new JObject() : (JObject)data.DeepClone();
        OutcomeKind = outcomeKind ?? status switch
        {
            PuloniaTaskNodeStatus.Succeeded => PuloniaTaskOutcomeKind.Succeeded,
            PuloniaTaskNodeStatus.Skipped => PuloniaTaskOutcomeKind.Skipped,
            PuloniaTaskNodeStatus.Cancelled => PuloniaTaskOutcomeKind.Cancelled,
            PuloniaTaskNodeStatus.NeedsAttention => PuloniaTaskOutcomeKind.NeedsAttention,
            _ => PuloniaTaskOutcomeKind.Failed
        };
        Evidence = new ReadOnlyCollection<PuloniaTaskEvidence>((evidence ?? []).ToArray());
    }
}
