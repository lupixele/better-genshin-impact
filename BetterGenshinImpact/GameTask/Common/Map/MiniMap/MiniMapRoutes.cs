using System.Collections.Generic;

namespace BetterGenshinImpact.GameTask.Common.Map.MiniMap;

/// The contents of <summary>minimap_routes.json, exported by map-classifier of bettergi-ops, are updated in pairs with the classification model. </summary>
internal sealed class MiniMapRoutes
{
    /// <summary>Category names, the order is consistent with the model output. </summary>
    public List<string> Classes { get; set; } = [];

    /// <summary>Mapping of category names to map ranges. </summary>
    public Dictionary<string, MiniMapRoute> Routes { get; set; } = [];

    /// <summary>The characteristic block number of the surface type. </summary>
    public MiniMapSurfaceGrid SurfaceGrid { get; set; } = new();
}

/// <summary>A mapping of a category. </summary>
internal sealed class MiniMapRoute
{
    /// The <summary>category contains members, and there are multiple merged categories. </summary>
    public List<MiniMapRouteMember> Members { get; set; } = [];
}

/// <summary>Category member. Surface members only have area IDs, ranging from <see cref="MiniMapSurfaceGrid"/>. </summary>
internal sealed class MiniMapRouteMember
{
    /// <summary> belongs to the map, and the surface members are empty. </summary>
    public string? MapType { get; set; }

    /// <summary>Hierarchical group ID, non-hierarchical members are empty. </summary>
    public string? GroupId { get; set; }

    /// <summary>Floors within the hierarchical group. </summary>
    public List<MiniMapRouteFloor> Floors { get; set; } = [];
}

/// <summary>A floor within a strata group. </summary>
internal sealed class MiniMapRouteFloor
{
    /// <summary>Floor, underground is a negative number. </summary>
    public int Floor { get; set; }
}

/// <summary>The feature blocks covered by the surface class must be divided in the same way as the SplitRow and SplitCol of the map. </summary>
internal sealed class MiniMapSurfaceGrid
{
    /// <summary> belongs to the map. </summary>
    public string MapType { get; set; } = string.Empty;

    /// <summary>Basemap width, pixels. </summary>
    public int MapWidth { get; set; }

    /// <summary>Height of basemap, in pixels. </summary>
    public int MapHeight { get; set; }

    /// <summary>Number of rows. </summary>
    public int Rows { get; set; }

    /// <summary>Number of columns. </summary>
    public int Cols { get; set; }

    /// <summary>Mapping of category names to cell numbers. </summary>
    public Dictionary<string, int[]> Cells { get; set; } = [];
}
