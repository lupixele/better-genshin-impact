using System.Windows;

namespace BetterGenshinImpact.Core.Mask;

/// <summary>
/// The status entrance (business side) of the mask window map point area. Thread safe, returns immediately
/// </summary>
public interface IMaskWindowMapState
{
    /// <summary>
    /// If the field is null, it means no modification; multiple calls are merged into a snapshot
    /// </summary>
    void Update(bool? isInBigMap = null, Rect? bigMapViewport = null, Rect? miniMapViewport = null);

    /// <summary>
    /// Exit the large map and clear both viewports. Called when the mission starts and the map mask is closed
    /// </summary>
    void Reset();
}

/// <summary>
/// Immutable snapshot of map point area
/// </summary>
/// <param name="IsInBigMap">Is it in the big map interface</param>
/// <param name="BigMapViewport">Large map viewport (level 2048 map coordinates), empty rectangle means not displayed</param>
/// <param name="MiniMapViewport">Mini map viewport, empty rectangle means not displayed </param>
public sealed record MaskWindowMapSnapshot(bool IsInBigMap, Rect BigMapViewport, Rect MiniMapViewport)
{
    public static MaskWindowMapSnapshot Empty { get; } = new(false, default, default);
}
