using System;
using System.Collections.Generic;
using System.IO;
using BetterGenshinImpact.Core.Recognition.OpenCv;
using BetterGenshinImpact.Core.Recognition.OpenCv.FeatureMatch;
using BetterGenshinImpact.GameTask.Common.Map.MiniMap;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using Application = System.Windows.Application;

namespace BetterGenshinImpact.GameTask.Common.Map.Maps.Base;

/// <summary>
/// independent map
/// </summary>
public abstract class SceneBaseMap : ISceneMap
{
    public MapTypes Type { get; set; }

    /// <summary>
    /// Map size
    /// Currently only used to cut feature points
    /// </summary>
    public Size MapSize { get; set; }

    /// <summary>
    /// Map origin location (in image coordinate system)
    /// </summary>
    public Point2f MapOriginInImageCoordinate { get; set; }

    /// <summary>
    /// block size of feature map image
    /// 2048 or 1024
    /// </summary>
    public Point2f MapImageBlockWidth { get; set; }

    /// <summary>
    /// Number of feature point split lines
    /// </summary>
    public readonly int SplitRow;

    /// <summary>
    /// Feature point split column number
    /// </summary>
    public readonly int SplitCol;

    /// <summary>
    /// The block size of the feature map image / 1024 value used for coordinate system transformation
    /// </summary>
    private readonly float _mapImageBlockWidthScale = 0;

    /// <summary>The number of base image pixels corresponding to each game unit</summary>
    internal float MapImageScale => _mapImageBlockWidthScale;

    /// <summary>Group hierarchical list, read list </summary> on first use
    private readonly Lazy<IReadOnlyList<BaseMapLayer>> _groupLayers;

    /// <summary>Mini Map SIFT Locator</summary>
    private readonly MiniMapSiftLocator _miniMapSiftLocator;

    /// <summary>
    /// Grouped hierarchical list, maps without hierarchies are empty. Separate from the entire layer <see cref="Layers"/>, only used for small map matching, features are loaded on demand
    /// </summary>
    internal IReadOnlyList<BaseMapLayer> GroupLayers => _groupLayers.Value;

    /// <summary>Map loading and positioning logs. Pure image matching can be run without WPF. In this case, it is null. Do not start the application host for logs</summary>
    internal static ILogger? Logger => Application.Current is App ? TaskControl.Logger : null;

    // ReSharper disable once ConvertToPrimaryConstructor
    protected SceneBaseMap(MapTypes type, Size mapSize, Point2f mapOriginInImageCoordinate, int mapImageBlockWidth, int splitRow, int splitCol)
    {
        Type = type;
        MapSize = mapSize;
        MapOriginInImageCoordinate = mapOriginInImageCoordinate;
        _mapImageBlockWidthScale = mapImageBlockWidth / 1024f;
        SplitRow = splitRow;
        SplitCol = splitCol;
        _groupLayers = new Lazy<IReadOnlyList<BaseMapLayer>>(() => BaseMapLayer.LoadGroupLayers(this));
        _miniMapSiftLocator = new MiniMapSiftLocator(this);
    }

    /// <summary>
    /// Hierarchical map feature list
    /// 0 is the main map
    /// </summary>
    private List<BaseMapLayer> _layers = [];
    private readonly object _layersLock = new();

    public List<BaseMapLayer> Layers
    {
        get
        {
            if (_layers.Count == 0)
            {
                lock (_layersLock)
                {
                    if (_layers.Count == 0)
                    {
                        Logger?.LogInformation("[SIFT]地图特征点加载中，预计耗时2秒，请等待...");
                        _layers = BaseMapLayer.LoadLayers(this);
                        Logger?.LogInformation("Map feature points are loaded!");
                    }
                }
            }
            return _layers;
        }
        set => _layers = value ?? [];
    }

    protected BaseMapLayer MainLayer => Layers[0];

    public readonly Feature2D SiftMatcher = Feature2DFactory.Get(Feature2DType.SIFT);

    protected void ExtractAndSaveFeature(string basePath)
    {
        var fileName = Path.GetFileNameWithoutExtension(basePath);
        var folder = Path.GetDirectoryName(basePath)!;

        string trainKeyPointsPath = Path.Combine(folder, $"{fileName}_SIFT.kp.bin");
        string trainDescriptorsPath = Path.Combine(folder, $"{fileName}_SIFT.mat.png");

        if (File.Exists(trainKeyPointsPath) && File.Exists(trainDescriptorsPath))
        {
            return;
        }

        SiftMatcher.SaveFeatures(basePath, trainKeyPointsPath, trainDescriptorsPath);
    }

    public virtual void WarmUp()
    {
        Console.WriteLine("Load the map in advance, number of layers:" + Layers.Count);
    }

    public virtual Point2f GetBigMapPosition(Mat greyBigMapMat)
    {
        return SiftMatcher.Match(MainLayer.TrainKeyPoints, MainLayer.TrainDescriptors, greyBigMapMat);
    }

    public virtual Point2f GetBigMapPosition(Mat greyBigMapMat, Point2f expectedCenter)
    {
        var layer = MainLayer;
        if (!IsValidPoint(expectedCenter) || layer.SplitBlocks.Length == 0 || layer.SplitBlocks[0].Length == 0)
        {
            return GetBigMapPosition(greyBigMapMat);
        }

        var searchRect = BuildLocalSearchRect(expectedCenter, greyBigMapMat.Size(), MapSize);
        var result = SiftMatcher.KnnMatchLocal(
            layer.SplitBlocks,
            layer.TrainDescriptors,
            MapSize,
            searchRect,
            greyBigMapMat);
        return result == default ? GetBigMapPosition(greyBigMapMat) : result;
    }

    public virtual Rect GetBigMapRect(Mat greyBigMapMat)
    {
        return SiftMatcher.KnnMatchRect(MainLayer.TrainKeyPoints, MainLayer.TrainDescriptors, greyBigMapMat);
    }

    private static bool IsValidPoint(Point2f point)
    {
        return float.IsFinite(point.X) && float.IsFinite(point.Y) &&
               (Math.Abs(point.X) > float.Epsilon || Math.Abs(point.Y) > float.Epsilon);
    }

    protected static Rect BuildLocalSearchRect(Point2f center, Size querySize, Size trainImageSize)
    {
        var width = Math.Min(trainImageSize.Width, Math.Max(querySize.Width * 2.0, trainImageSize.Width / 4.0));
        var height = Math.Min(trainImageSize.Height, Math.Max(querySize.Height * 2.0, trainImageSize.Height / 4.0));
        var rectWidth = (int)Math.Round(width);
        var rectHeight = (int)Math.Round(height);
        var x = Math.Clamp((int)Math.Round(center.X - rectWidth / 2.0), 0, Math.Max(0, trainImageSize.Width - rectWidth));
        var y = Math.Clamp((int)Math.Round(center.Y - rectHeight / 2.0), 0, Math.Max(0, trainImageSize.Height - rectHeight));
        return new Rect(x, y, rectWidth, rectHeight);
    }

    public virtual Point2f GetMiniMapPosition(Mat greyMiniMapMat)
    {
        return _miniMapSiftLocator.LocateGlobal(greyMiniMapMat, true)?.ImagePosition ?? default;
    }

    public virtual Point2f GetMiniMapPosition(Mat greyMiniMapMat, float prevX, float prevY)
    {
        return LocateMiniMap(greyMiniMapMat, new MiniMapMatchResult(new Point2f(prevX, prevY), null))?.ImagePosition ?? default;
    }

    /// <summary>SIFT locates the minimap and returns the coordinates, layer scale and hit layer. If it fails, it returns null. When there is a previous point, only match nearby </summary>
    /// <param name="miniMap">The small map is connected to a square, and only the color map can use regional classification</param>
    /// <param name="previous">The last successful result, null if not available</param>
    /// <param name="allowFullSearch">When there is no previous point and all classified partitions fail, whether the entire image matches </param>
    internal MiniMapMatchResult? LocateMiniMap(Mat miniMap, MiniMapMatchResult? previous, bool allowFullSearch = true)
    {
        return previous == null || (previous.ImagePosition.X <= 0 && previous.ImagePosition.Y <= 0)
            ? _miniMapSiftLocator.LocateGlobal(miniMap, allowFullSearch)
            : _miniMapSiftLocator.LocateNearby(miniMap, previous);
    }

    #region 坐标系转换

    public Point2f? ConvertImageCoordinatesToGenshinMapCoordinates(Point2f imageCoordinates)
    {
        if (imageCoordinates.X == 0 && imageCoordinates.Y == 0)
        {
            return null;
        }
        // Genshin Impact's coordinate system is at 1024 level. When the image coordinate system is not at 1024 level, conversion is required.
        return new Point2f((MapOriginInImageCoordinate.X - imageCoordinates.X) / _mapImageBlockWidthScale,
            (MapOriginInImageCoordinate.Y - imageCoordinates.Y) / _mapImageBlockWidthScale);
    }

    public Rect? ConvertImageCoordinatesToGenshinMapCoordinates(Rect rect)
    {
        if (rect.X == 0 && rect.Y == 0 && rect.Width == 0 && rect.Height == 0)
        {
            return null;
        }
        var center = rect.GetCenterPoint();
        var nullablePoint = ConvertImageCoordinatesToGenshinMapCoordinates(new Point2f(center.X, center.Y));
        if (nullablePoint is Point2f p)
        {
            return new Rect((int)(p.X - rect.Width / 2f / _mapImageBlockWidthScale), (int)(p.Y - rect.Height / 2f / _mapImageBlockWidthScale),
                (int)(rect.Width / _mapImageBlockWidthScale), (int)(rect.Height / _mapImageBlockWidthScale));
        }
        return null;
    }

    public Point2f ConvertGenshinMapCoordinatesToImageCoordinates(Point2f? genshinMapCoordinates)
    {
        if (genshinMapCoordinates is Point2f p)
        {
            return new Point2f(MapOriginInImageCoordinate.X - p.X * _mapImageBlockWidthScale,
           MapOriginInImageCoordinate.Y - p.Y * _mapImageBlockWidthScale);
        }
        return default;
    }

    public Rect ConvertGenshinMapCoordinatesToImageCoordinates(Rect? genshinMapRect)
    {
        if (genshinMapRect is Rect rect)
        {
            var (x, y) = ConvertGenshinMapCoordinatesToImageCoordinates(rect.GetCenterPoint());
            return new Rect((int)Math.Round(x - rect.Width / 2f * _mapImageBlockWidthScale),
             (int)Math.Round(y - rect.Height / 2f * _mapImageBlockWidthScale),
             (int)Math.Round(rect.Width * _mapImageBlockWidthScale),
             (int)Math.Round(rect.Height * _mapImageBlockWidthScale));
        }
        return default;
    }

    #endregion
}
