using BetterGenshinImpact.GameTask.Model;

namespace BetterGenshinImpact.GameTask.AutoWood;

/// <summary>
/// Automatic logging task parameters
/// </summary>
public class WoodTaskParam : BaseTaskParam
{
    /// <summary>
    /// Total number of rounds of logging, default 9999 (considered as unlimited)
    /// </summary>
    public int WoodRoundNum { get; set; } = 9999;

    /// <summary>
    /// The upper limit of the quantity of each type of wood, default 9999 (considered as unlimited)
    /// </summary>
    public int WoodDailyMaxCount { get; set; } = 9999;

    /// <summary>
    /// Create parameters with default values ​​for use with JSON deserialization and default parameters
    /// </summary>
    public WoodTaskParam() : base(null)
    {
    }

    /// <summary>
    /// Create parameters using the specified number of rounds and upper limit of quantity; passing 0 is considered unlimited
    /// </summary>
    /// <param name="woodRoundNum">The total number of logging rounds, 0 means 9999</param>
    /// <param name="woodDailyMaxCount">The upper limit of wood quantity, 0 or not less than 9999 means 9999</param>
    public WoodTaskParam(int woodRoundNum, int woodDailyMaxCount) : base(null)
    {
        WoodRoundNum = woodRoundNum;
        if (woodRoundNum == 0)
        {
            WoodRoundNum = 9999;
        }

        WoodDailyMaxCount = woodDailyMaxCount;
        if (WoodDailyMaxCount is 0 or >= 9999) WoodDailyMaxCount = 9999;
    }
}
