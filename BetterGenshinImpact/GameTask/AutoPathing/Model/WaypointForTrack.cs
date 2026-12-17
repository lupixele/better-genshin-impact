using BetterGenshinImpact.GameTask.Common.Map;
using System;
using BetterGenshinImpact.GameTask.AutoFight.Script;
using BetterGenshinImpact.GameTask.AutoPathing.Model.Enum;
using BetterGenshinImpact.GameTask.Common.Map.Maps;
using BetterGenshinImpact.Service;

namespace BetterGenshinImpact.GameTask.AutoPathing.Model;

[Serializable]
public class WaypointForTrack : Waypoint
{
    // Genshin Impact Coordinate System
    public double GameX { get; set; }

    public double GameY { get; set; }

    // Full map image coordinate system
    public double MatX { get; set; }

    public double MatY { get; set; }
    
    public string MapName { get; set; }
    
    public string MapMatchMethod { get; set; }
    
    //Anomaly identification
    public Misidentification Misidentification { get; set; } = new();
    
    //monster tag
    public string MonsterTag { get; set; } ="";
    //Distinguish monster pickup, the monster tag will only take effect when it is true
    public bool EnableMonsterLootSplit{ get; set; } = false;

    /// <summary>
    /// If the action of combat_script exists, this value will exist
    /// </summary>
    public CombatScript? CombatScript { get; set; }

    /// <summary>
    /// LogOutput specific
    /// </summary>
    public string? LogInfo { get; set; }

    public WaypointForTrack(Waypoint waypoint, string mapName, string? mapMatchMethod)
    {
        Type = waypoint.Type;
        MoveMode = waypoint.MoveMode;
        Action = waypoint.Action;
        ActionParams = waypoint.ActionParams;
        GameX = waypoint.X;
        GameY = waypoint.Y;
        MapName = mapName;
        // Coordinate system conversion
        // The data class has no incoming configuration from the creator, and temporarily reads the configuration root (see section 5 of task-context-removal.md)
        mapMatchMethod ??= ConfigService.Config!.PathingConditionConfig.MapMatchingMethod;
        MapMatchMethod = mapMatchMethod;
        var MatP = MapManager.GetMap(mapName, MapMatchMethod).ConvertGenshinMapCoordinatesToImageCoordinates(new OpenCvSharp.Point2f((float)waypoint.X, (float)waypoint.Y));
        MatX = MatP.X;
        MatY = MatP.Y;
        X = MatX;
        Y = MatY;
        if (waypoint.Action == ActionEnum.CombatScript.Code)
        {
            if (waypoint.ActionParams is { } str)
            {
                CombatScript = CombatScriptParser.ParseContext(str, false);
            }
        }
        else if (waypoint.Action == ActionEnum.LogOutput.Code)
        {
            if (waypoint.ActionParams is not null)
            {
                LogInfo = waypoint.ActionParams;
            }
        }
        // There is no need to add variable parsing here unless necessary. It is recommended to put low-time-consuming parsing in Handler.
    }
}