using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.Common.Map.Maps.Base;
using OpenCvSharp;

namespace BetterGenshinImpact.GameTask.Common.Map.Maps;

/// <summary>
/// frost moon
/// </summary>
public class MoonCanonMap : SceneBaseMap
{
    #region 每次地图扩大都要更新的参数

    static readonly int GameMapRows = 9; // The number of rows of map tiles in game coordinates
    static readonly int GameMapCols = 17; // The number of columns of map tiles in game coordinates
    static readonly int GameMapUpRows = 3; // The number of rows from the upper left corner to the origin of the map in game coordinates (note that the origin is in the lower right corner of block 0_0)
    static readonly int GameMapLeftCols = 10; // The number of columns from the upper left corner to the origin of the map in game coordinates (note that the origin is in the lower right corner of block 0_0)

    #endregion 每次地图扩大都要更新的参数

    static readonly int MoonMapImageBlockWidth = 1024;

    public MoonCanonMap() : base(type: MapTypes.MoonCanon,
        mapSize: new Size(GameMapCols * MoonMapImageBlockWidth, GameMapRows * MoonMapImageBlockWidth),
        mapOriginInImageCoordinate: new Point2f((GameMapLeftCols + 1) * MoonMapImageBlockWidth, (GameMapUpRows + 1) * MoonMapImageBlockWidth),
        mapImageBlockWidth: MoonMapImageBlockWidth,
        splitRow: 0,
        splitCol: 0)
    {
        // ExtractAndSaveFeature(Global.Absolute("Assets/Map/MoonCanon/MoonCanon_0_1024.png"));
    }

}
