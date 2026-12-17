using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.Common.Map.Maps.Base;
using OpenCvSharp;

namespace BetterGenshinImpact.GameTask.Common.Map.Maps;

/// <summary>
/// stratified abyss
/// Map size changed from 3x3 to 2x2
/// </summary>
public class TheChasmMapTest : SceneBaseMapByTemplateMatch
{
    #region 每次地图扩大都要更新的参数(层岩巨渊无需更新)

    static readonly int GameMapRows = 2; // The number of rows of map tiles in game coordinates
    static readonly int GameMapCols = 2; // The number of columns of map tiles in game coordinates
    static readonly int GameMapUpRows = 1; // The number of rows from the upper left corner to the origin of the map in game coordinates (note that the origin is in the lower right corner of block 0_0)
    static readonly int GameMapLeftCols = 1; // The number of columns from the upper left corner to the origin of the map in game coordinates (note that the origin is in the lower right corner of block 0_0)

    #endregion 每次地图扩大都要更新的参数(层岩巨渊无需更新)

    static readonly int TheChasmMapImageBlockWidth = 1024;

    public TheChasmMapTest() : base(type: MapTypes.TheChasm,
        mapSize: new Size(GameMapCols * TheChasmMapImageBlockWidth, GameMapRows * TheChasmMapImageBlockWidth),
        mapOriginInImageCoordinate: new Point2f((GameMapLeftCols + 1) * TheChasmMapImageBlockWidth, (GameMapUpRows + 1) * TheChasmMapImageBlockWidth),
        mapImageBlockWidth: TheChasmMapImageBlockWidth,
        splitRow: 0,
        splitCol: 0)
    {
        ExtractAndSaveFeature(Global.Absolute("Assets/Map/TheChasm/TheChasm_0_1024.png"));
    }
}