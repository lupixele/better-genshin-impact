using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using System.Text.Json.Serialization;
using BetterGenshinImpact.GameTask.AutoPathing.Model.Enum;

namespace BetterGenshinImpact.GameTask.AutoPathing.Model;

[Serializable]
public class Waypoint
{




    //Exception identification and processing
    public class Misidentification
    {

        //When to handle pathTooFar The path is too far Unrecognized Not recognized
        public List<string> Type { get; set; }= ["unrecognized"];
        //Processing method previousDetectedPoint takes the last recognized point position, mapRecognition large map recognition, ScheduledArrival arrives at a specific time
        public string HandlingMode { get; set; } = "previousDetectedPoint";
        //Self-estimated time
        public int ArrivalTime { get; set; } = 0;
    }
    public class ExtParams
    {
        public Misidentification Misidentification { get; set; } = new();
        public string Description { get; set; } = "";
        //normal mobs,elite elite,legendary legend
        public string MonsterTag { get; set; }
        public bool EnableMonsterLootSplit { get; set; } = false;
    }



    public double X { get; set; }
    public double Y { get; set; }
    
    public ExtParams PointExtParams { get; set; }=new ExtParams();

    /// <summary>
    /// <see cref="WaypointType"/>
    /// </summary>
    public string Type { get; set; } = WaypointType.Path.Code;

    /// <summary>
    /// <see cref="MoveModeEnum"/>
    /// </summary>
    public string MoveMode { get; set; } = MoveModeEnum.Walk.Code;

    /// <summary>
    /// <see cref="ActionEnum"/>
    /// </summary>
    public string? Action { get; set; }
    
    public string? ActionParams { get; set; }
    
    /// <summary>
    /// monsters, specialties
    /// </summary>
    public List<MaterialInfo> Items { get; set; } = [];
}
