namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// The purpose tag of the task plan is only used for interface belonging grouping and does not participate in execution logic.
/// </summary>
public enum PuloniaTaskPlanPurpose
{
    /// <summary>
    /// Default usage for normal plans, old files and new plans.
    /// </summary>
    General = 0,

    /// <summary>
    /// One-stop plan, created and managed by one-stop interface.
    /// </summary>
    OneDragon = 1
}
