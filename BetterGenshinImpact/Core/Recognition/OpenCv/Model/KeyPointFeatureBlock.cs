using OpenCvSharp;
using System.Collections.Generic;

namespace BetterGenshinImpact.Core.Recognition.OpenCv.Model;

/// <summary>
/// feature block
/// Divide features by image regions
/// </summary>
public class KeyPointFeatureBlock
{
    public List<KeyPoint> KeyPointList { get; set; } = [];

    private KeyPoint[]? keyPointArray;

    public KeyPoint[] KeyPointArray
    {
        get
        {
            keyPointArray ??= [.. KeyPointList];
            return keyPointArray;
        }
    }

    /// <summary>
    /// subscript in full KeyPoint[]
    /// </summary>
    public List<int> KeyPointIndexList { get; set; } = [];

    public Mat? Descriptor;

    public int MergedCenterCellCol = -1;
    public int MergedCenterCellRow = -1;
}
