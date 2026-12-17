using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// Structured results returned by specific task executors.
/// </summary>
public sealed class PuloniaTaskOutcome
{
    /// <summary>
    /// The degree of business completion of this action.
    /// </summary>
    public PuloniaTaskOutcomeKind Kind { get; }

    /// <summary>
    /// Whether this action was completed successfully.
    /// </summary>
    public bool IsSuccess => Kind is PuloniaTaskOutcomeKind.Succeeded
        or PuloniaTaskOutcomeKind.ExecutedUnverified;

    /// <summary>
    /// The result reason or summary for the caller.
    /// </summary>
    public string Message { get; }

    /// <summary>
    /// A copy of the structured results shipped with the executor.
    /// </summary>
    public JObject Data { get; }

    /// <summary>
    /// Structured evidence returned by the executor along with the final result.
    /// </summary>
    public IReadOnlyList<PuloniaTaskEvidence> Evidence { get; }

    /// <summary>
    /// Machine-readable reason code from the independent task result; null on success or if no executor is provided.
    /// </summary>
    public string? ReasonCode { get; }

    /// <summary>
    /// Create immutable execution results and copy the data provided by the caller.
    /// </summary>
    public PuloniaTaskOutcome(PuloniaTaskOutcomeKind kind, string message, JObject? data = null,
        IEnumerable<PuloniaTaskEvidence>? evidence = null, string? reasonCode = null)
    {
        Kind = kind;
        Message = message;
        ReasonCode = reasonCode;
        Data = data is null ? new JObject() : (JObject)data.DeepClone();
        Evidence = new ReadOnlyCollection<PuloniaTaskEvidence>((evidence ?? []).ToArray());
    }

    /// <summary>
    /// Build successful outcomes.
    /// </summary>
    public static PuloniaTaskOutcome Success(string message, JObject? data = null,
        IEnumerable<PuloniaTaskEvidence>? evidence = null)
        => new(PuloniaTaskOutcomeKind.Succeeded, message, data, evidence);

    /// <summary>
    /// Create a result of "Execution ended but side effects not verified".
    /// </summary>
    public static PuloniaTaskOutcome ExecutedUnverified(string message, JObject? data = null,
        IEnumerable<PuloniaTaskEvidence>? evidence = null)
        => new(PuloniaTaskOutcomeKind.ExecutedUnverified, message, data, evidence);

    /// <summary>
    /// Establishing results that only confirm some of the side effects.
    /// </summary>
    public static PuloniaTaskOutcome Partial(string message, JObject? data = null,
        IEnumerable<PuloniaTaskEvidence>? evidence = null)
        => new(PuloniaTaskOutcomeKind.PartiallySucceeded, message, data, evidence);

    /// <summary>
    /// Build failure result.
    /// </summary>
    public static PuloniaTaskOutcome Failure(string message, JObject? data = null,
        IEnumerable<PuloniaTaskEvidence>? evidence = null, string? reasonCode = null)
        => new(PuloniaTaskOutcomeKind.Failed, message, data, evidence, reasonCode);
}
