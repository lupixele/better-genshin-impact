using System;
using System.Windows;
using System.Windows.Media;

namespace BetterGenshinImpact.View.Mask;

/// <summary>
/// Coordinate conversion parameters of the mask window rendering layer.
/// The rendering layer is located in the window content tree, and the outer layer may have a LayoutTransform applied by DpiAwarenessController,
/// Therefore, you cannot use VisualTreeHelper.GetDpi directly. You need to include the scaling of "this layer → window" and the scaling of "window → device" together.
/// </summary>
/// <param name="RootScaleX">Scaling of this layer unit to window DIP</param>
/// <param name="RootScaleY">Scaling of this layer unit to window DIP</param>
/// <param name="DeviceScaleX">Window DIP to physical pixel scaling </param>
/// <param name="DeviceScaleY">Window DIP to physical pixel scaling </param>
internal readonly record struct MaskWindowLayerMetrics(double RootScaleX, double RootScaleY, double DeviceScaleX, double DeviceScaleY)
{
    /// <summary>
    /// Physical pixels (capture pixels) to this layer unit
    /// </summary>
    public double PixelToUnitX => 1 / (RootScaleX * DeviceScaleX);

    public double PixelToUnitY => 1 / (RootScaleY * DeviceScaleY);

    /// <summary>
    /// Window DIP length (configuration values ​​such as line width, crosshair size, etc.) to the unit of this layer
    /// </summary>
    public double DipToUnit => 1 / RootScaleX;

    public static MaskWindowLayerMetrics From(FrameworkElement element)
    {
        var dpi = VisualTreeHelper.GetDpi(element);
        try
        {
            var source = PresentationSource.FromVisual(element);
            if (source?.CompositionTarget == null || source.RootVisual == null)
            {
                return new MaskWindowLayerMetrics(1, 1, dpi.DpiScaleX, dpi.DpiScaleY);
            }

            var toDevice = source.CompositionTarget.TransformToDevice;
            var toRoot = element.TransformToAncestor(source.RootVisual);
            var origin = toRoot.Transform(new Point(0, 0));
            var rootScaleX = (toRoot.Transform(new Point(1, 0)) - origin).Length;
            var rootScaleY = (toRoot.Transform(new Point(0, 1)) - origin).Length;
            return new MaskWindowLayerMetrics(
                Sanitize(rootScaleX),
                Sanitize(rootScaleY),
                Sanitize(toDevice.M11),
                Sanitize(toDevice.M22));
        }
        catch (InvalidOperationException)
        {
            return new MaskWindowLayerMetrics(1, 1, dpi.DpiScaleX, dpi.DpiScaleY);
        }
    }

    private static double Sanitize(double value)
    {
        return double.IsFinite(value) && value > 0 ? value : 1;
    }
}
