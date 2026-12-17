using System.Windows.Media;

namespace BetterGenshinImpact.Core.Mask;

/// <summary>
/// The global style of the mask window drawing layer, synthesized by MaskWindowViewModel from the Recognition* configuration of MaskWindowConfig
/// </summary>
/// When <param name="OverrideRecognitionStroke"> is true, the Recognition group ignores the line style that comes with the graphic and uses the following line style </param> uniformly.
/// <param name="RectStroke">Uniform line style for recognition frame</param>
/// <param name="LineStroke">Uniform line style for identification lines</param>
/// <param name="TextColor">The color used when the text does not specify a color</param>
/// <param name="TextFontSize">The font size used when the text does not specify a font size. The unit is captured pixels</param>
public sealed record MaskWindowDrawingStyle(
    bool OverrideRecognitionStroke,
    MaskWindowDrawingStroke RectStroke,
    MaskWindowDrawingStroke LineStroke,
    Color TextColor,
    double TextFontSize)
{
    public static MaskWindowDrawingStroke DefaultStroke { get; } = new(Colors.Red, 2);

    public static MaskWindowDrawingStyle Default { get; } =
        new(false, DefaultStroke, DefaultStroke, Colors.Black, 36);
}
