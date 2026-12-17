using BetterGenshinImpact.GameTask.Common.Map;
using OpenCvSharp;
using System;
using BetterGenshinImpact.GameTask.Common.Map.Maps;
using BetterGenshinImpact.GameTask.Common.Map.Maps.Base;
using BetterGenshinImpact.Service;

namespace BetterGenshinImpact.GameTask.AutoTrackPath.Model;

/// <summary>
/// route point
/// The coordinates must be in the game coordinate system
/// </summary>
[Serializable]
public class GiPathPoint
{
    public Point2f Pt { get; set; }

    public Point2f MatchPt { get; set; }

    public int Index { get; set; }

    public DateTime Time { get; set; }

    public string Type { get; set; } = GiPathPointType.Normal.ToString();

    public static GiPathPoint BuildFrom(Point2f point, int index)
    {
        // The static factory of the data class does not have the configuration passed in by the creator, and the configuration root is temporarily read (see section 5 of task-context-removal.md)
        var matchingMethod = ConfigService.Config!.PathingConditionConfig.MapMatchingMethod;
        var pt = MapManager.GetMap(MapTypes.Teyvat, matchingMethod).ConvertImageCoordinatesToGenshinMapCoordinates(point);
        return new GiPathPoint
        {
            // pt will not be null
            Pt = pt ?? new Point2f(0, 0),
            MatchPt = point,
            Index = index,
            Time = DateTime.Now
        };
    }

    public static bool IsKeyPoint(GiPathPoint giPathPoint)
    {
        if (giPathPoint.Type == GiPathPointType.KeyPoint.ToString()
            || giPathPoint.Type == GiPathPointType.Fighting.ToString()
            || giPathPoint.Type == GiPathPointType.Collection.ToString())
        {
            return true;
        }
        return false;
    }
}

public enum GiPathPointType
{
    Normal, // Ordinary
    KeyPoint, // Key points
    Fighting, // battle point
    Collection, // collection point
}
