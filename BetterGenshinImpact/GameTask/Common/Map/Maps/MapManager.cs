using System.Collections.Generic;
using BetterGenshinImpact.GameTask.Common.Map.Maps.Base;
using BetterGenshinImpact.Service;

namespace BetterGenshinImpact.GameTask.Common.Map.Maps;

public static class MapManager
{
    private static readonly Dictionary<string, ISceneMap> _maps = new();
    private static readonly object LockObject = new();

    public static ISceneMap GetMap(string mapName, string matchingMethod)
    {
        return GetMap(MapTypesExtensions.ParseFromName(mapName), matchingMethod);
    }


    /// <summary>
    /// Get a map instance of the specified type
    /// </summary>
    /// <param name="mapType">Map Type</param>
    /// <param name="matchingMethod">Map matching method</param>
    /// <returns>Map instance</returns>
    public static ISceneMap GetMap(MapTypes mapType, string matchingMethod)
    {
        if (string.IsNullOrEmpty(matchingMethod))
        {
            // There is no creator of the static entry who can pass parameters and temporarily read the configuration root (see section 5 of task-context-removal.md)
            matchingMethod = ConfigService.Config!.PathingConditionConfig.MapMatchingMethod;
        }
        string key = $"{mapType}_{matchingMethod}";

        if (_maps.TryGetValue(key, out var map))
        {
            return map;
        }

        lock (LockObject)
        {
            // double check lock
            if (_maps.TryGetValue(key, out map))
            {
                return map;
            }

            map = CreateMap(mapType, matchingMethod);
            _maps[key] = map;
            return map;
        }
    }

    private static ISceneMap CreateMap(MapTypes mapType, string matchingMethod)
    {
        if (matchingMethod == "SIFT")
        {
            return mapType switch
            {
                MapTypes.Teyvat => new TeyvatMap(),
                MapTypes.TheChasm => new TheChasmMap(),
                MapTypes.Enkanomiya => new EnkanomiyaMap(),
                MapTypes.AncientSacredMountain => new AncientSacredMountainMap(),
                MapTypes.SeaOfBygoneEras => new SeaOfBygoneErasMap(),
                MapTypes.TempleOfSpace => new TempleOfSpaceMap(),
                MapTypes.MoonCanon => new MoonCanonMap(),
                _ => throw new System.ArgumentException($"Unknown map type: {mapType}", nameof(mapType))
            };
        }
        else
        {
            return mapType switch
            {
                MapTypes.Teyvat => new TeyvatMapTest(),
                MapTypes.TheChasm => new TheChasmMapTest(),
                MapTypes.Enkanomiya => new EnkanomiyaMapTest(),
                MapTypes.AncientSacredMountain => new AncientSacredMountainMap(),
                MapTypes.SeaOfBygoneEras => new SeaOfBygoneErasMap(),
                MapTypes.TempleOfSpace => new TempleOfSpaceMap(),
                MapTypes.MoonCanon => new MoonCanonMap(),
                _ => throw new System.ArgumentException($"Unknown map type: {mapType}", nameof(mapType))
            };
        }
    }
}