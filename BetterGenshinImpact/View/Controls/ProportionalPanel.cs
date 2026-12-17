using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace BetterGenshinImpact.View.Controls;

/// <summary>
/// Arrange child elements horizontally, with width allocated in proportion to the attached attribute <see cref="WeightProperty"/>. Used for scenarios such as occupying proportion bars
/// </summary>
public sealed class ProportionalPanel : Panel
{
    /// <summary>
    /// The weight of the child element. The greater the weight, the more width it occupies; when all are 0, no child elements will be displayed.
    /// </summary>
    public static readonly DependencyProperty WeightProperty = DependencyProperty.RegisterAttached(
        "Weight", typeof(double), typeof(ProportionalPanel),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsParentArrange));

    /// <summary>
    /// Read the weight of child elements
    /// </summary>
    public static double GetWeight(UIElement element) => (double)element.GetValue(WeightProperty);

    /// <summary>
    /// Set the weight of child elements
    /// </summary>
    public static void SetWeight(UIElement element, double value) => element.SetValue(WeightProperty, value);

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        var height = 0d;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(availableSize);
            height = Math.Max(height, child.DesiredSize.Height);
        }

        // The width is determined by the stretching of the parent element and is not required here.
        return new Size(0, height);
    }

    /// <inheritdoc />
    protected override Size ArrangeOverride(Size finalSize)
    {
        var children = InternalChildren.Cast<UIElement>().ToList();
        var total = children.Sum(child => Math.Max(0, GetWeight(child)));
        var x = 0d;
        foreach (var child in children)
        {
            var width = total > 0 ? finalSize.Width * Math.Max(0, GetWeight(child)) / total : 0;
            child.Arrange(new Rect(x, 0, width, finalSize.Height));
            x += width;
        }

        return finalSize;
    }
}
