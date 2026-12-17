using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.Common.Map.Maps.Base;
using OpenCvSharp;

namespace BetterGenshinImpact.GameTask.Common.Map.Maps;

/// <summary>
/// ancient holy mountain
/// Map size changed from 4x4 to 2x2
/// </summary>
public class AncientSacredMountainMap : SceneBaseMap
{
    #region 地图参数

    static readonly int GameMapRows = 4; // The number of rows of map tiles in game coordinates
    static readonly int GameMapCols = 4; // The number of columns of map tiles in game coordinates
    static readonly int GameMapUpRows = 1; // The number of rows from the upper left corner to the origin of the map in game coordinates (note that the origin is in the lower right corner of the block)
    static readonly int GameMapLeftCols = 1; // The number of columns from the upper left corner to the origin of the map in game coordinates (note that the origin is in the lower right corner of the block)

    #endregion 地图参数

    static readonly int AncientSacredMountainMapImageBlockWidth = 1024;

    public AncientSacredMountainMap() : base(type: MapTypes.AncientSacredMountain,
        mapSize: new Size(GameMapCols * AncientSacredMountainMapImageBlockWidth, GameMapRows * AncientSacredMountainMapImageBlockWidth),
        mapOriginInImageCoordinate: new Point2f((GameMapLeftCols + 1) * AncientSacredMountainMapImageBlockWidth, (GameMapUpRows + 1) * AncientSacredMountainMapImageBlockWidth),
        mapImageBlockWidth: AncientSacredMountainMapImageBlockWidth,
        splitRow: 0,
        splitCol: 0)
    {
        ExtractAndSaveFeature(Global.Absolute("Assets/Map/AncientSacredMountain/AncientSacredMountain_0_1024.png"));
        ExtractAndSaveFeature(Global.Absolute("Assets/Map/AncientSacredMountain/AncientSacredMountain_-1_1024.webp"));
        Layers = BaseMapLayer.LoadLayers(this);
    }

}