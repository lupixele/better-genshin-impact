using OpenCvSharp;
using System;
using BetterGenshinImpact.GameTask.Common.BgiVision;

namespace BetterGenshinImpact.GameTask.Common.Map;

/// <summary>
/// Angle calculation in the image coordinate system with the upper left corner as the origin
/// </summary>
public class CharacterOrientation
{
    public static int Compute(Mat mat)
    {
        var splitMat = mat.Split();

        // 1. Bitwise AND of red and blue channels
        var red = new Mat(mat.Size(), MatType.CV_8UC1);
        Cv2.InRange(splitMat[0], new Scalar(250), new Scalar(255), red);
        var blue = new Mat(mat.Size(), MatType.CV_8UC1);
        Cv2.InRange(splitMat[2], new Scalar(0), new Scalar(10), blue);
        var andMat = new Mat(mat.Size(), MatType.CV_8UC1);

        Cv2.BitwiseAnd(red, blue, andMat);

        // find contours
        Cv2.FindContours(andMat, out var contours, out var hierarchy, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        Mat dst = Mat.Zeros(andMat.Size(), MatType.CV_8UC3);

        // Calculate the largest bounding rectangle

        if (contours.Length > 0)
        {
            Rect maxRect = default;
            var maxIndex = 0;
            for (int i = 0; i < contours.Length; i++)
            {
                var box = Cv2.BoundingRect(contours[i]);
                if (box.Width * box.Height > maxRect.Width * maxRect.Height)
                {
                    maxRect = box;
                    maxIndex = i;
                }
            }

            var maxContour = contours[maxIndex];

            // Calculate the perimeter of the contour
            var perimeter = Cv2.ArcLength(maxContour, true);

            // Approximate polygon fitting
            var approx = Cv2.ApproxPolyDP(maxContour, 0.08 * perimeter, true);

            // If the fitted polygon has three vertices, it is considered a triangle
            if (approx.Length == 3)
            {
                // Cut out the area where the triangle is located
                var newSrcMat = new Mat(mat, maxRect);

                // HSV threshold to remove center dart
                var hsvMat = new Mat();
                Cv2.CvtColor(newSrcMat, hsvMat, ColorConversionCodes.BGR2HSV);
                // var lowScalar = new Scalar(95, 255, 255);
                // var highScalar = new Scalar(255, 255, 255);
                var lowScalar = new Scalar(93, 155, 170);
                var highScalar = new Scalar(255, 255, 255);
                var hsvThresholdMat = new Mat();
                Cv2.InRange(hsvMat, lowScalar, highScalar, hsvThresholdMat);

                // Loop to calculate the midpoints of the three edges, and calculate the number of consecutive black pixels in all points from the midpoint to the vertex.
                var maxBlackCount = 0;
                Point correctP1 = new(), correctP2 = new();
                var offset = new Point(maxRect.X, maxRect.Y);
                for (int i = 0; i < 3; i++)
                {
                    var midPoint = Midpoint(approx[i], approx[(i + 1) % 3]);
                    var targetPoint = approx[(i + 2) % 3];

                    // All points from midpoint to vertex
                    var lineIterator = new LineIterator(hsvThresholdMat, midPoint - offset, targetPoint - offset, PixelConnectivity.Connectivity8);

                    // Count the number of consecutive black pixels
                    var blackCount = 0;
                    foreach (var item in lineIterator)
                    {
                        if (item.GetValue<Vec2b>().Item0 == 255)
                        {
                            break;
                        }

                        blackCount++;
                    }

                    if (blackCount > maxBlackCount)
                    {
                        maxBlackCount = blackCount;
                        correctP1 = midPoint; // midpoint of bottom
                        correctP2 = targetPoint; // vertex

                        // Calculate radians
                        double radians = Math.Atan2(correctP2.Y - correctP1.Y, correctP2.X - correctP1.X);

                        // Convert radians to degrees
                        double angle = radians * (180.0 / Math.PI);
                        return (int)angle;
                    }
                }

                // VisionContext.Instance().DrawContent.PutLine("co", new LineDrawable(correctP1, correctP2 + (correctP2 - correctP1) * 3));
            }
        }
        return -1;
    }

    static Point Midpoint(Point p1, Point p2)
    {
        var midX = (p1.X + p2.X) / 2;
        var midY = (p1.Y + p2.Y) / 2;
        return new Point(midX, midY);
    }

    public static int GameAngle2(string path)
    {
        var mat = Bv.ImRead(path);
        return Compute(mat);
    }
}
