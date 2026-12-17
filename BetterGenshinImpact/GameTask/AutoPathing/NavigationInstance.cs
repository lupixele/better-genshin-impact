using System;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.GameTask.Common.Map.Maps;
using BetterGenshinImpact.GameTask.Common.Map.Maps.Base;
using BetterGenshinImpact.GameTask.Model.Area;
using CommunityToolkit.Mvvm.Messaging;
using CommunityToolkit.Mvvm.Messaging.Messages;
using Microsoft.Extensions.Logging;
using OpenCvSharp;

namespace BetterGenshinImpact.GameTask.AutoPathing;

public class NavigationInstance
{
    /// <summary>The last successful positioning result, including coordinates and hit layer, if not, it is null. The map instance is shared by multiple callers, so it is saved here. </summary>
    private MiniMapMatchResult? _previousMatch;
    private DateTime _captureTime = DateTime.MinValue;
    public void Reset()
    {
        _previousMatch = null;
    }
    
    public void SetPrevPosition(float x, float y)
    {
        // Only coordinates are provided externally, and the map and layer it belongs to are unknown.
        _previousMatch = new MiniMapMatchResult(new Point2f(x, y), null);
    }

    public Point2f GetPosition(ImageRegion imageRegion, string mapName, string mapMatchMethod)
    {
        using var colorMat = new Mat(imageRegion.SrcMat, MapAssets.Get(imageRegion).MimiMapRect);
        var captureTime = DateTime.UtcNow;
        var sceneMap = (SceneBaseMap)MapManager.GetMap(mapName, mapMatchMethod);
        var result = MatchPosition(sceneMap, colorMat, GetPreviousMatch(sceneMap.Type), 2, true);
        var p = result?.ImagePosition ?? default;
        SavePosition(result, captureTime);
        WeakReferenceMessenger.Default.Send(new PropertyChangedMessage<object>(typeof(Navigation),
            "SendCurrentPosition", new object(), p));
        return p;
    }

    /// <summary>
    /// Stable acquisition of current location coordinates, giving priority to full map matching, suitable for scenarios that do not require high efficiency but require high stability
    /// </summary>
    /// <param name="imageRegion">Image area</param>
    /// <param name="mapName">Map name</param>
    /// <param name="mapMatchMethod">Map matching method</param>
    /// <returns>Current location coordinates</returns>
    public Point2f GetPositionStable(ImageRegion imageRegion, string mapName, string mapMatchMethod)
    {
        return GetPositionStable(imageRegion, mapName, mapMatchMethod, out _);
    }

    /// <summary> Stable positioning and return meta-information of the same successful match. When retrying the entire image, the retry result shall prevail. </summary>
    /// <param name="imageRegion">Image area</param>
    /// <param name="mapName">Map name</param>
    /// <param name="mapMatchMethod">Map matching method</param>
    /// <param name="matchResult">Successfully matched meta-information, failure is null</param>
    /// <param name="allowFullSearch">SIFT If all regional classification results fail to match, whether to continue the full-image matching that takes several seconds </param>
    internal Point2f GetPositionStable(ImageRegion imageRegion, string mapName, string mapMatchMethod, out MiniMapMatchResult? matchResult,
        bool allowFullSearch = true)
    {
        using var colorMat = new Mat(imageRegion.SrcMat, MapAssets.Get(imageRegion).MimiMapRect);
        var captureTime = DateTime.UtcNow;

        // Try using local matching first
        var sceneMap = (SceneBaseMap)MapManager.GetMap(mapName, mapMatchMethod);
        var previous = GetPreviousMatch(sceneMap.Type);
        // Increase the threshold of local matching to solve the problem that when recording points in the desert, moving too far will not trigger global matching.
        matchResult = MatchPosition(sceneMap, colorMat, previous, 0, allowFullSearch);

        // If local matching fails or the point jump is too large, try full map matching again.
        if (matchResult == null ||
            (previous is { ImagePosition: { X: > 0, Y: > 0 } } && matchResult.ImagePosition.DistanceTo(previous.ImagePosition) > 150))
        {
            Reset();
            // When SIFT does not have a previous point, the first match is already a global match and will not be executed repeatedly.
            if (previous != null || sceneMap is SceneBaseMapByTemplateMatch)
            {
                matchResult = MatchPosition(sceneMap, colorMat, null, 2, allowFullSearch);
            }
        }

        var p = matchResult?.ImagePosition ?? default;
        SavePosition(matchResult, captureTime);

        WeakReferenceMessenger.Default.Send(new PropertyChangedMessage<object>(typeof(Navigation),
            "SendCurrentPosition", new object(), p));
        return p;
    }

    /// <summary>Get the last result that can be used for the specified map. Returns null if there are no valid coordinates, or if the coordinates belong to another map. </summary>
    private MiniMapMatchResult? GetPreviousMatch(MapTypes mapType)
    {
        var previous = _previousMatch;
        return previous == null ||
               (previous.ImagePosition.X <= 0 && previous.ImagePosition.Y <= 0) ||
               (previous.MapType != null && previous.MapType != mapType)
            ? null
            : previous;
    }

    /// <summary>Locate according to the matching method of the map, and return null if failed. Only matches nearby when there is a previous point. </summary>
    /// <param name="sceneMap">Map</param>
    /// <param name="colorMat">Color Mini Map</param>
    /// <param name="previous">The last successful result, null if not available</param>
    /// <param name="rank">Confidence level for template matching, SIFT does not use </param>
    /// <param name="allowFullSearch">SIFT When all the results of regional classification fail to match, whether the entire image matches </param>
    private static MiniMapMatchResult? MatchPosition(SceneBaseMap sceneMap, Mat colorMat, MiniMapMatchResult? previous, int rank, bool allowFullSearch)
    {
        if (sceneMap is not SceneBaseMapByTemplateMatch templateMap)
        {
            return sceneMap.LocateMiniMap(colorMat, previous, allowFullSearch);
        }

        var prevPosition = previous?.ImagePosition ?? new Point2f(-1, -1);
        var position = templateMap.GetMiniMapPosition(colorMat, prevPosition.X, prevPosition.Y, rank, out var layer);
        return position == default
            ? null
            : new MiniMapMatchResult(position, layer?.Scale)
            {
                MapType = sceneMap.Type,
                LayerId = layer?.LayerId ?? string.Empty,
                LayerGroupId = layer?.LayerGroupId ?? string.Empty,
                LayerName = layer?.Name ?? string.Empty,
                Floor = layer?.Floor ?? 0
            };
    }

    /// <summary>Save successful positioning results for next time nearby matching. Record logs when entering or exiting group layers or switching floors. </summary>
    private void SavePosition(MiniMapMatchResult? result, DateTime captureTime)
    {
        if (result == null || captureTime <= _captureTime)
        {
            return;
        }

        if (_previousMatch is { } previous && (previous.IsGroupLayer || result.IsGroupLayer) && previous.LayerId != result.LayerId)
        {
            SceneBaseMap.Logger?.LogInformation("[SIFT] 已切换至 {Name}（group={GroupId}, floor={Floor}）",
                result.LayerName, result.LayerGroupId, result.Floor);
        }

        _previousMatch = result;
        _captureTime = captureTime;
    }

    public Point2f GetPositionStableByCache(ImageRegion imageRegion, string mapName, string mapMatchingMethod, int cacheTimeMs = 900)
    {
        var captureTime = DateTime.UtcNow;
        if (captureTime - _captureTime < TimeSpan.FromMilliseconds(cacheTimeMs) &&
            GetPreviousMatch(MapTypesExtensions.ParseFromName(mapName)) is { ImagePosition: { X: > 0, Y: > 0 } } previous)
        {
            return previous.ImagePosition;
        }

        return GetPositionStable(imageRegion, mapName, mapMatchingMethod);
    }
}
