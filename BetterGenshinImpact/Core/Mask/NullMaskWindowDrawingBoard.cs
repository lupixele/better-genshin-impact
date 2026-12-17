using System.Collections.Generic;

namespace BetterGenshinImpact.Core.Mask;

/// <summary>
/// Empty implementation, used for single testing and Regions not hanging under the screenshot area
/// </summary>
public sealed class NullMaskWindowDrawingBoard : IMaskWindowDrawingBoard
{
    public static NullMaskWindowDrawingBoard Instance { get; } = new();

    private NullMaskWindowDrawingBoard()
    {
    }

    public void Set(MaskWindowDrawingGroup group, IReadOnlyList<MaskWindowDrawingShape>? shapes)
    {
    }

    public void Clear(MaskWindowDrawingGroup group)
    {
    }

    public void ClearAll()
    {
    }
}
