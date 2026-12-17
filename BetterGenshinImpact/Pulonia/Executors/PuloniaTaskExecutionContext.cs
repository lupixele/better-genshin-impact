using System.Diagnostics.CodeAnalysis;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Pulonia.Models;

namespace BetterGenshinImpact.Pulonia.Executors;

/// <summary>
/// A runtime context passed to a specific executor. The game node comes with the running environment of the lease record of this node, and the pure task node is null.
/// </summary>
public sealed class PuloniaTaskExecutionContext
{
    /// <summary>
    /// This run ID is in the form of <c>run_yyyyMMdd-HHmmss-xxxx</c>.
    /// </summary>
    public string RunId { get; }

    /// <summary>
    /// Full running snapshot fixed at commit time.
    /// </summary>
    public PuloniaTaskSnapshot Snapshot { get; }

    /// <summary>
    /// The number of attempts starting from 1 for the current node.
    /// </summary>
    public int Attempt { get; }

    /// <summary>
    /// Current snapshot node address.
    /// </summary>
    public string TaskAddress { get; }

    /// <summary>
    /// The running environment of this node's lease record; null for nodes that do not require a game session. Tasks within the node only use it
    /// </summary>
    public GameRuntime? Runtime { get; }

    /// <summary>
    /// The running account ID of this run (<c>account_id</c> of the run record) is determined when the run starts; it is null if it does not contain game nodes or has not yet been determined.
    /// Account-specific statistics such as the number of times a leader has received rewards use this ID.
    /// </summary>
    public string? AccountId { get; }

    /// <summary>
    /// Establish a node execution context.
    /// </summary>
    internal PuloniaTaskExecutionContext(string runId, PuloniaTaskSnapshot snapshot, int attempt,
        string taskAddress, GameRuntime? runtime, string? accountId = null)
    {
        RunId = runId;
        Snapshot = snapshot;
        Attempt = attempt;
        TaskAddress = taskAddress;
        Runtime = runtime;
        AccountId = accountId;
    }

    /// <summary>
    /// Obtain the running environment of this node for the executor to construct tasks.
    /// Returns false if there is no running environment, or it has been stopped (the screenshotter was stopped or rebind): the node fails accordingly,
    /// The next node reacquires the lease and will not quietly switch to a new operating environment.
    /// </summary>
    /// <param name="runtime">The running environment of this node; when false is returned, it is null</param>
    /// Failure reason when <param name="failureMessage"> cannot be used; null when true is returned</param>
    public bool TryGetRuntime([NotNullWhen(true)] out GameRuntime? runtime, [NotNullWhen(false)] out string? failureMessage)
    {
        if (Runtime is null)
        {
            runtime = null;
            failureMessage = "The current node does not hold a game input lease and cannot perform game tasks.";
            return false;
        }

        if (Runtime.IsStopping)
        {
            runtime = null;
            failureMessage = "The game running environment used by this node has been stopped and the current node failed; the next node will prepare the running environment again.";
            return false;
        }

        runtime = Runtime;
        failureMessage = null;
        return true;
    }
}
