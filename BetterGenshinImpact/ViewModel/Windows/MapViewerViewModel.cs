using System;
using System.Collections.Generic;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using CommunityToolkit.Mvvm.Messaging.Messages;
using OpenCvSharp;
using OpenCvSharp.WpfExtensions;
using System.Windows.Media.Imaging;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.AutoPathing.Model;
using BetterGenshinImpact.GameTask.AutoPathing.Model.Enum;
using BetterGenshinImpact.GameTask.Common.Map;
using BetterGenshinImpact.Helpers;
using System.Linq;
using BetterGenshinImpact.Core.Recognition.OpenCv;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.Common.Map.Maps;
using BetterGenshinImpact.GameTask.Common.Map.Maps.Base;

namespace BetterGenshinImpact.ViewModel.Windows;

/// <summary>
/// TODO Need to support more maps
/// </summary>
public partial class MapViewerViewModel : ObservableObject, IDisposable
{
    [ObservableProperty]
    private WriteableBitmap _mapBitmap;

    // private readonly Mat _all256Map = new(Global.Absolute(@"Assets/Map/mainMap256Block.png"));

    private Mat _currentPathingMap = new(); // Level 2048

    private Rect _currentPathingRect = new(); // Level 2048

    private readonly string _mapName;

    private Mat _mapImage;

    private int _scale = 1;

    private bool _disposed;

    /// <summary>
    /// Configure root. This ViewModel is new directly from the window, there is no injection entry, and the configuration root is temporarily read (see section 5 of task-context-removal.md)
    /// </summary>
    private static AllConfig Config => BetterGenshinImpact.Service.ConfigService.Config!;

    public MapViewerViewModel(string mapName)
    {
        if (string.IsNullOrEmpty(mapName))
        {
            mapName = nameof(MapTypes.Teyvat);
        }

        _mapName = mapName;
        Init(mapName);
        var matchingMethod = Config.PathingConditionConfig.MapMatchingMethod;
        var center = MapManager.GetMap(_mapName, matchingMethod).ConvertGenshinMapCoordinatesToImageCoordinates(new Point2f(512, 512));
        using (var initialClip = ClipMat(new Point2f(center.X, center.Y)))
        {
            _mapBitmap = initialClip.ToWriteableBitmap();
        }
        WeakReferenceMessenger.Default.Register<PropertyChangedMessage<object>>(this, (sender, msg) =>
        {
            if (msg.PropertyName == "SendCurrentPosition")
            {
                UIDispatcherHelper.Invoke(() =>
                {
                    Debug.WriteLine("Update map location");
                    try
                    {
                        MapBitmap.Lock();
                        using var clip = ClipMat((Point2f)msg.NewValue);
                        WriteableBitmapConverter.ToWriteableBitmap(clip, MapBitmap);
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine(ex);
                    }
                    finally
                    {
                        MapBitmap.Unlock();
                    }
                });
            }
            else if (msg.PropertyName == "UpdateCurrentPathing")
            {
                Debug.WriteLine("Update the currently traced path image");
                var newPathingMap = GenTaskMat((PathingTask)msg.NewValue);
                var oldPathingMap = _currentPathingMap;
                _currentPathingMap = newPathingMap;
                oldPathingMap.Dispose();
            }
        });
    }

    private void Init(string mapName)
    {
        if (mapName == MapTypes.Teyvat.ToString())
        {
            _mapImage = new Mat(Global.Absolute(@"Assets/Map/Teyvat/Teyvat_0_256.png"));
            // The most special thing is that the image coordinates are at 2048 level and the path display window is at 256 level.
            _scale = 2048 / 256;
        }
        else if (mapName == MapTypes.TheChasm.ToString())
        {
            _mapImage = new Mat(Global.Absolute(@"Assets/Map/TheChasm/TheChasm_0_1024.png"));
        }
        else if (mapName == MapTypes.Enkanomiya.ToString())
        {
            _mapImage = new Mat(Global.Absolute(@"Assets/Map/Enkanomiya/Enkanomiya_0_1024.png"));
        }
        else if (mapName == MapTypes.SeaOfBygoneEras.ToString())
        {
            _mapImage = new Mat(Global.Absolute(@"Assets/Map/SeaOfBygoneEras/SeaOfBygoneEras_0_1024.png"));
        }
        else if (mapName == MapTypes.AncientSacredMountain.ToString())
        {
            _mapImage = new Mat(Global.Absolute(@"Assets/Map/AncientSacredMountain/AncientSacredMountain_0_1024.png"));
        }
        else if (mapName == MapTypes.TempleOfSpace.ToString())
        {
            _mapImage = new Mat(Global.Absolute(@"Assets/Map/TempleOfSpace/TempleOfSpace_0_1024.png"));
        }
        else if (mapName == MapTypes.MoonCanon.ToString())
        {
            _mapImage = new Mat(Global.Absolute(@"Assets/Map/MoonCanon/MoonCanon_0_1024.png"));
        }
        else
        {
            throw new Exception("Map types that display routes are currently not supported:" + mapName);
        }
    }

    public Mat ClipMat(Point2f pos)
    {
        try
        {
            var len = 256;
            pos = new Point2f(pos.X - _currentPathingRect.X, pos.Y - _currentPathingRect.Y);
            Rect rect = new((int)pos.X - len, (int)pos.Y - len, len * 2, len * 2);
            // Dealing with out-of-bounds
            if (rect.X < 0)
            {
                rect.X = 0;
            }
            if (rect.Y < 0)
            {
                rect.Y = 0;
            }
            if (rect.X + rect.Width > _mapImage.Width)
            {
                rect.Width = _mapImage.Width - rect.X;
            }
            if (rect.Y + rect.Height > _mapImage.Height)
            {
                rect.Height = _mapImage.Height - rect.Y;
            }
            // Implement the logic of cutting Mat
            if (_currentPathingMap.Empty())
            {
                Debug.WriteLine("_currentPathingMap is not initialized");
                return new Mat(_mapImage, new Rect(rect.X / _scale, rect.Y / _scale, rect.Width, rect.Height));
            }
            else
            {
                using var clipView = new Mat(_currentPathingMap, rect);
                var clipMat = clipView.Clone();
                // draw center point
                Cv2.Circle(clipMat, new Point(len, len), 3, new Scalar(0, 255, 0), 2);
                return clipMat;
            }
        }
        catch
        {
            // Returns a completely black image
            var blackMat = new Mat(256, 256, MatType.CV_8UC3, new Scalar(0, 0, 0));
            return blackMat;
        }

    }

    /// <summary>
    ///
    /// </summary>
    /// <param name="pathingTask"></param>
    /// <returns>2048 level image</returns>
    public Mat GenTaskMat(PathingTask pathingTask)
    {
        // Get the path point and convert it to the currently displayed map point 2048 level
        var points = pathingTask.Positions;
        var mapPoints = points.Select(ConvertToMapPoint).ToList();
        var offsetRect = CalcRect(mapPoints);
        var offsetRectZoom = new Rect(offsetRect.X / _scale, offsetRect.Y / _scale, offsetRect.Width / _scale, offsetRect.Height / _scale);

        // Convert the part of the map into the actual display map (Tyvat is 256, others are 1024) level
        using var taskMatView = new Mat(_mapImage, offsetRectZoom);
        var taskMat = _scale == 1
            ? taskMatView.Clone()
            : ResizeHelper.Resize(taskMatView, _scale);

        // Set line thickness
        int thickness = 2;

        // Draw points and lines
        for (int i = 0; i < mapPoints.Count - 1; i++)
        {
            var startPoint = mapPoints[i] - offsetRect.TopLeft;
            var endPoint = mapPoints[i + 1] - offsetRect.TopLeft;

            var lineColor = GetLineColor(points[i], points[i + 1]);
            var circleColor = GetCircleColor(points[i]);

            // draw points
            DrawCircle(taskMat, startPoint, circleColor, thickness);

            // draw line
            DrawLine(taskMat, startPoint, endPoint, lineColor, 1);
        }

        // draw last point
        var lastPoint = mapPoints[^1] - offsetRect.TopLeft;
        var lastCircleColor = GetCircleColor(points[^1]);
        DrawCircle(taskMat, lastPoint, lastCircleColor, thickness);

        return taskMat;
    }

    private Rect CalcRect(List<Point> mapPoints)
    {
        // Calculate its maximum bounding rectangle
        _currentPathingRect = Cv2.BoundingRect(mapPoints);
        // Expand the rectangle by half
        _currentPathingRect.X -= 512;
        _currentPathingRect.Y -= 512;
        _currentPathingRect.Width += 1024;
        _currentPathingRect.Height += 1024;
        return _currentPathingRect;
    }

    private Point ConvertToMapPoint(Waypoint point)
    {
        var matchingMethod = Config.PathingConditionConfig.MapMatchingMethod;
        var (x, y) = MapManager.GetMap(_mapName, matchingMethod).ConvertGenshinMapCoordinatesToImageCoordinates(new Point2f((float)point.X, (float)point.Y));
        return new Point(x, y);
    }

    private Scalar GetLineColor(Waypoint startPoint, Waypoint endPoint)
    {
        if (endPoint.Type == WaypointType.Path.Code || startPoint.Type == WaypointType.Teleport.Code)
        {
            return new Scalar(255, 0, 0); // blue
        }
        else if (endPoint.Type == WaypointType.Target.Code)
        {
            return new Scalar(0, 0, 255); // red
        }

        return new Scalar(0, 0, 255); // Default red
    }

    private Scalar GetCircleColor(Waypoint point)
    {
        if (point.Type == WaypointType.Path.Code || point.Type == WaypointType.Teleport.Code)
        {
            return new Scalar(255, 0, 0); // blue
        }
        else if (point.Type == WaypointType.Target.Code)
        {
            return new Scalar(0, 0, 255); // red
        }

        return new Scalar(0, 0, 255); // Default red
    }

    private void DrawCircle(Mat mat, Point point, Scalar color, int thickness)
    {
        Cv2.Circle(mat, point, 3, color, thickness);
    }

    private void DrawLine(Mat mat, Point startPoint, Point endPoint, Scalar color, int thickness)
    {
        Cv2.Line(mat, startPoint, endPoint, color, thickness);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        WeakReferenceMessenger.Default.UnregisterAll(this);
        _currentPathingMap.Dispose();
        _mapImage.Dispose();
    }
}
