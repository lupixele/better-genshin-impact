using BetterGenshinImpact.GameTask.AutoPathing.Model.Enum;
using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using BetterGenshinImpact.GameTask.Common.Map.Maps.Base;
using BetterGenshinImpact.Service;

namespace BetterGenshinImpact.GameTask.AutoPathing.Model;

[Serializable]
public class PathingTaskInfo
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }

    public string? Author { get; set; }

    public string? Version { get; set; }

    /// <summary>
    /// The version of BetterGI at the time of production, used for compatibility checking
    /// </summary>
    public string? BgiVersion { get; set; }

    /// <summary>
    /// Task type
    /// <see cref="PathingTaskType"/>
    /// </summary>
    public string Type { get; set; } = string.Empty;
    
    /// <summary>
    /// sort
    /// Tasks in the same folder will be sorted into the scheduler according to Order
    /// </summary>
    public int Order { get; set; } = 0;
    
    /// <summary>
    /// label for display
    /// </summary>
    public string[] Tags { get; set; } = [];

    /// <summary>
    /// Differentiate monster pickups
    /// </summary>
    public bool EnableMonsterLootSplit { get; set; } = false;

    [JsonIgnore]
    public string TypeDesc => PathingTaskType.GetMsgByCode(Type);
    
    /// <summary>
    /// Map name
    /// </summary>
    public string MapName { get; set; } = nameof(MapTypes.Teyvat);
    
    /// <summary>
    /// Default map matching method
    /// SIFT old matching method
    /// TemplateMatch supports layered maps
    /// The data class is created by JSON deserialization, no configuration is passed in by the creator, and the default value is temporarily read from the configuration root (see section 5 of task-context-removal.md)
    /// </summary>
    public string MapMatchMethod { get; set; } = ConfigService.Config!.PathingConditionConfig.MapMatchingMethod;
    
    
    public List<MaterialInfo> Items { get; set; } = [];
    
}
