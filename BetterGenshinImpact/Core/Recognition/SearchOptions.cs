using OpenCvSharp;

namespace BetterGenshinImpact.Core.Recognition;

/// <summary>
/// See the runtime options for canvas anchored search to control how the base search box, responsive anchors, and the final area expand.
/// </summary>
public class SearchOptions
{
    /// <summary>
    /// Search for anchor points. When the aspect ratio of the input image and the reference image are inconsistent, determine which side the scaled reference canvas will be attached to.
    /// This scaling rule needs to be consistent with the layout scaling rules of the UI to be matched at different resolutions.
    /// </summary>
    public SearchAnchorMode AnchorMode { get; set; } = SearchAnchorMode.Auto;

    /// <summary>
    /// References an independent search box in the canvas coordinate system.
    /// If not specified, <see cref="RecognitionObject.ReferenceBoundingBox"/> is used as the base search box;
    /// Once specified, it will be transformed to the current screenshot coordinate system using the same scaling and anchoring rules as the reference bounding box.
    /// </summary>
    public Rect? ReferenceSearchBox { get; set; }

    /// <summary>
    /// The additional pixel size to extend beyond the base search box, Width for left and right, Height for top and bottom.
    /// If not specified, the default extension will be 10px on all sides.
    /// When <see cref="ExpandPercent"/> has a value, this attribute does not take effect.
    /// </summary>
    public Size? ExpandSize { get; set; }

    /// <summary>
    /// The four-sided expansion ratio calculated based on the width and height of the current screenshot.
    /// Multiply the current screenshot width on the left and right, and multiply the current screenshot height on the top and bottom respectively; for example, 0.05 means 5%.
    /// This property takes precedence over <see cref="ExpandSize"/>, explicitly setting the all-zero scale turns off the default 10px expansion.
    /// </summary>
    public SearchExpandRatio? ExpandPercent { get; set; }
}

/// <summary>
/// The expansion ratio of the four sides of the search area, the attribute order is consistent with the order of the four parameters of XAML <c>Thickness</c>:
/// Left, Top, Right, Bottom. All values ​​are decimal proportions that are directly involved in the calculation, for example 0.05 means 5%.
/// </summary>
/// <param name="Left">The left expansion ratio, based on the current screenshot width. </param>
/// <param name="Top">The upper side expansion ratio, based on the current screenshot height. </param>
/// <param name="Right">The expansion ratio on the right side is based on the current screenshot width. </param>
/// <param name="Bottom">The lower side expansion ratio, based on the current screenshot height. </param>
public readonly record struct SearchExpandRatio(
    double Left,
    double Top,
    double Right,
    double Bottom)
{
    /// <summary>
    /// Determine whether the proportions of the four sides are finite and non-negative numbers.
    /// Ratios greater than 1 are legal, and the final search area will be cropped to the screenshot boundaries.
    /// </summary>
    public bool IsValid => double.IsFinite(Left) && Left >= 0
                           && double.IsFinite(Top) && Top >= 0
                           && double.IsFinite(Right) && Right >= 0
                           && double.IsFinite(Bottom) && Bottom >= 0;
}

/// <summary>
/// Reference search anchoring method.
/// When the element is on the right/bottom side of the canvas, it usually uses right/bottom anchoring, and when the element is on the left/top side, it usually uses left/top anchoring;
/// Centered elements use center anchoring and scale according to the center of the canvas plus an offset.
/// Auto is used to simulate the responsive layout of the game UI, selecting horizontal and vertical anchors based on the area where the reference bounding box is located.
/// </summary>
public enum SearchAnchorMode
{
    /// <summary>
    /// Simulates a responsive layout of the game UI by 0.4/0.6 partition at the center of the reference bounding box.
    /// </summary>
    Auto,

    /// <summary>The reference canvas fits the upper left side of the current screenshot. </summary>
    TopLeft,

    /// <summary>The reference canvas fits the upper right side of the current screenshot. </summary>
    TopRight,

    /// <summary>The reference canvas fits the lower left side of the current screenshot. </summary>
    BottomLeft,

    /// <summary>The reference canvas fits the lower right side of the current screenshot. </summary>
    BottomRight,

    /// <summary>The reference canvas is centered horizontally and vertically in the current screenshot. </summary>
    Center
}
