using BetterGenshinImpact.GameTask.Model.GameUI;

namespace BetterGenshinImpact.GameTask.GetGridIcons;

/// <summary>
/// The Grid icon identifies the parameters of the model accuracy test task.
/// </summary>
public class GridIconsAccuracyTestParam
{
    /// <summary>
    /// The Grid interface to test.
    /// </summary>
    public GridScreenName GridName { get; set; } = GridScreenName.Weapons;

    /// <summary>
    /// The maximum number of items to test, empty means no limit.
    /// </summary>
    public int? MaxNumToTest { get; set; }
}
