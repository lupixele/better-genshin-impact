using System;
using System.Windows;

namespace BetterGenshinImpact.GameTask.SkillCd;

/// <summary>
/// The layout of the skill CD timer: use the 4 character avatars in the sidebar as anchor points, and calculate the timer position according to user offset and scaling.
/// The coordinate unit is determined by the caller (capture pixel or mask window unit), as long as the incoming screen size is in the same unit.
/// Drawing at runtime and drag preview in edit mode share this calculation to ensure that the positions of the two are consistent.
/// </summary>
public static class SkillCdOverlayLayout
{
    /// <summary>
    /// Number of team slots
    /// </summary>
    public const int SlotCount = 4;

    /// <summary>
    /// The distance from the center of the avatar to the right edge of the screen in 1080P. The sidebar is aligned to the right, consistent with AutoFightAssets.AvatarSideIconRectList (155 - 76 / 2)
    /// </summary>
    private const double AvatarCenterRightOffset = 117;

    /// <summary>
    /// The center ordinate and slot spacing of the first slot under 1080P are taken from the serial number white block of AutoFightAssets.AvatarIndexRectList (256 + 24 / 2, spacing 96)
    /// </summary>
    private const double FirstSlotCenterY = 268;
    private const double SlotSpacing = 96;

    /// <summary>
    /// Timer size at 1080P, 1x zoom
    /// </summary>
    private const double BadgeWidth = 74;
    private const double BadgeHeight = 36;

    /// <summary>
    /// Default offset: The timer center is 250 pixels left of the center of the avatar, away from the character name and elemental burst ready icon (similar to the old default abscissa position of 1520)
    /// </summary>
    public const double DefaultOffsetX = -250;
    public const double DefaultOffsetY = 0;

    /// <summary>
    /// Adjustable range (1080P pixels): horizontally from the center of the avatar to 300 pixels to its left side, vertically no more than half the slot spacing to avoid confusion with adjacent characters
    /// </summary>
    public const double MinOffsetX = -300;
    public const double MaxOffsetX = 0;
    public const double MinOffsetY = -40;
    public const double MaxOffsetY = 40;

    /// <summary>
    /// Timer zoom range
    /// </summary>
    public const double MinScale = 0.6;
    public const double MaxScale = 2.0;

    /// <summary>
    /// Calculate the range of 4 timers
    /// </summary>
    /// <param name="area">Game screen size</param>
    /// <param name="offsetX">Lateral offset of the timer center relative to the avatar center (1080P pixels) </param>
    /// <param name="offsetY">Vertical offset of the timer center relative to the avatar center (1080P pixels) </param>
    /// <param name="scale">Timer scaling</param>
    public static Rect[] GetBadgeRects(Size area, double offsetX, double offsetY, double scale)
    {
        var rects = new Rect[SlotCount];
        var ratio = GetRatio(area);
        if (ratio <= 0)
        {
            return rects;
        }

        var width = BadgeWidth * ClampScale(scale) * ratio;
        var height = BadgeHeight * ClampScale(scale) * ratio;
        var centerX = area.Width - (AvatarCenterRightOffset - ClampOffsetX(offsetX)) * ratio;
        for (var i = 0; i < SlotCount; i++)
        {
            var centerY = (FirstSlotCenterY + SlotSpacing * i + ClampOffsetY(offsetY)) * ratio;
            rects[i] = new Rect(centerX - width / 2, centerY - height / 2, width, height);
        }

        return rects;
    }

    /// <summary>
    /// The overall enclosing rectangle of the four timers is used as a drag area in editing mode.
    /// </summary>
    public static Rect GetGroupBounds(Size area, double offsetX, double offsetY, double scale)
    {
        var rects = GetBadgeRects(area, offsetX, offsetY, scale);
        var bounds = rects[0];
        for (var i = 1; i < rects.Length; i++)
        {
            bounds.Union(rects[i]);
        }

        return bounds;
    }

    /// <summary>
    /// The overall movable range of the timer (the union of the surrounding rectangles when the offset reaches the upper and lower limits)
    /// </summary>
    public static Rect GetDragArea(Size area, double scale)
    {
        var bounds = GetGroupBounds(area, MinOffsetX, MinOffsetY, scale);
        bounds.Union(GetGroupBounds(area, MaxOffsetX, MaxOffsetY, scale));
        return bounds;
    }

    /// <summary>
    /// The offset is calculated back from the upper left corner of the enclosing rectangle after dragging. The result is limited to the adjustable range and retained to one decimal place.
    /// </summary>
    public static (double OffsetX, double OffsetY) ToOffset(Size area, Point groupTopLeft, double scale)
    {
        var ratio = GetRatio(area);
        if (ratio <= 0)
        {
            return (DefaultOffsetX, DefaultOffsetY);
        }

        var origin = GetGroupBounds(area, 0, 0, scale).TopLeft;
        var offsetX = Math.Round((groupTopLeft.X - origin.X) / ratio, 1);
        var offsetY = Math.Round((groupTopLeft.Y - origin.Y) / ratio, 1);
        return (ClampOffsetX(offsetX), ClampOffsetY(offsetY));
    }

    /// <summary>
    /// The lateral offset is limited to the adjustable range, and illegal values ​​return to the default value.
    /// </summary>
    public static double ClampOffsetX(double value)
    {
        return double.IsFinite(value) ? Math.Clamp(value, MinOffsetX, MaxOffsetX) : DefaultOffsetX;
    }

    /// <summary>
    /// The vertical offset is limited to the adjustable range, and illegal values ​​return to the default value.
    /// </summary>
    public static double ClampOffsetY(double value)
    {
        return double.IsFinite(value) ? Math.Clamp(value, MinOffsetY, MaxOffsetY) : DefaultOffsetY;
    }

    /// <summary>
    /// Zoom is limited to the adjustable range, illegal values ​​fall back to 1x
    /// </summary>
    public static double ClampScale(double value)
    {
        return double.IsFinite(value) ? Math.Clamp(value, MinScale, MaxScale) : 1.0;
    }

    /// <summary>
    /// The picture is scaled relative to 1080P, consistent with SystemInfo.ScaleTo1080PRatio (take the smaller value of the aspect ratio)
    /// </summary>
    private static double GetRatio(Size area)
    {
        if (area.Width <= 0 || area.Height <= 0 || !double.IsFinite(area.Width) || !double.IsFinite(area.Height))
        {
            return 0;
        }

        return Math.Min(area.Width / 1920d, area.Height / 1080d);
    }
}
