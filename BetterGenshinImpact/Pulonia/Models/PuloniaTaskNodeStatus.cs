namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// The resulting status of an execution attempt by a single prepare node.
/// </summary>
public enum PuloniaTaskNodeStatus
{
    /// <summary>
    /// The node is not executing because it or an ancestor is down.
    /// </summary>
    Skipped,

    /// <summary>
    /// The executor returns a successful result.
    /// </summary>
    Succeeded,

    /// <summary>
    /// The executor returns a failure result or throws an exception.
    /// </summary>
    Failed,

    /// <summary>
    /// The node is canceled along with the run, and resource cleanup has been completed.
    /// </summary>
    Cancelled,

    /// <summary>
    /// The node execution has exceeded its own time limit and has completed resource cleanup.
    /// </summary>
    TimedOut,

    /// <summary>
    /// The node may have produced side effects, but there are no confirmable results in the status file.
    /// </summary>
    NeedsAttention
}
