using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.Common.Map.Maps.Base;
using OpenCvSharp;

namespace BetterGenshinImpact.GameTask.Common.Map.Maps;

/// <summary>
/// Yuanxia Palace
/// </summary>
public class EnkanomiyaMapTest : SceneBaseMapByTemplateMatch
{
    #region 地图参数

    static readonly int GameMapRows = 3; // The number of rows of map tiles in game coordinates
    static readonly int GameMapCols = 3; // The number of columns of map tiles in game coordinates
    static readonly int GameMapUpRows = 1; // The number of rows from the upper left corner to the origin of the map in game coordinates (note that the origin is in the lower right corner of the block)
    static readonly int GameMapLeftCols = 1; // The number of columns from the upper left corner to the origin of the map in game coordinates (note that the origin is in the lower right corner of the block)

    #endregion 地图参数

    static readonly int EnkanomiyaMapImageBlockWidth = 1024;

    public EnkanomiyaMapTest() : base(type: MapTypes.Enkanomiya,
        mapSize: new Size(GameMapCols * EnkanomiyaMapImageBlockWidth, GameMapRows * EnkanomiyaMapImageBlockWidth),
        mapOriginInImageCoordinate: new Point2f((GameMapLeftCols + 1) * EnkanomiyaMapImageBlockWidth, (GameMapUpRows + 1) * EnkanomiyaMapImageBlockWidth),
        mapImageBlockWidth: EnkanomiyaMapImageBlockWidth,
        splitRow: 0,
        splitCol: 0)
    {
        ExtractAndSaveFeature(Global.Absolute("Assets/Map/Enkanomiya/Enkanomiya_0_1024.png"));
    }
}