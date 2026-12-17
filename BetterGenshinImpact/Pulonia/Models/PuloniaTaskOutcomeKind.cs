namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// The degree of business completion of the task action; the end of execution does not mean that the game side effects have been confirmed.
/// </summary>
public enum PuloniaTaskOutcomeKind
{
    /// <summary>
    /// The action and its declaration of completion of the contract have been confirmed.
    /// </summary>
    Succeeded,

    /// <summary>
    /// The executor has ended normally, but there is not enough evidence to confirm the game side effects.
    /// </summary>
    ExecutedUnverified,

    /// <summary>
    /// Only some side effects have been confirmed, and the remaining work remains unfinished.
    /// </summary>
    PartiallySucceeded,

    /// <summary>
    /// Action execution failed.
    /// </summary>
    Failed,

    /// <summary>
    /// The action was cancelled.
    /// </summary>
    Cancelled,

    /// <summary>
    /// The action was skipped due to conditions or quota restrictions.
    /// </summary>
    Skipped,

    /// <summary>
    /// The action may have produced side effects, requiring manual or capability verification.
    /// </summary>
    NeedsAttention
}
