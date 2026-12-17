using System;
using OpenCvSharp;

namespace BetterGenshinImpact.Core.Recognition.OpenCv.FeatureMatch;

/// <summary>The transformation from the query graph to the training graph obtained by one feature matching takes the value near the center of the query graph. </summary>
/// <param name="Center">Query the position of the center of the graph in the training graph. </param>
/// <param name="AxisX">Displacement of the training image corresponding to 1 pixel to the right of the query image. </param>
/// <param name="AxisY">Displacement of the training image corresponding to 1 pixel downward from the query image. </param>
/// <param name="InlierCount">RANSAC points within. </param>
internal readonly record struct FeatureTransform(Point2f Center, Point2f AxisX, Point2f AxisY, int InlierCount)
{
    /// <summary>Query the number of training image pixels corresponding to each pixel of the query image, and take the average value in the two directions. </summary>
    public float Scale => (AxisX.X + AxisY.Y) / 2;

    /// <summary>Whether there is only translation and proportional scaling: the direction is positive, there is no rotation, and the horizontal and vertical scaling are consistent. </summary>
    /// <param name="tolerance">Allowable deviation, relative scaling ratio. </param>
    public bool IsUniformScale(float tolerance)
    {
        var limit = Scale * tolerance;
        return float.IsFinite(Center.X) && float.IsFinite(Center.Y) && limit > 0 &&
               Math.Abs(AxisX.X - AxisY.Y) <= limit &&
               Math.Abs(AxisX.Y) <= limit &&
               Math.Abs(AxisY.X) <= limit;
    }
}
