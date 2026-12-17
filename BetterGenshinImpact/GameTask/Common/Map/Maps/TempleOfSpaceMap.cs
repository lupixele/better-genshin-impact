using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.Common.Map.Maps.Base;
using OpenCvSharp;

namespace BetterGenshinImpact.GameTask.Common.Map.Maps;

/// <summary>
/// Temple of the Sky
/// </summary>
public class TempleOfSpaceMap : SceneBaseMap
{
    #region 每次地图扩大都要更新的参数

    static readonly int GameMapRows = 4; // The number of rows of map tiles in game coordinates
    static readonly int GameMapCols = 3; // The number of columns of map tiles in game coordinates
    static readonly int GameMapUpRows = 1; // The number of rows from the upper left corner to the origin of the map in game coordinates (note that the origin is in the lower right corner of block 0_0)
    static readonly int GameMapLeftCols = 1; // The number of columns from the upper left corner to the origin of the map in game coordinates (note that the origin is in the lower right corner of block 0_0)

    #endregion 每次地图扩大都要更新的参数

    static readonly int TempleOfSpaceMapImageBlockWidth = 1024;

    public TempleOfSpaceMap() : base(type: MapTypes.TempleOfSpace,
        mapSize: new Size(GameMapCols * TempleOfSpaceMapImageBlockWidth, GameMapRows * TempleOfSpaceMapImageBlockWidth),
        mapOriginInImageCoordinate: new Point2f((GameMapLeftCols + 1) * TempleOfSpaceMapImageBlockWidth, (GameMapUpRows + 1) * TempleOfSpaceMapImageBlockWidth),
        mapImageBlockWidth: TempleOfSpaceMapImageBlockWidth,
        splitRow: GameMapRows,
        splitCol: GameMapCols)
    {
        ExtractAndSaveFeature(Global.Absolute("Assets/Map/TempleOfSpace/TempleOfSpace_0_1024.png"));
    }

}