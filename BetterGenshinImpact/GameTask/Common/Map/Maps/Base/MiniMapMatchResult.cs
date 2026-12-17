using OpenCvSharp;

namespace BetterGenshinImpact.GameTask.Common.Map.Maps.Base;

/// <summary>
/// The same successful minimap positioning result is shared by SIFT and template matching.
/// In addition to the coordinates, the hit layer is also saved for the navigation instance to filter candidate layers in the next frame.
/// </summary>
/// <param name="ImagePosition">The coordinates of the positioning center on the scene’s native image. </param>
/// <param name="LayerScale">The number of layer image pixels corresponding to each game unit. A match without layer scale returns null. </param>
internal sealed record MiniMapMatchResult(Point2f ImagePosition, float? LayerScale)
{
    /// The map to which <summary> belongs, used to prevent coordinates from being reused across maps. It is null when only coordinates are provided externally. </summary>
    public MapTypes? MapType { get; init; }

    /// <summary>The stable identifier of the hit layer, empty when unknown. </summary>
    public string LayerId { get; init; } = string.Empty;

    /// <summary>The identification of the group to which the hit layer belongs, empty if unknown. </summary>
    public string LayerGroupId { get; init; } = string.Empty;

    /// <summary>The name of the hit layer used for log display, empty if unknown. </summary>
    public string LayerName { get; init; } = string.Empty;

    /// <summary>Hit the floor of the floor. Floors in the same group share the background. The floor hit by SIFT is only used as a search prompt for the next frame and is not guaranteed to be accurate. </summary>
    public int Floor { get; init; }

    /// <summary>Whether the layer created by the grouped layered list was hit. </summary>
    public bool IsGroupLayer { get; init; }
}
