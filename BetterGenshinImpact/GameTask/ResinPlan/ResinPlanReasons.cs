namespace BetterGenshinImpact.GameTask.ResinPlan;

/// <summary>
/// Reason codes specific to physical strength programs; use SoloTaskReasons for general reasons (such as insufficient resin, invalid parameters).
/// </summary>
public static class ResinPlanReasons
{
    /// <summary>Failed to read the current resin quantity and no resin was consumed. </summary>
    public const string ResinUnknown = "resin_unknown";

    /// <summary>The upper limit of physical strength usage has been reached. </summary>
    public const string BudgetReached = "budget_reached";

    /// <summary>The usable essence is less than one part or the concentration has reached the holding limit, so there is no need to synthesize it. </summary>
    public const string CraftNotNeeded = "craft_not_needed";

    /// <summary>The remaining resin has no tasks to undertake: no alternative secret realm has been set. </summary>
    public const string NoFallbackDomain = "no_fallback_domain";

    /// <summary>The subtask threw an unhandled exception (e.g. promotion guide identification failed). </summary>
    public const string TaskException = "task_exception";

    /// <summary>There is resin but there is no reward this time. For example, there is no demand for the development plan and other tasks have not been started. </summary>
    public const string NothingClaimed = "nothing_claimed";

    /// <summary>The double times for the Shifting Event have been used up today and will no longer be collected separately. </summary>
    public const string EventClaimsUsedUp = "event_claims_used_up";

    /// <summary>The sub-tasks corresponding to the activity are not enabled. For example, the automatic Leyline Flower needs to be enabled for Leyline Shifting. </summary>
    public const string EventTaskDisabled = "event_task_disabled";

    /// <summary>There is no consecrated secret realm available for Consecrated Movement: the alternative secret realm is empty or not a consecrated secret realm. </summary>
    public const string EventDomainMissing = "event_domain_missing";

    /// <summary>Resin will be used first during the disorder outbreak period and will not be implemented at this stage. </summary>
    public const string StygianBurst = "stygian_burst";
}
