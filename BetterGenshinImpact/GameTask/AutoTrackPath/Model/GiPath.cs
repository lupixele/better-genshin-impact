using BetterGenshinImpact.Helpers;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace BetterGenshinImpact.GameTask.AutoTrackPath.Model;

[Serializable]
public class GiPath
{
    public List<GiPathPoint> WayPointList { get; set; } = [];

    public void AddPoint(Point2f point)
    {
        // Rectangles whose distance from the previous point is less than 10 are not added.
        var giPathPoint = GiPathPoint.BuildFrom(point, WayPointList.Count);
        if (WayPointList.Count > 0)
        {
            var lastPoint = WayPointList[^1];
            var distance = MathHelper.Distance(giPathPoint.Pt, lastPoint.Pt);
            if (distance == 0 || distance > 50)
            {
                Debug.WriteLine($"Too close or too far from the previous point: {distance}, discard");
                return;
            }
        }

        WayPointList.Add(giPathPoint);
    }
}
