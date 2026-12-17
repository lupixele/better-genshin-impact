using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using BetterGenshinImpact.Core.Mask;

namespace BetterGenshinImpact.View.Mask;

/// <summary>
/// Numerical logo preview: Demonstrates the appearance of the logo as a sample numerical value in mask editing mode, using the same drawing implementation as the runtime drawing layer.
/// The scope of the logo is the current unit relative to the upper left corner of this element.
/// </summary>
public sealed class MaskWindowBadgePreview : FrameworkElement
{
    public static readonly DependencyProperty BadgesProperty =
        DependencyProperty.Register(
            nameof(Badges),
            typeof(IReadOnlyList<MaskWindowDrawingBadge>),
            typeof(MaskWindowBadgePreview),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public MaskWindowBadgePreview()
    {
        IsHitTestVisible = false;
    }

    /// <summary>
    /// Logo to preview
    /// </summary>
    public IReadOnlyList<MaskWindowDrawingBadge>? Badges
    {
        get => (IReadOnlyList<MaskWindowDrawingBadge>?)GetValue(BadgesProperty);
        set => SetValue(BadgesProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var badges = Badges;
        if (badges == null || badges.Count == 0)
        {
            return;
        }

        // Consistent with the drawing layer: thin lines are converted to units of this layer according to DIP
        var metrics = MaskWindowLayerMetrics.From(this);
        var pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        foreach (var badge in badges)
        {
            MaskWindowBadgeRenderer.Draw(dc, badge, badge.Bounds, metrics.DipToUnit, pixelsPerDip);
        }
    }
}
