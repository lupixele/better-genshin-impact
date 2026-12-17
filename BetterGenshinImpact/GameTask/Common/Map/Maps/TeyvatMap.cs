using System.IO;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recognition.OpenCv;
using BetterGenshinImpact.Core.Recognition.OpenCv.FeatureMatch;
using BetterGenshinImpact.GameTask.Common.Map.Maps.Base;
using BetterGenshinImpact.GameTask.Common.Map.Maps.Layer;
using Microsoft.Extensions.Logging;
using OpenCvSharp;

namespace BetterGenshinImpact.GameTask.Common.Map.Maps;

/// <summary>
/// Teyvat Continent
/// </summary>
public class TeyvatMap : SceneBaseMap
{
    #region 每次地图扩大都要更新的参数

    public static readonly int GameMapRows = 19; // The number of rows of map tiles in game coordinates
    public static readonly int GameMapCols = 22; // The number of columns of map tiles in game coordinates
    public static readonly int GameMapUpRows = 11; // The number of rows from the upper left corner to the origin of the map in game coordinates (note that the origin is in the lower right corner of the block)
    public static readonly int GameMapLeftCols = 15; // The number of columns from the upper left corner to the origin of the map in game coordinates (note that the origin is in the lower right corner of the block)

    #endregion 每次地图扩大都要更新的参数


    public static readonly int TeyvatMapImageBlockWidth = 2048;

    public TeyvatMap() : base(type: MapTypes.Teyvat,
        mapSize: new Size(GameMapCols * TeyvatMapImageBlockWidth, GameMapRows * TeyvatMapImageBlockWidth),
        mapOriginInImageCoordinate: new Point2f((GameMapLeftCols + 1) * TeyvatMapImageBlockWidth, (GameMapUpRows + 1) * TeyvatMapImageBlockWidth),
        mapImageBlockWidth: TeyvatMapImageBlockWidth,
        splitRow: GameMapRows * 2,
        splitCol: GameMapCols * 2)
    {
    }
    

    // The large map uses a scaling ratio of 256 relative to 2048 blocks 2048/256=8
    public const int BigMap256ScaleTo2048 = 8;

    public override Point2f GetBigMapPosition(Mat greyBigMapMat)
    {
        greyBigMapMat = ResizeHelper.Resize(greyBigMapMat, 1d / 4);
        var layer = BigMapTeyvat256Layer.GetInstance(this);
        return SiftMatcher.Match(layer.TrainKeyPoints, layer.TrainDescriptors, greyBigMapMat);
    }

    public override Point2f GetBigMapPosition(Mat greyBigMapMat, Point2f expectedCenter)
    {
        var expectedCenter256 = new Point2f(
            expectedCenter.X / BigMap256ScaleTo2048,
            expectedCenter.Y / BigMap256ScaleTo2048);
        return BigMapTeyvat256Layer.GetInstance(this).GetBigMapPosition(greyBigMapMat, expectedCenter256);
    }

    public override Rect GetBigMapRect(Mat greyBigMapMat)
    {
        return BigMapTeyvat256Layer.GetInstance(this).GetBigMapRect(greyBigMapMat);
    }

    public Rect GetBigMapRect(Mat greyBigMapMat, Rect prevRect)
    {
        return BigMapTeyvat256Layer.GetInstance(this).GetBigMapRect(greyBigMapMat, prevRect);
    }
}
