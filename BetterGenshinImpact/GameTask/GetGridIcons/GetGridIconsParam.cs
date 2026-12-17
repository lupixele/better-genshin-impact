using BetterGenshinImpact.GameTask.Model.GameUI;

namespace BetterGenshinImpact.GameTask.GetGridIcons;

/// <summary>
/// Parameters for intercepting item icon tasks.
/// </summary>
public class GetGridIconsParam
{
    /// <summary>
    /// Grid interface to capture the icon.
    /// </summary>
    public GridScreenName GridName { get; set; } = GridScreenName.Weapons;

    /// <summary>
    /// Whether to use star rating as file name suffix.
    /// </summary>
    public bool StarAsSuffix { get; set; }

    /// <summary>
    /// The maximum number of intercepted icons, empty means no limit.
    /// </summary>
    public int? MaxNumToGet { get; set; }
}
