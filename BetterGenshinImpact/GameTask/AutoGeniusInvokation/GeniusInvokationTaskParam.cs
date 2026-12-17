using BetterGenshinImpact.GameTask.Model;

namespace BetterGenshinImpact.GameTask.AutoGeniusInvokation;

/// <summary>
/// Automatic Seven Saints Summoning Mission Parameters
/// </summary>
public class GeniusInvokationTaskParam : BaseTaskParam
{
    /// <summary>
    /// Create parameters for an empty policy for use by JSON deserialization and default parameters
    /// </summary>
    public GeniusInvokationTaskParam() : base(null)
    {
    }

    /// <summary>
    /// Create parameters using specified policy text
    /// </summary>
    /// <param name="strategyContent">Seven Saints Summoning Strategy Text</param>
    public GeniusInvokationTaskParam(string strategyContent) : base(null)
    {
        this.StrategyContent = strategyContent;
    }

    /// <summary>
    /// Seven Saints summoning strategy text (the complete content of the strategy file); when it is empty, the task return parameter is invalid
    /// </summary>
    public string StrategyContent { get; set; } = "";
}
