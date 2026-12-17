namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// The summary status of a certain node subtree (such as a row in a one-stop list) in a run is only used for display and is not persisted or involved in execution judgment.
/// </summary>
public enum PuloniaTaskSubtreeStatus
{
    /// <summary>There are no related runs or there are no results yet for this subtree. </summary>
    NotRun,

    /// <summary>Run the node still executing in this subtree. </summary>
    Running,

    /// There were failed or timed-out attempts within the <summary> subtree. </summary>
    Failed,

    /// There are pending or unverified attempts in the <summary> subtree, and the game status needs to be checked. </summary>
    NeedsVerification,

    /// All attempts in the <summary> subtree have been executed. </summary>
    Completed,

    /// <summary>Has results but is neither fully completed nor failed, such as being skipped or stopped. </summary>
    SkippedOrStopped
}
