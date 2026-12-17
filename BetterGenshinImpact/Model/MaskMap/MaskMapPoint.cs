using System.Collections.Generic;

namespace BetterGenshinImpact.Model.MaskMap;

public class MaskMapPoint
{
    public string Id { get; set; } = string.Empty;
    public double X { get; set; }
    public double Y { get; set; }
    
    /// <summary>
    /// Coordinates X in the game
    /// </summary>
    public double GameX { get; set; }
    
    /// <summary>
    /// Coordinate Y in the game
    /// </summary>
    public double GameY { get; set; }
    
    /// <summary>
    /// The coordinates of the 2048-level game image map X
    /// </summary>
    public double ImageX { get; set; }
    
    /// <summary>
    /// Coordinates Y of the 2048-level game image map
    /// </summary>
    public double ImageY { get; set; }
    
    public string LabelId { get; set; } = string.Empty;

    public List<MaskMapLink> VideoUrls { get; set; } = new();

    public bool IsHidden { get; set; }

    public bool Contains(double px, double py)
    {
        return px >= X - MaskMapPointStatic.Width / 2 && px <= X + MaskMapPointStatic.Width / 2 &&
               py >= Y - MaskMapPointStatic.Height / 2 && py <= Y + MaskMapPointStatic.Height / 2;
    }
}

public class MaskMapPointStatic
{
    public static readonly int Width = 32;

    public static readonly int Height = 32;
}
