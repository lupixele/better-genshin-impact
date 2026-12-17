using System;
using OpenCvSharp;

namespace BetterGenshinImpact.Core.Recognition.OpenCv.TemplateMatch;

public static class SubPixMatch
{
    private static readonly Mat Features = Mat.FromPixelData(6, 9, MatType.CV_64F, new double[,]
    {
        {1/6.0, -(1/3.0), 1/6.0, 1/6.0, -(1/3.0), 1/6.0, 1/6.0, -(1/3.0), 1/6.0},
        {1/6.0, 1/6.0, 1/6.0, -(1/3.0), -(1/3.0), -(1/3.0), 1/6.0, 1/6.0, 1/6.0},
        {1/4.0, 0, -(1/4.0), 0, 0, 0, -(1/4.0), 0, 1/4.0},
        {-(1/6.0), 0, 1/6.0, -(1/6.0), 0, 1/6.0, -(1/6.0), 0, 1/6.0},
        {-(1/6.0), -(1/6.0), -(1/6.0), 0, 0, 0, 1/6.0, 1/6.0, 1/6.0},
        {-(1/9.0), 2/9.0, -(1/9.0), 2/9.0, 5/9.0, 2/9.0, -(1/9.0), 2/9.0, -(1/9.0)}
    });

    //Read the 3x3 area around the maximum value point for quadratic fitting

    public static Point2f Fit(Mat src, Point loc)
    {
        // Parameter verification
        if (src.Empty())
            throw new Exception("The input matrix is ​​empty");
        if (src.Width < 3 || src.Height < 3)
            throw new Exception("Input matrix is ​​too small");
        if (loc.X < 0 || loc.Y < 0 || loc.X >= src.Width || loc.Y >= src.Height)
            throw new Exception("Input point is out of range");

        // Boundary constraints: ensure that the 3x3 neighborhood is valid
        var clampedX = Math.Clamp(loc.X, 1, src.Width - 2);
        var clampedY = Math.Clamp(loc.Y, 1, src.Height - 2);
        // Extract and preprocess 3x3 neighborhoods
        var neighborhoodMatrix = src[new Rect(clampedX - 1, clampedY - 1, 3, 3)]
            .Clone()
            .Reshape(0, 9); // Flatten to a 9x1 vector
        neighborhoodMatrix.ConvertTo(neighborhoodMatrix, MatType.CV_64FC1);

        // Calculate fitting coefficient
        Mat coefficientMatrix = Features * neighborhoodMatrix;
        coefficientMatrix.GetArray<double>(out var coefficients);

        // Calculate the discriminant of a quadratic equation
        var discriminant = coefficients[2] * coefficients[2] - 4 * coefficients[0] * coefficients[1];
        const double epsilon = 1e-20;
        if (Math.Abs(discriminant) < epsilon)
        {
            return loc;
        }
        // Calculate offset and constrain range
        var offsetX = (2 * coefficients[1] * coefficients[3] - coefficients[2] * coefficients[4]) / discriminant;
        var offsetY = (2 * coefficients[0] * coefficients[4] - coefficients[2] * coefficients[3]) / discriminant;
        offsetX = Math.Clamp(offsetX, -1.0, 1.0);
        offsetY = Math.Clamp(offsetY, -1.0, 1.0);
        return new Point2f((float)(offsetX + clampedX), (float)(offsetY + clampedY));
    }
}