namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// Pulonia request run status from queued to completed.
/// </summary>
public enum PuloniaTaskRunStatus
{
    /// <summary>
    /// Fixed running snapshot, waiting for serial coordinator execution.
    /// </summary>
    Queued,

    /// <summary>
    /// The task node in the snapshot is being executed.
    /// </summary>
    Running,

    /// <summary>
    /// A cancellation request has been received and is waiting for the current executor to release resources.
    /// </summary>
    Cancelling,

    /// <summary>
    /// All nodes that should be executed have succeeded or continued according to the policy.
    /// </summary>
    Succeeded,

    /// <summary>
    /// The node failed or an error occurred in the execution infrastructure.
    /// </summary>
    Failed,

    /// <summary>
    /// Exit of the current executor and completion of cancellation has been confirmed.
    /// </summary>
    Cancelled,

    /// <summary>
    /// The total planned run time has been exhausted and the current executor exit has been confirmed.
    /// </summary>
    TimedOut,

    /// <summary>
    /// The application is still executing when it exits or crashes, and it cannot be inferred whether side effects occurred.
    /// </summary>
    Interrupted,

    /// <summary>
    /// There are pending side effects that require manual or competency verification before safe continuation.
    /// </summary>
    NeedsAttention,

    /// <summary>The automatic request exceeded the latest start time and the executor was not started. </summary>
    Expired
}
