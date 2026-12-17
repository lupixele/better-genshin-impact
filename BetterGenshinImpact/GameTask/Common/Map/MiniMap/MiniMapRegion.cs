using System.Collections.Generic;
using BetterGenshinImpact.GameTask.Common.Map.Maps.Base;

namespace BetterGenshinImpact.GameTask.Common.Map.MiniMap;

/// <summary>
/// The search range corresponding to a category of the classification model.
/// Match these layers when there are layers, match these grids when there are ground table numbers, and match the entire base map when there are neither.
/// </summary>
/// <param name="ClassKey">Category name. </param>
/// <param name="MapType"> belongs to the map. </param>
/// <param name="SurfaceCells">Surface feature block number, equal to row × number of columns + column. </param>
/// <param name="GroupLayers">Group the hierarchical group ID and floor, and expand all members of the merged class. </param>
internal sealed record MiniMapRegion(
    string ClassKey,
    MapTypes MapType,
    IReadOnlyList<int> SurfaceCells,
    IReadOnlyList<(string LayerGroupId, int Floor)> GroupLayers);
