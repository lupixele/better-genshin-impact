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
public class TeyvatMapTest : SceneBaseMapByTemplateMatch
{
    #region 每次地图扩大都要更新的参数

    static readonly int GameMapRows = TeyvatMap.GameMapRows; // The number of rows of map tiles in game coordinates
    static readonly int GameMapCols = TeyvatMap.GameMapCols; // The number of columns of map tiles in game coordinates
    static readonly int GameMapUpRows = TeyvatMap.GameMapUpRows; // The number of rows from the upper left corner to the origin of the map in game coordinates (note that the origin is in the lower right corner of the block)
    static readonly int GameMapLeftCols = TeyvatMap.GameMapLeftCols; // The number of columns from the upper left corner to the origin of the map in game coordinates (note that the origin is in the lower right corner of the block)

    #endregion 每次地图扩大都要更新的参数
    static readonly int TeyvatMapImageBlockWidth = TeyvatMap.TeyvatMapImageBlockWidth;

    public TeyvatMapTest() : base(type: MapTypes.Teyvat,
        mapSize: new Size(GameMapCols * TeyvatMapImageBlockWidth, GameMapRows * TeyvatMapImageBlockWidth),
        mapOriginInImageCoordinate: new Point2f((GameMapLeftCols + 1) * TeyvatMapImageBlockWidth, (GameMapUpRows + 1) * TeyvatMapImageBlockWidth),
        mapImageBlockWidth: TeyvatMapImageBlockWidth,
        splitRow: GameMapRows * 2,
        splitCol: GameMapCols * 2)
    {
    }

    public override Point2f GetBigMapPosition(Mat greyBigMapMat)
    {
        greyBigMapMat = ResizeHelper.Resize(greyBigMapMat, 1d / 4);
        var layer = BigMapTeyvat256Layer.GetInstance(this);
        return SiftMatcher.Match(layer.TrainKeyPoints, layer.TrainDescriptors, greyBigMapMat);
    }

    public override Point2f GetBigMapPosition(Mat greyBigMapMat, Point2f expectedCenter)
    {
        var expectedCenter256 = new Point2f(
            expectedCenter.X / TeyvatMap.BigMap256ScaleTo2048,
            expectedCenter.Y / TeyvatMap.BigMap256ScaleTo2048);
        return BigMapTeyvat256Layer.GetInstance(this).GetBigMapPosition(greyBigMapMat, expectedCenter256);
    }

    public override Rect GetBigMapRect(Mat greyBigMapMat)
    {
        return BigMapTeyvat256Layer.GetInstance(this).GetBigMapRect(greyBigMapMat);
    }
}
