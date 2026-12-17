using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.Common;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml.Linq;
using BetterGenshinImpact.ViewModel.Pages;
using Microsoft.Extensions.Logging;
using BetterGenshinImpact.Model;
using System.Linq;


namespace BetterGenshinImpact.GameTask.AutoPathing.Model;

[Serializable]
public class PathingTask
{
    /// <summary>
    /// actual stored file name
    /// </summary>
    [JsonIgnore]
    public string FileName { get; set; } = string.Empty;

    /// <summary>
    /// actual stored file path
    /// </summary>
    [JsonIgnore]
    public string FullPath { get; set; } = string.Empty;

    public PathingTaskInfo Info { get; set; } = new();
    
    /// <summary>
    /// Path tracing task configuration
    /// </summary>
    public PathingTaskConfig Config { get; set; } = new();
    
    public List<Waypoint> Positions { get; set; } = [];

    public bool HasAction(string actionName)
    {
        return Positions.Exists(p => p.Action == actionName);
    }

    /// <summary>
    /// Get the collection name
    /// </summary>
    /// <returns></returns>
    public string? GetMaterialName()
    {
        if (string.IsNullOrWhiteSpace(FullPath))
        {
            return null;
        }

        // Get MapPathingViewModel.PathJsonPath
        var basePath = MapPathingViewModel.PathJsonPath;

        // Get the relative path of FullPath relative to basePath
        var relativePath = Path.GetRelativePath(basePath, FullPath);
        
        //Calculate how many levels of directories there are in total
        var level = relativePath.Count(c => c == Path.DirectorySeparatorChar);
        
        //Get the name of each level of directory
        var fileNames = relativePath.Split(Path.DirectorySeparatorChar);
        
        // Get ConditionDefinitions collection list
        var conditionDefinition = ConditionDefinitions.Definitions["Collection"];
        var materialList = conditionDefinition.ObjectOptions?.ToList() ?? new List<string>();
        
        //Skip the first directory, i starts from 1, (the first-level directory must not be a collection), compare the name of each collection 
        for (var i = 1; i < level; i++)
        {
            var materialName = fileNames[i];
            if (materialList.Contains(materialName))
            {
                return materialName;
            }
        }
        return null;
    }

    public static PathingTask? BuildFromFilePath(string filePath)
    {
        return BuildFromJson(File.ReadAllText(filePath), filePath);
    }

    /// <summary>
    /// Build tasks from the route body for use by non-landed sources such as reserved archives.
    /// </summary>
    /// <param name="json">Route JSON Text</param>
    /// <param name="logicalPath">
    /// The logical full path of the route. It is only used for file names, logs and identifying collections by directory. The location will not be read.
    /// The warehouse route is passed in the corresponding relative position under User\AutoPathing to make the material identification consistent with the local route.
    /// </param>
    /// <returns>Return null</returns> when the BetterGI version required by the route is higher than the current version
    public static PathingTask? BuildFromJson(string json, string logicalPath)
    {
        var task = JsonSerializer.Deserialize<PathingTask>(json, PathRecorder.JsonOptions) ?? throw new Exception("Failed to deserialize PathingTask");
        task.FileName = Path.GetFileName(logicalPath);
        task.FullPath = logicalPath;
        //Added a flag to distinguish monster pickup
        foreach (var taskPosition in task.Positions)
        {
            taskPosition.PointExtParams.EnableMonsterLootSplit = task.Info.EnableMonsterLootSplit;
        }
        // Compare version numbers BgiVersion
        if (!string.IsNullOrWhiteSpace(task.Info.BgiVersion) && Global.IsNewVersion(task.Info.BgiVersion))
        {
            TaskControl.Logger.LogError("The map tracking task {Name} version number requirement {BgiVersion} is greater than the current BetterGI version number {CurrentVersion} and is prohibited from running. Please update the BetterGI version!", task.FileName, task.Info.BgiVersion, Global.Version);
            TaskControl.Logger.LogError("The map tracking task {Name} version number requirement {BgiVersion} is greater than the current BetterGI version number {CurrentVersion} and is prohibited from running. Please update the BetterGI version!", task.FileName, task.Info.BgiVersion, Global.Version);
            TaskControl.Logger.LogError("The map tracking task {Name} version number requirement {BgiVersion} is greater than the current BetterGI version number {CurrentVersion} and is prohibited from running. Please update the BetterGI version!", task.FileName, task.Info.BgiVersion, Global.Version);
            return null;
        }
        return task;
    }

    public static PathingTask BuildFromJson(string json)
    {
        var task = JsonSerializer.Deserialize<PathingTask>(json, PathRecorder.JsonOptions) ?? throw new Exception("Failed to deserialize PathingTask");
        return task;
    }

    public void SaveToFile(string filePath)
    {
        var json = JsonSerializer.Serialize(this, PathRecorder.JsonOptions);
        File.WriteAllText(filePath, json, new UTF8Encoding(false));
    }
}
