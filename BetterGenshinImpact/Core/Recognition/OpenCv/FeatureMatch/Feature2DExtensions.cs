using System;
using System.Collections.Generic;
using System.Linq;
using BetterGenshinImpact.Core.Recognition.OpenCv.Model;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.Helpers;
using OpenCvSharp;

namespace BetterGenshinImpact.Core.Recognition.OpenCv.FeatureMatch;

public static class Feature2DExtensions
{
    private static readonly Dictionary<DescriptorMatcherType, DescriptorMatcher> MatcherFactory = new()
    {
        { DescriptorMatcherType.BruteForce, DescriptorMatcher.Create(DescriptorMatcherType.BruteForce.ToString()) },
        { DescriptorMatcherType.FlannBased, DescriptorMatcher.Create(DescriptorMatcherType.FlannBased.ToString()) }
    };

    private static DescriptorMatcher GetMatcher(DescriptorMatcherType type)
    {
        return MatcherFactory[type];
    }

    #region 生成并保存特征

    public static void SaveFeatures(this Feature2D feature2D, string trainImagePath, string trainKeyPointsPath, string trainDescriptorsPath)
    {
        Mat trainDescriptors = new();
        var img = Bv.ImRead(trainImagePath, ImreadModes.Grayscale);

        feature2D.DetectAndCompute(img, null, out var trainKeyPoints, trainDescriptors);

        FeatureStorageHelper.SaveKeyPointArray(trainKeyPoints, trainKeyPointsPath);
        FeatureStorageHelper.SaveDescMat(trainDescriptors, trainDescriptorsPath);
    }

    #endregion

    #region 普通匹配

    /// <summary>
    /// Used to find matching feature points from the training image and the query image, calculate the perspective transformation and determine the position of the center point of the query image in the training image.
    /// </summary>
    /// <param name="feature2D"></param>
    /// <param name="trainKeyPoints">The set of key points in the training image. </param>
    /// <param name="trainDescriptors">The feature descriptor of the training image. </param>
    /// <param name="queryMat">Query the Mat object of the image. </param>
    /// <param name="queryMatMask">The mask of the query image, used to limit the area of ​​detected features. </param>
    /// <param name="matcherType">Type of descriptor matcher, default is DescriptorMatcherType.FlannBased</param>
    /// <returns></returns>
    public static Point2f Match(this Feature2D feature2D, KeyPoint[] trainKeyPoints, Mat trainDescriptors, Mat queryMat, Mat? queryMatMask = null,
        DescriptorMatcherType matcherType = DescriptorMatcherType.FlannBased)
    {
        SpeedTimer speedTimer = new();

        using var queryDescriptors = new Mat();
#pragma warning disable CS8604 // Reference type parameters may be null.
        feature2D.DetectAndCompute(queryMat, queryMatMask, out var queryKeyPoints, queryDescriptors);
#pragma warning restore CS8604 // Reference type parameters may be null.
        speedTimer.Record("Template generates KeyPoint");

        var matches = GetMatcher(matcherType).Match(queryDescriptors, trainDescriptors);
        //Finding the Minimum and Maximum Distance
        double minDistance = 1000; //Backward approximation
        double maxDistance = 0;
        for (int i = 0; i < queryDescriptors.Rows; i++)
        {
            double distance = matches[i].Distance;
            if (distance > maxDistance)
            {
                maxDistance = distance;
            }

            if (distance < minDistance)
            {
                minDistance = distance;
            }
        }

        // Debug.WriteLine($"max distance : {maxDistance}");
        // Debug.WriteLine($"min distance : {minDistance}");

        var pointsQuery = new List<Point2f>();
        var pointsTrain = new List<Point2f>();
        //Screening better matching points
        // var goodMatches = new List<DMatch>();
        for (int i = 0; i < queryDescriptors.Rows; i++)
        {
            double distance = matches[i].Distance;
            if (distance < Math.Max(minDistance * 2, 0.02))
            {
                pointsQuery.Add(queryKeyPoints[matches[i].QueryIdx].Pt);
                pointsTrain.Add(trainKeyPoints[matches[i].TrainIdx].Pt);
                //Compression of new ones with distances less than ranges DMatch
                // goodMatches.Add(matches[i]);
            }
        }

        speedTimer.Record("FlannMatch");

        // var outMat = new Mat();

        // algorithm RANSAC Filter the matched results
        var pQuery = pointsQuery.ToPoint2d();
        var pTrain = pointsTrain.ToPoint2d();
        var outMask = new Mat();
        // If the original matching result is null, Skip the filtering step
        if (pQuery.Count > 0 && pTrain.Count > 0)
        {
            var hMat = Cv2.FindHomography(pQuery, pTrain, HomographyMethods.Ransac, mask: outMask);
            speedTimer.Record("FindHomography");

            // 1. Calculate the center point of the query image
            var queryCenterPoint = new Point2f(queryMat.Cols / 2f, queryMat.Rows / 2f);

            // 2. Use homography matrix for perspective transformation
            Point2f[] queryCenterPoints = [queryCenterPoint];
            Point2f[] transformedCenterPoints = Cv2.PerspectiveTransform(queryCenterPoints, hMat);

            // 3. Obtain the transformed center point
            var trainCenterPoint = transformedCenterPoints[0];
            speedTimer.Record("PerspectiveTransform");
            speedTimer.DebugPrint();
            return trainCenterPoint;
        }

        speedTimer.DebugPrint();
        return new Point2f();
    }

    #endregion 普通匹配

    #region Knn匹配

    /// <summary>
    /// https://github.com/tignioj/minimap/blob/main/matchmap/sifttest/sifttest5.py
    /// Copilot generation
    /// </summary>
    /// <returns></returns>
    public static Point2f KnnMatch(this Feature2D feature2D, KeyPoint[] trainKeyPoints, Mat trainDescriptors, Mat queryMat, Mat? queryMatMask = null,
        DescriptorMatcherType matcherType = DescriptorMatcherType.FlannBased)
    {
        SpeedTimer speedTimer = new();
        using var queryDescriptors = new Mat();
#pragma warning disable CS8604 // Reference type parameters may be null.
        feature2D.DetectAndCompute(queryMat, queryMatMask, out var queryKeyPoints, queryDescriptors);
#pragma warning restore CS8604 // Reference type parameters may be null.
        speedTimer.Record("Template generates KeyPoint");
        if (queryKeyPoints.Length == 0 || queryDescriptors.Empty())
        {
            // When no feature points are detected in the query graph, the empty descriptor will cause knnMatch to throw an OpenCVException (type=0) and handle it directly as a match failure.
            return new Point2f();
        }

        var matches = GetMatcher(matcherType).KnnMatch(queryDescriptors, trainDescriptors, k: 2);
        speedTimer.Record("FlannMatch");

        // Apply proportionality test to filter matching points
        List<DMatch> goodMatches = [];
        foreach (var match in matches)
        {
            if (match.Length == 2 && match[0].Distance < 0.75 * match[1].Distance)
            {
                goodMatches.Add(match[0]);
            }
        }

        if (goodMatches.Count < 7)
        {
            return new Point2f();
        }

        // Get the coordinates of the matching point
        var srcPts = goodMatches.Select(m => queryKeyPoints[m.QueryIdx].Pt).ToArray();
        var dstPts = goodMatches.Select(m => trainKeyPoints[m.TrainIdx].Pt).ToArray();

        speedTimer.Record("GetGoodMatchPoints");

        // Find transformation matrix using RANSAC
        var mask = new Mat();
        var hMat = Cv2.FindHomography(srcPts.ToList().ToPoint2d(), dstPts.ToList().ToPoint2d(), HomographyMethods.Ransac, 3.0, mask);
        if (hMat.Empty())
        {
            return new Point2f();
        }

        speedTimer.Record("FindHomography");

        // Calculate the center point of the minimap
        var h = queryMat.Rows;
        var w = queryMat.Cols;
        var centerPoint = new Point2f(w / 2f, h / 2f);
        Point2f[] centerPoints = [centerPoint];
        Point2f[] transformedCenter = Cv2.PerspectiveTransform(centerPoints, hMat);

        speedTimer.Record("PerspectiveTransform");
        speedTimer.DebugPrint();
        // Returns the center coordinates of the small map in the large map
        return transformedCenter[0];
    }

    /// <summary>Extract query graph features for reuse when matching the same graph with multiple sets of training features. </summary>
    internal static QueryFeatures ExtractQueryFeatures(this Feature2D feature2D, Mat queryMat)
    {
        var descriptors = new Mat();
        feature2D.DetectAndCompute(queryMat, null, out var keyPoints, descriptors);
        return new QueryFeatures(keyPoints, descriptors, queryMat.Size());
    }

    /// <summary>
    /// Matches the extracted query features, returns the transformation and number of interior points, or returns null if there are insufficient matching points.
    /// The matching rules are consistent with <see cref="KnnMatch"/>. Whether the result is trustworthy is verified by the caller.
    /// </summary>
    /// <param name="query">Query graph features. </param>
    /// <param name="trainKeyPoints">Training graph feature points. </param>
    /// <param name="trainDescriptors">Training graph descriptor, 32-bit floating point or 8-bit integer. </param>
    /// <param name="matcherType">The type of descriptor matcher. FlannBased only supports 32-bit floating point. </param>
    internal static FeatureTransform? KnnMatchTransform(QueryFeatures query, KeyPoint[] trainKeyPoints, Mat trainDescriptors,
        DescriptorMatcherType matcherType = DescriptorMatcherType.BruteForce)
    {
        if (query.IsEmpty || trainDescriptors.Rows < 2)
        {
            return null;
        }

        // Apply proportionality test to filter matching points
        var matches = GetMatcher(matcherType).KnnMatch(query.GetDescriptors(trainDescriptors.Type()), trainDescriptors, k: 2);
        var goodMatches = matches
            .Where(match => match.Length == 2 && match[0].Distance < 0.75 * match[1].Distance)
            .Select(match => match[0])
            .ToList();
        if (goodMatches.Count < 7)
        {
            return null;
        }

        // Find transformation matrix using RANSAC
        var srcPts = goodMatches.Select(m => query.KeyPoints[m.QueryIdx].Pt).ToList().ToPoint2d();
        var dstPts = goodMatches.Select(m => trainKeyPoints[m.TrainIdx].Pt).ToList().ToPoint2d();
        using var mask = new Mat();
        using var hMat = Cv2.FindHomography(srcPts, dstPts, HomographyMethods.Ransac, 3.0, mask);
        if (hMat.Empty())
        {
            return null;
        }

        // Use the points at the center and one quarter of the width of the image on its right and lower sides to find the center position and the scaling in both directions.
        var center = new Point2f(query.ImageSize.Width / 2f, query.ImageSize.Height / 2f);
        var step = query.ImageSize.Width / 4f;
        var points = Cv2.PerspectiveTransform(
            [center, new Point2f(center.X + step, center.Y), new Point2f(center.X, center.Y + step)], hMat);
        return new FeatureTransform(
            points[0],
            new Point2f((points[1].X - points[0].X) / step, (points[1].Y - points[0].Y) / step),
            new Point2f((points[2].X - points[0].X) / step, (points[2].Y - points[0].Y) / step),
            Cv2.CountNonZero(mask));
    }

    public static Point2f KnnMatchLocal(
        this Feature2D feature2D,
        KeyPointFeatureBlock[][] splitBlocks,
        Mat trainDescriptors,
        Size trainImageSize,
        Rect searchRect,
        Mat queryMat,
        Mat? queryMatMask = null,
        int expandCells = 2)
    {
        if (splitBlocks.Length == 0 || splitBlocks[0].Length == 0)
        {
            return default;
        }

        try
        {
            var (rowStart, rowEnd, colStart, colEnd) = KeyPointFeatureBlockHelper.GetCellRange(
                trainImageSize,
                splitBlocks.Length,
                splitBlocks[0].Length,
                searchRect);
            var mergedBlock = KeyPointFeatureBlockHelper.MergeFeaturesInRange(
                splitBlocks,
                trainDescriptors,
                rowStart - expandCells,
                rowEnd + expandCells,
                colStart - expandCells,
                colEnd + expandCells);
            var descriptors = mergedBlock.Descriptor;
            if (mergedBlock.KeyPointArray.Length == 0 || descriptors == null || descriptors.Empty())
            {
                descriptors?.Dispose();
                return default;
            }

            using (descriptors)
            {
                return feature2D.KnnMatch(mergedBlock.KeyPointArray, descriptors, queryMat, queryMatMask);
            }
        }
        catch
        {
            return default;
        }
    }

    public static Point2f[] KnnMatchCorners(this Feature2D feature2D, KeyPoint[] trainKeyPoints, Mat trainDescriptors, Mat queryMat, Mat? queryMatMask = null,
        DescriptorMatcherType matcherType = DescriptorMatcherType.FlannBased)
    {
        SpeedTimer speedTimer = new();
        using var queryDescriptors = new Mat();
#pragma warning disable CS8604 // Reference type parameters may be null.
        feature2D.DetectAndCompute(queryMat, queryMatMask, out var queryKeyPoints, queryDescriptors);
#pragma warning restore CS8604 // Reference type parameters may be null.
        speedTimer.Record("Template generates KeyPoint");
        if (queryKeyPoints.Length == 0 || queryDescriptors.Empty())
        {
            // When no feature points are detected in the query graph, the empty descriptor will cause knnMatch to throw an OpenCVException (type=0) and handle it directly as a match failure.
            return [];
        }

        var matches = GetMatcher(matcherType).KnnMatch(queryDescriptors, trainDescriptors, k: 2);
        speedTimer.Record("FlannMatch");

        // Apply proportionality test to filter matching points
        List<DMatch> goodMatches = [];
        foreach (var match in matches)
        {
            if (match.Length == 2 && match[0].Distance < 0.75 * match[1].Distance)
            {
                goodMatches.Add(match[0]);
            }
        }

        if (goodMatches.Count < 7)
        {
            return [];
        }

        // Get the coordinates of the matching point
        var srcPts = goodMatches.Select(m => queryKeyPoints[m.QueryIdx].Pt).ToArray();
        var dstPts = goodMatches.Select(m => trainKeyPoints[m.TrainIdx].Pt).ToArray();

        speedTimer.Record("GetGoodMatchPoints");

        // Find transformation matrix using RANSAC
        var mask = new Mat();
        var hMat = Cv2.FindHomography(srcPts.ToList().ToPoint2d(), dstPts.ToList().ToPoint2d(), HomographyMethods.Ransac, 3.0, mask);
        if (hMat.Empty())
        {
            return [];
        }

        speedTimer.Record("FindHomography");

        // Return four corner points
        var objCorners = new Point2f[4];
        objCorners[0] = new Point2f(0, 0);
        objCorners[1] = new Point2f(0, queryMat.Rows);
        objCorners[2] = new Point2f(queryMat.Cols, queryMat.Rows);
        objCorners[3] = new Point2f(queryMat.Cols, 0);

        var sceneCorners = Cv2.PerspectiveTransform(objCorners, hMat);
        speedTimer.Record("PerspectiveTransform");
        speedTimer.DebugPrint();
        return sceneCorners;
    }

    public static Rect KnnMatchRect(this Feature2D feature2D, KeyPoint[] trainKeyPoints, Mat trainDescriptors, Mat queryMat, Mat? queryMatMask = null)
    {
        var corners = KnnMatchCorners(feature2D, trainKeyPoints, trainDescriptors, queryMat, queryMatMask);
        if (corners.Length == 0)
        {
            return default;
        }

        return Cv2.BoundingRect(corners);
    }

    #endregion Knn匹配
}
