namespace BetterGenshinImpact.GameTask.Model.Area.Converter;

/// <summary>
/// scale transformation
/// </summary>
/// <param name="scale">How much magnification is required</param>
public class ScaleConverter(double scale) : INodeConverter
{
    public (int x, int y, int w, int h) ToPrev(int x, int y, int w, int h)
    {
        return ((int)(x * scale), (int)(y * scale), (int)(w * scale), (int)(h * scale));
        // return (x, y, (int)(w * scale), (int)(h * scale));
    }
}
