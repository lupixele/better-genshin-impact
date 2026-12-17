namespace BetterGenshinImpact.GameTask.SoloTask;

/// <summary>
/// Task result type. Cancellation is not a result and is represented by OperationCanceledException.
/// </summary>
public enum SoloTaskResultKind
{
    /// <summary>
    /// Completed, and completion confirmed.
    /// </summary>
    Succeeded,

    /// <summary>
    /// The procedure ended normally, but no side effects were confirmed.
    /// </summary>
    Unverified,

    /// <summary>
    /// Only some side effects have been confirmed.
    /// </summary>
    Partial,

    /// <summary>
    /// If the business fails, a reason code must be included.
    /// </summary>
    Failed,

    /// <summary>
    /// If the condition is not met, it is not executed.
    /// </summary>
    Skipped
}
