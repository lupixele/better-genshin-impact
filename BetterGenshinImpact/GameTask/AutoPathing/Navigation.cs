using BetterGenshinImpact.GameTask.AutoPathing.Model;
using BetterGenshinImpact.GameTask.Model.Area;
using OpenCvSharp;
using System;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using CommunityToolkit.Mvvm.Messaging;
using CommunityToolkit.Mvvm.Messaging.Messages;
using BetterGenshinImpact.GameTask.Common.Map.Maps;
using BetterGenshinImpact.GameTask.Common.Map.Maps.Base;

namespace BetterGenshinImpact.GameTask.AutoPathing;

public class Navigation
{
    private static bool _isWarmUp = false;
    
    private static readonly NavigationInstance _instance = new();

    public static void WarmUp(string mapMatchMethod)
    {
        if (!_isWarmUp)
        {
            MapManager.GetMap(MapTypes.Teyvat, mapMatchMethod).WarmUp();
        }

        _isWarmUp = true;
        Reset();
    }

    public static void Reset()
    {
        _instance.Reset();
    }
    
    public static void SetPrevPosition(float x, float y)
    {
        _instance.SetPrevPosition(x,y);
    }

    public static Point2f GetPosition(ImageRegion imageRegion, string mapName, string mapMatchMethod)
    {
        return _instance.GetPosition(imageRegion, mapName, mapMatchMethod);
    }

    /// <summary>
    /// Stable acquisition of current location coordinates, giving priority to full map matching, suitable for scenarios that do not require high efficiency but require high stability
    /// </summary>
    /// <param name="imageRegion">Image area</param>
    /// <param name="mapName"></param>
    /// <param name="mapMatchMethod"></param>
    /// <returns>Current location coordinates</returns>
    public static Point2f GetPositionStable(ImageRegion imageRegion, string mapName, string mapMatchMethod)
    {
        return _instance.GetPositionStable(imageRegion, mapName, mapMatchMethod);
    }

    public static int GetTargetOrientation(Waypoint waypoint, Point2f position)
    {
        double deltaX = waypoint.X - position.X;
        double deltaY = waypoint.Y - position.Y;
        double vectorLength = Math.Sqrt(deltaX * deltaX + deltaY * deltaY);
        if (vectorLength == 0)
        {
            return 0;
        }

        // Calculate the angle between a vector and the x-axis (counterclockwise)
        double angle = Math.Acos(deltaX / vectorLength);
        // If the vector is below the x-axis, the angle needs to be adjusted
        if (deltaY < 0)
        {
            angle = 2 * Math.PI - angle;
        }

        return (int)(angle * (180.0 / Math.PI));
    }

    public static double GetDistance(Waypoint waypoint, Point2f position)
    {
        var x1 = waypoint.X;
        var y1 = waypoint.Y;
        var x2 = position.X;
        var y2 = position.Y;
        return Math.Sqrt((x2 - x1) * (x2 - x1) + (y2 - y1) * (y2 - y1));
    }
}
