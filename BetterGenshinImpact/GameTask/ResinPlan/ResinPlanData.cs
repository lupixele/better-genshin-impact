using System.Collections.Generic;
using BetterGenshinImpact.GameTask.Common.Resin;
using BetterGenshinImpact.GameTask.SoloTask;

namespace BetterGenshinImpact.GameTask.ResinPlan;

/// <summary>
/// Result data of the physical strength plan: all rewards obtained by consuming resin this time, total resin usage, budget and records of each stage.
/// </summary>
public sealed class ResinPlanData
{
    /// <summary>The combined results of rewards recognized in all stages. </summary>
    public RewardSummary Rewards { get; set; } = new();

    /// <summary>The total resin usage in all stages; the number of awards received and various types of consumption are the sum of each stage. </summary>
    public ResinUsageReport Resin { get; set; } = new();

    /// <summary>Budget and starting holdings. </summary>
    public ResinPlanBudgetReport Budget { get; set; } = new();

    /// <summary>Activity recognized in the preparation phase; null when activity recognition is not performed. </summary>
    public ResinPlanEventReport? Events { get; set; }

    /// <summary>Stage records arranged in order of execution. </summary>
    public List<ResinPlanStep> Steps { get; set; } = [];
}

/// <summary>
/// Budget report for physical strength program.
/// </summary>
public sealed class ResinPlanBudgetReport
{
    /// <summary>The most points consumed this time; 0 means all. </summary>
    public int MaxResin { get; set; }

    /// <summary>The original resin at the beginning. </summary>
    public int StartOriginal { get; set; }

    /// <summary>The concentrated resin at the beginning; null if the quantity is not recognized. </summary>
    public int? StartCondensed { get; set; }

    /// <summary>The total points consumed for this award (original points plus 60 points for each concentrate). </summary>
    public int SpentPoints { get; set; }

    /// <summary>The number of concentrated resin parts synthesized this time. </summary>
    public int CraftedCondensed { get; set; }
}
