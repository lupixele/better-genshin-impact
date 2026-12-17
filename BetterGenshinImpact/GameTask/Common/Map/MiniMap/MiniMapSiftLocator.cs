using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using BetterGenshinImpact.Core.Recognition.OpenCv.FeatureMatch;
using BetterGenshinImpact.Core.Recognition.OpenCv.TemplateMatch;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.GameTask.Common.Map.Maps.Base;
using Microsoft.Extensions.Logging;
using OpenCvSharp;

namespace BetterGenshinImpact.GameTask.Common.Map.MiniMap;

/// <summary>
/// Minimap SIFT positioning: Determine the search order of basemaps and layers, and verify matching results.
/// Shared by the map instance, multiple callers will use it at the same time, and the positioning status of any party is not saved.
/// </summary>
internal sealed class MiniMapSiftLocator(SceneBaseMap map)
{
    /// <summary>The number of partitions to match sequentially when there is no previous point. </summary>
    private const int CandidateCount = 5;

    /// <summary>The minimum number of inside points when there is no previous point. Measured error candidates have up to 8 inliers. </summary>
    private const int MinGlobalInliers = 12;

    /// <summary>The minimum number of inside points when there is a previous point. The search range is small, there are few false matches, and it is relaxed to preserve the positioning of low-texture areas. </summary>
    private const int MinNearbyInliers = 8;

    /// <summary>Transformation allowed rotation and horizontal and vertical scaling deviations. </summary>
    private const float ScaleTolerance = 0.1f;

    /// <summary>The lower limit of layer ratio is 1 for ordinary maps, leaving a 10% margin. </summary>
    private const float MinLayerScale = 0.9f;

    /// The upper limit of the proportion of <summary>layers is 3 for urban areas and strata, leaving a 10% margin. </summary>
    private const float MaxLayerScale = 3.3f;

    /// The <summary>point matches the layer when it is within the range of the layered highlight. The unit is the game unit. </summary>
    private const int GroupLayerNearbyDistance = 100;

    /// <summary> Whether the map table number of the classifier is consistent with the current map. If it is inconsistent, it will only prompt once. </summary>
    private readonly Lazy<bool> _canClassify = new(() => CheckClassifier(map));

    /// <summary>
    /// Matches near the previous point, returns null if failed.
    /// The order is: the last hit layer, other floors in the same group, adjacent blocks of the entire layer, and other grouped layers near the point.
    /// </summary>
    /// <param name="miniMap">The minimap is surrounded by a square. </param>
    /// <param name="previous">The last successful result. </param>
    public MiniMapMatchResult? LocateNearby(Mat miniMap, MiniMapMatchResult previous)
    {
        using var query = map.SiftMatcher.ExtractQueryFeatures(miniMap);
        var sameGroup = map.GroupLayers
            .Where(layer => previous.IsGroupLayer && layer.LayerGroupId == previous.LayerGroupId)
            .ToList();
        var distance = GroupLayerNearbyDistance * map.MapImageScale;

        return MatchGroupLayers(query, sameGroup.Where(layer => layer.LayerId == previous.LayerId), MinNearbyInliers)
               ?? MatchGroupLayers(query, sameGroup.Where(layer => layer.LayerId != previous.LayerId), MinNearbyInliers)
               ?? MatchNearbyBlocks(query, previous.ImagePosition)
               ?? MatchGroupLayers(query, map.GroupLayers
                   .Except(sameGroup)
                   .Where(layer => Contains(layer.HighlightRect, previous.ImagePosition, distance)), MinNearbyInliers);
    }

    /// <summary> Position when there is no previous point, and return null if failed. First, match partitions one by one according to the classification results, and then match the entire image as needed. </summary>
    /// <param name="miniMap">The minimap is surrounded by a square. </param>
    /// <param name="allowFullSearch">
    /// It takes a few seconds to determine whether the entire graph matches after all classified partitions fail. Ignore this parameter when classification is not available, and always match the entire image.
    /// </param>
    public MiniMapMatchResult? LocateGlobal(Mat miniMap, bool allowFullSearch)
    {
        using var query = map.SiftMatcher.ExtractQueryFeatures(miniMap);
        var matchedLayers = new HashSet<BaseMapLayer>();

        if (miniMap.Type() == MatType.CV_8UC3 && _canClassify.Value)
        {
            foreach (var region in MiniMapRegionClassifier.Shared!.Classify(miniMap, map.Type, CandidateCount))
            {
                var groupLayers = map.GroupLayers.Where(layer => region.GroupLayers.Contains((layer.LayerGroupId, layer.Floor))).ToList();
                var result = MatchRegion(query, region, groupLayers);
                Debug.WriteLine($"Mini map partition{region.ClassKey}match{(result == null ? "fail" : "success")}");
                if (result != null)
                {
                    return result;
                }

                matchedLayers.UnionWith(groupLayers);
            }

            if (!allowFullSearch)
            {
                return null;
            }
        }

        // Full image matching: first adjust the layers, then match the groupings and layers that have not been tried yet
        return MatchBase(query, DescriptorMatcherType.FlannBased, MinGlobalInliers)
               ?? MatchGroupLayers(query, map.GroupLayers.Where(layer => !matchedLayers.Contains(layer)), MinGlobalInliers);
    }

    /// <summary> matches a partition in the classification result. </summary>
    /// <param name="query">Mini map features. </param>
    /// <param name="region">Partition. </param>
    /// The group stratification contained in the <param name="groupLayers"> partition. </param>
    private MiniMapMatchResult? MatchRegion(QueryFeatures query, MiniMapRegion region, IReadOnlyList<BaseMapLayer> groupLayers)
    {
        if (region.GroupLayers.Count > 0)
        {
            return MatchGroupLayers(query, groupLayers, MinGlobalInliers);
        }

        return region.SurfaceCells.Count > 0
            ? MatchSurfaceCells(query, region.SurfaceCells)
            : MatchBase(query, DescriptorMatcherType.BruteForce, MinGlobalInliers);
    }

    /// <summary>
    /// Matching is performed layer by layer, the matching points of each layer are not mixed, and the layer with the most interior points is returned.
    /// Floors in the same group share the same background. The first hit may not be correct, so there is no early return.
    /// </summary>
    private MiniMapMatchResult? MatchGroupLayers(QueryFeatures query, IEnumerable<BaseMapLayer> layers, int minInliers)
    {
        MiniMapMatchResult? best = null;
        var bestInliers = 0;
        foreach (var layer in layers.Where(layer => layer.EnsureFeatureLoaded()))
        {
            var transform = Match(query, layer.TrainKeyPoints, layer.TrainDescriptors, DescriptorMatcherType.BruteForce);
            if (transform?.InlierCount > bestInliers &&
                Validate(query, transform, minInliers, position => Contains(layer.CropRect, position), layer) is { } result)
            {
                best = result;
                bestInliers = transform.Value.InlierCount;
            }
        }

        return best;
    }

    /// <summary> Matches feature blocks covered by surface partitions. </summary>
    private MiniMapMatchResult? MatchSurfaceCells(QueryFeatures query, IReadOnlyList<int> cells)
    {
        var layer = map.Layers[0];
        var block = KeyPointFeatureBlockHelper.MergeFeaturesInCells(layer.SplitBlocks, layer.TrainDescriptors, cells);
        if (block.Descriptor == null)
        {
            return null;
        }

        using (block.Descriptor)
        {
            var transform = Match(query, block.KeyPointArray, block.Descriptor, DescriptorMatcherType.BruteForce);
            return Validate(query, transform, MinGlobalInliers, position =>
                Contains(new Rect(default, map.MapSize), position) &&
                cells.Contains((int)(position.Y / (map.MapSize.Height / map.SplitRow)) * map.SplitCol +
                               (int)(position.X / (map.MapSize.Width / map.SplitCol))), layer);
        }
    }

    /// <summary> matches the 3×3 feature blocks around a point on the base map, and the map without tiles matches the entire base map. </summary>
    private MiniMapMatchResult? MatchNearbyBlocks(QueryFeatures query, Point2f previous)
    {
        if (map.SplitRow <= 0 || map.SplitCol <= 0)
        {
            return MatchBase(query, DescriptorMatcherType.BruteForce, MinNearbyInliers);
        }

        // Consistent with the range selected by ChooseBlocks
        var (row, col) = KeyPointFeatureBlockHelper.GetCellIndex(map.MapSize, map.SplitRow, map.SplitCol, previous.X, previous.Y);
        var width = map.MapSize.Width / map.SplitCol;
        var height = map.MapSize.Height / map.SplitRow;
        var range = new Rect((col - 1) * width, (row - 1) * height, width * 3, height * 3);
        return MatchBaseLayers(layer =>
        {
            var (keyPoints, descriptors) = layer.ChooseBlocks(previous.X, previous.Y);
            return Validate(query, Match(query, keyPoints, descriptors, DescriptorMatcherType.BruteForce), MinNearbyInliers,
                position => Contains(range, position), layer);
        });
    }

    /// <summary>matches the entire base image. </summary>
    private MiniMapMatchResult? MatchBase(QueryFeatures query, DescriptorMatcherType matcherType, int minInliers)
    {
        var range = new Rect(default, map.MapSize);
        return MatchBaseLayers(layer => Validate(query, Match(query, layer.TrainKeyPoints, layer.TrainDescriptors, matcherType), minInliers,
            position => Contains(range, position), layer));
    }

    /// <summary> Match the entire layer layer by layer from the table to the inside. Maps with grouped layers only have layer 0. </summary>
    private MiniMapMatchResult? MatchBaseLayers(Func<BaseMapLayer, MiniMapMatchResult?> match)
    {
        return map.Layers.Select(match).FirstOrDefault(result => result != null);
    }

    /// <summary> matches a set of features, and a single set of anomalies does not affect other candidates. </summary>
    private FeatureTransform? Match(QueryFeatures query, KeyPoint[] keyPoints, Mat descriptors, DescriptorMatcherType matcherType)
    {
        try
        {
            return Feature2DExtensions.KnnMatchTransform(query, keyPoints, descriptors, matcherType);
        }
        catch (OpenCVException e)
        {
            Debug.WriteLine($"Map{map.Type}feature matching failed:{e.Message}");
            return null;
        }
    }

    /// <summary>Verify the number of internal points, zoom, layer ratio and center position. Positioning is successful only if all are met. </summary>
    private MiniMapMatchResult? Validate(QueryFeatures query, FeatureTransform? match, int minInliers,
        Func<Point2f, bool> isInRange, BaseMapLayer layer)
    {
        if (match is not { } transform || transform.InlierCount < minInliers || !transform.IsUniformScale(ScaleTolerance))
        {
            return null;
        }

        // Convert to the number of base image pixels corresponding to each screen pixel under 1080P, and then find the layer ratio
        var imagePixelsPerScreenPixel = transform.Scale * query.ImageSize.Width / MapAssets.MimiMapRect1080P.Width;
        var layerScale = (float)MiniMapMatchConfig.ExactSize / MiniMapMatchConfig.OriginalSize * map.MapImageScale / imagePixelsPerScreenPixel;
        return layerScale is >= MinLayerScale and <= MaxLayerScale && isInRange(transform.Center)
            ? new MiniMapMatchResult(transform.Center, layerScale)
            {
                MapType = map.Type,
                LayerId = layer.LayerId,
                LayerGroupId = layer.LayerGroupId,
                LayerName = layer.Name,
                Floor = layer.Floor,
                IsGroupLayer = layer.IsGroupLayer
            }
            : null;
    }

    /// Whether the <summary> point is within the rectangle expanded to all directions. </summary>
    private static bool Contains(Rect rect, Point2f point, float padding = 0)
    {
        return point.X >= rect.Left - padding && point.X < rect.Right + padding &&
               point.Y >= rect.Top - padding && point.Y < rect.Bottom + padding;
    }

    /// <summary>Check whether the current map can use classification. Maps with only one partition do not need to be classified, and cannot be used when the map table number is inconsistent with the feature block division. </summary>
    private static bool CheckClassifier(SceneBaseMap map)
    {
        if (MiniMapRegionClassifier.Shared is not { } classifier || !classifier.HasMultipleRegions(map.Type))
        {
            return false;
        }

        var grid = classifier.SurfaceGrid;
        if (grid.MapType != map.Type.ToString() ||
            (grid.MapWidth == map.MapSize.Width && grid.MapHeight == map.MapSize.Height && grid.Rows == map.SplitRow && grid.Cols == map.SplitCol))
        {
            return true;
        }

        SceneBaseMap.Logger?.LogWarning("The surface grid of the minimap area classification does not match the map {MapType}, and full map matching will be used.", map.Type);
        return false;
    }
}
