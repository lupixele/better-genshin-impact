namespace BetterGenshinImpact.GameTask.SoloTask;

/// <summary>
/// Universal reason code. Reason codes are fixed once issued; reason codes that belong only to a task are defined next to that task class.
/// </summary>
public static class SoloTaskReasons
{
    /// <summary>The resin allowed at the beginning was insufficient to claim the prize once, and the challenge was not executed. </summary>
    public const string ResinExhausted = "resin_exhausted";

    /// <summary>
    /// Parameters do not meet business requirements.
    /// </summary>
    public const string InvalidParameter = "invalid_parameter";

    /// <summary>
    /// Combat strategy is non-existent.
    /// </summary>
    public const string StrategyNotFound = "strategy_not_found";

    /// <summary>
    /// Did not enter the target interface.
    /// </summary>
    public const string PageNotReached = "page_not_reached";

    /// <summary>
    /// The game environment has stopped.
    /// </summary>
    public const string RuntimeStopped = "runtime_stopped";

    /// <summary>
    /// It ends after reaching the maximum number of times or time.
    /// </summary>
    public const string LimitReached = "limit_reached";
}
