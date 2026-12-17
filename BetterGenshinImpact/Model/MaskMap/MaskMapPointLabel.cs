using System;
using System.Collections.Generic;
using System.Drawing;

namespace BetterGenshinImpact.Model.MaskMap;

/// <summary>
/// Point type label
/// </summary>
public class MaskMapPointLabel
{
    public string LabelId { get; set; } = string.Empty;

    public IReadOnlyList<string> LabelIds { get; set; } = Array.Empty<string>();

    public string ParentId { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;
    
    public string IconUrl { get; set; } = string.Empty;

    public int PointCount { get; set; }

    public IReadOnlyList<MaskMapPointLabel> Children { get; set; } = Array.Empty<MaskMapPointLabel>();
    
    /// <summary>
    /// Color (used if there is no picture, randomly generated if empty)
    /// </summary>
    public Color? Color { get; set; }
}
