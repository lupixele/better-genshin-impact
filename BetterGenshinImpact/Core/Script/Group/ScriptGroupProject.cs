using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recorder;
using BetterGenshinImpact.Core.Script.Project;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.AutoPathing;
using BetterGenshinImpact.GameTask.AutoPathing.Model;
using BetterGenshinImpact.GameTask.Shell;
using BetterGenshinImpact.ViewModel.Pages;
using CommunityToolkit.Mvvm.ComponentModel;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Dynamic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Service;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Core.Script.Group;

public partial class ScriptGroupProject : ObservableObject
{
    [ObservableProperty]
    private int _index;

    /// <summary>
    /// Theoretically it is the file name
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Theoretically, it is the relative path from the root directory of the current type of script to the directory where the script file is located.
    /// but:
    /// 1. The file name of the JS script is the internal name, and the folder name is the folder where the script is located. This is also the unique identifier.
    /// 2. The file name of the KeyMouse script is the same as the folder name, and the folder name is temporarily meaningless.
    /// 3. The Pathing file name is the file name of the actual script, and the folder name is the relative directory where the script is located.
    /// </summary>
    public string FolderName { get; set; } = string.Empty;

    [ObservableProperty]
    private string _type = string.Empty;

    [JsonIgnore]
    public string TypeDesc => ScriptGroupProjectExtensions.TypeDescriptions[Type];

    [ObservableProperty]
    private string _status = string.Empty;

    [JsonIgnore]
    public string StatusDesc => ScriptGroupProjectExtensions.StatusDescriptions[Status];

    /// <summary>
    /// execution cycle
    /// If it is not in ScheduleDescriptions, it will be treated as a custom Cron expression.
    /// </summary>
    [ObservableProperty]
    private string _schedule = string.Empty;

    [JsonIgnore]
    public string ScheduleDesc => ScriptGroupProjectExtensions.ScheduleDescriptions.GetValueOrDefault(Schedule, "Custom cycle");

    [ObservableProperty]
    private int _runNum = 1;

    [JsonIgnore]
    public ScriptProject? Project { get; set; }

    public ExpandoObject? JsScriptSettingsObject { get; set; }

    /// <summary>
    /// Configuration group to which it belongs
    /// </summary>
    [JsonIgnore]
    public ScriptGroup? GroupInfo { get; set; }

    private bool? _nextFlag = false;
    private bool? _skipFlag = false;

    /// <summary>
    /// Next execution from this flag
    /// </summary>
    [JsonIgnore]
    public bool? NextFlag
    {
        get => _nextFlag;
        set => SetProperty(ref _nextFlag, value);
    }

    /// <summary>
    /// skip sign
    /// </summary>
    [JsonIgnore]
    public bool? SkipFlag
    {
        get => _skipFlag;
        set => SetProperty(ref _skipFlag, value);
    }
    
    
    [ObservableProperty]
    private bool? _allowJsNotification = true;

    [ObservableProperty]
    private string? _allowJsHTTPHash = "";

    /// <summary>
    /// Whether to allow JS scripts to send HTTP requests is controlled by verifying the Hash.
    /// </summary>
    [JsonIgnore]
    public bool AllowJsHTTP
    {
        get
        {
            return GetHttpAllowedUrlsHash() == AllowJsHTTPHash;
        }
    }


    public ScriptGroupProject()
    {
    }

    public ScriptGroupProject(ScriptProject project)
    {
        Name = project.Manifest.Name;
        FolderName = project.FolderName;
        Status = "Enabled";
        Schedule = "Daily";
        Project = project;
        Type = "Javascript";
    }

    /// <summary>
    ///
    /// </summary>
    /// <param name="name"></param>
    /// <param name="folder"></param>
    /// <param name="type">KeyMouse|Pathing</param>
    public ScriptGroupProject(string name, string folder, string type)
    {
        Name = name;
        FolderName = folder;
        Status = "Enabled";
        Schedule = "Daily";
        Project = null; // Not a JS script
        Type = type;
    }

    public static ScriptGroupProject BuildKeyMouseProject(string name)
    {
        return new ScriptGroupProject(name, name, "KeyMouse");
    }

    public static ScriptGroupProject BuildShellProject(string command)
    {
        return new ScriptGroupProject(command, "", "Shell");
    }

    public static ScriptGroupProject BuildPathingProject(string name, string folder)
    {
        return new ScriptGroupProject(name, folder, "Pathing");
    }

    /// <summary>
    /// Find ScriptProject by FolderName
    /// </summary>
    public void BuildScriptProjectRelation()
    {
        if (string.IsNullOrEmpty(FolderName))
        {
            throw new Exception("FolderName is empty");
        }
        Project = new ScriptProject(FolderName);
    }

    public string GetHttpAllowedUrlsHash()
    {
        if (Project == null)
        {
            BuildScriptProjectRelation();
        }
        if (Project == null)
        {
            return "";
        }
        return string.Join("|", Project.Manifest.HttpAllowedUrls);
    }

    /// <summary>
    /// Configure root. ScriptGroupProject is a JSON deserialized data class. No creator can pass in the configuration and temporarily read the configuration root (see task-context-removal.md Section 5)
    /// </summary>
    private static AllConfig Config => ConfigService.Config!;

    /// <summary>
    /// Execute the current script project using the running environment and cancellation token of the top-level task to which it belongs.
    /// </summary>
    /// <param name="runtime">The running environment of the top-level task to which <param name="runtime"> belongs. Scripts, keyboard and mouse macros, pathfinding, and Shell all operate on it. </param>
    /// The cancellation token of the top-level task to which <param name="ct"> belongs. </param>
    public async Task Run(GameRuntime runtime, CancellationToken ct)
    {
        if (Type == "Javascript")
        {
            if (Project == null)
            {
                throw new Exception("JS script not initialized");
            }
            JsScriptSettingsObject ??= new ExpandoObject();

            // Clean invalid values ​​in configuration
            CleanInvalidSettingsValues();

            var pathingPartyConfig = GroupInfo?.Config.PathingConfig;
            await Project.ExecuteAsync(runtime, JsScriptSettingsObject, pathingPartyConfig, ct);
        }
        else if (Type == "KeyMouse")
        {
            // load and execute
            var json = await File.ReadAllTextAsync(Global.Absolute(@$"User\KeyMouseScript\{Name}"), ct);
            await KeyMouseMacroPlayer.PlayMacro(runtime, json, ct, false);
        }
        else if (Type == "Pathing")
        {
            // load and execute
            ct.ThrowIfCancellationRequested();
            var task = PathingTask.BuildFromFilePath(Path.Combine(MapPathingViewModel.PathJsonPath, FolderName, Name));
            if (task == null)
            {
                return;
            }
            var pathingTask = new PathExecutor(runtime, Config, ct);
            pathingTask.PartyConfig = GroupInfo?.Config.PathingConfig;
            if (!pathingTask.PartyConfig.Enabled || pathingTask.PartyConfig.AutoPickEnabled)
            {
                TaskTriggerDispatcher.Instance().AddTrigger("AutoPick", null);
            }
            // Use the results of this route to determine success and avoid reading the executor's legacy status.
            var pathingResult = await pathingTask.Pathing(task);

            if (!pathingResult.IsSuccess)
            {
                TaskControl.Logger.LogWarning($"This tracking script did not complete normally!");
            }
        }
        else if (Type == "Shell")
        {
            ShellConfig? shellConfig = null;
            if (GroupInfo?.Config.EnableShellConfig ?? false)
            {
                shellConfig = GroupInfo?.Config.ShellConfig;
            }

            await new ShellTask(runtime).RunAsync(ShellTaskParam.BuildFromConfig(Name, shellConfig ?? new ShellConfig()), ct);
        }
    }

    partial void OnTypeChanged(string value)
    {
        OnPropertyChanged(nameof(TypeDesc));
    }

    partial void OnStatusChanged(string value)
    {
        OnPropertyChanged(nameof(StatusDesc));
    }

    partial void OnScheduleChanged(string value)
    {
        OnPropertyChanged(nameof(ScheduleDesc));
    }

    /// <summary>
    /// Clean up invalid values ​​in JsScriptSettingsObject that are not in the Options list defined in settings.json
    /// </summary>
    private void CleanInvalidSettingsValues()
    {
        if (Project == null || JsScriptSettingsObject == null)
        {
            return;
        }

        try
        {
            // Load the configuration items defined in settings.json
            var settingItems = Project.Manifest.LoadSettingItems(Project.ProjectPath);
            if (settingItems.Count == 0)
            {
                return;
            }

            var settingsDict = JsScriptSettingsObject as IDictionary<string, object?>;
            if (settingsDict == null)
            {
                return;
            }

            // Traverse all multi-checkbox type configuration items
            foreach (var item in settingItems.Where(i => i.Type == "multi-checkbox"))
            {
                if (!settingsDict.ContainsKey(item.Name))
                {
                    continue;
                }

                // Get the currently saved value
                var savedValue = settingsDict[item.Name];
                List<string>? checkedValues = null;

                if (savedValue is List<string> stringList)
                {
                    checkedValues = stringList;
                }
                else if (savedValue is List<object> objectList)
                {
                    checkedValues = objectList.Select(i => (string)i).ToList();
                    settingsDict[item.Name] = checkedValues;
                }

                // Clean up invalid values ​​that are not in the Options list
                if (checkedValues != null && item.Options != null)
                {
                    checkedValues.RemoveAll(value => !item.Options.Contains(value));
                }
            }
        }
        catch (Exception ex)
        {
            // Failure to clean up does not affect script execution, only logs are recorded.
            TaskControl.Logger.LogDebug(ex, "Exception while cleaning invalid values ​​in JS script configuration");
        }
    }
}
public class ScriptGroupProjectExtensions
{
    public static readonly Dictionary<string, string> TypeDescriptions = new()
    {
        { "Javascript", "JS Script" },
        { "KeyMouse", "Keyboard/Mouse Script" },
        { "Pathing", "Map Tracking" },
        { "Shell", "Shell" }
    };

    public static readonly Dictionary<string, string> StatusDescriptions = new()
    {
        { "Enabled", "enable" },
        { "Disabled", "Disable" }
    };

    public Dictionary<string, string> GetStatusDescriptions()
    {
        return StatusDescriptions;
    }

    public static readonly Dictionary<string, string> ScheduleDescriptions = new()
    {
        { "Daily", "daily" },
        { "EveryTwoDays", "Two days apart" },
        { "Monday", "Every Monday" },
        { "Tuesday", "Every Tuesday" },
        { "Wednesday", "every Wednesday" },
        { "Thursday", "every Thursday" },
        { "Friday", "every friday" },
        { "Saturday", "every Saturday" },
        { "Sunday", "every sunday" }
    };

    public Dictionary<string, string> GetScheduleDescriptions()
    {
        return ScheduleDescriptions;
    }
}
