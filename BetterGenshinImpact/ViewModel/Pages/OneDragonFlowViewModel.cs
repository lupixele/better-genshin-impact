using System;
using System.Collections.Generic;
using BetterGenshinImpact.Model;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Script;
using BetterGenshinImpact.Core.Script.Group;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.AutoDomain;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.OneDragon;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.GameTask.SoloTask.Execution;
using BetterGenshinImpact.Service.Instance;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.Service;
using BetterGenshinImpact.Service.Notification;
using BetterGenshinImpact.Service.Notification.Model.Enum;
using BetterGenshinImpact.View.Windows;
using BetterGenshinImpact.ViewModel.Pages.View;
using BetterGenshinImpact.ViewModel.Resin;
using CommunityToolkit.Mvvm.Input;
using Newtonsoft.Json;
using BetterGenshinImpact.Core.Script.Project;
using BetterGenshinImpact.Service.Interface;
using System.Collections.Specialized;
using Wpf.Ui.Violeta.Controls;

namespace BetterGenshinImpact.ViewModel.Pages;

public partial class OneDragonFlowViewModel : ViewModel
{
    private readonly ILogger<OneDragonFlowViewModel> _logger = App.GetLogger<OneDragonFlowViewModel>();

    public static readonly string OneDragonFlowConfigFolder = OneDragonFlowConfigStore.Folder;

    /// <summary>
    /// The display state of the one-stop start button is shared with the independent task page button <see cref="BetterGenshinImpact.View.Controls.SoloTaskButton"/>
    /// </summary>
    public SoloTaskButtonState OneDragonSoloTaskState { get; } = new(OneDragonTask.TaskId);

    /// <summary>
    /// One-stop button status refresh and start, stop, and multi-instance management processes
    /// </summary>
    private readonly SoloTaskButtonController _soloTaskButtonController;

    /// <summary>
    /// Whether there was an instance running a dragon during the last refresh, used to re-read the cumulative number of boss defeats at the end of the run
    /// </summary>
    private bool _wasOneDragonRunning;

    [ObservableProperty] private ObservableCollection<OneDragonTaskItem> _taskList =
        new(OneDragonTaskItem.BuiltInTaskNames.Select(name => new OneDragonTaskItem(name)));


    [ObservableProperty] private OneDragonTaskItem _selectedTask;

    partial void OnSelectedTaskChanged(OneDragonTaskItem value)
    {
        if (value != null)
        {
            InputScriptGroupName = value.Name;
        }
    }

    // Other properties and methods...
    [ObservableProperty] private string _inputScriptGroupName = string.Empty;

    [ObservableProperty]
    private ObservableCollection<OneDragonTaskItem> _playTaskList = new ObservableCollection<OneDragonTaskItem>();

    [ObservableProperty]
    private ObservableCollection<ScriptGroup> _scriptGroups = new ObservableCollection<ScriptGroup>();

    [ObservableProperty] private ObservableCollection<ScriptGroup> _scriptGroupsdefault =
        new(OneDragonTaskItem.BuiltInTaskNames.Select(name => new ScriptGroup { Name = name }));

    private readonly string _scriptGroupPath = Global.Absolute(@"User\ScriptGroup");
    
    public void ReadScriptGroup()
    {
        try
        {
            if (!Directory.Exists(_scriptGroupPath))
            {
                Directory.CreateDirectory(_scriptGroupPath);
            }

            ScriptGroups.Clear();
            foreach (var group in _scriptGroupsdefault)
            {
                ScriptGroups.Add(group);
            }

            var files = Directory.GetFiles(_scriptGroupPath, "*.json");
            foreach (var file in files)
            {
                try
                {
                    var json = File.ReadAllText(file);
                    var group = ScriptGroup.FromJson(json);

                    var nst = Config.NextScheduledTask.Find(item => item.Item1 == group.Name);
                    foreach (var item in group.Projects)
                    {
                        item.NextFlag = false;
                        if (nst != default)
                        {
                            if (nst.Item2 == item.Index && nst.Item3 == item.FolderName && nst.Item4 == item.Name)
                            {
                                item.NextFlag = true;
                            }
                        }
                    }

                    ScriptGroups.Add(group);
                }
                catch (Exception e)
                {
                    _logger.LogInformation(e, "Failed while reading configuration group configuration");
                }
            }

            ScriptGroups = new ObservableCollection<ScriptGroup>(ScriptGroups.OrderBy(g => g.Index));
        }
        catch (Exception e)
        {
            _logger.LogInformation(e, "Failed while reading configuration group configuration");
        }
    }

    private async void AddNewTaskGroup()
    {
        // This method is now handled by Popup in XAML and can be left empty or can be removed
        // The actual logic has been moved to the ProcessSelectedGroups method
    }

    public void ProcessSelectedGroups(List<string> selectedGroupNames)
    {
        if (selectedGroupNames == null || !selectedGroupNames.Any())
        {
            return;
        }

        int pickTaskCount = selectedGroupNames.Count;
        
        foreach (var selectedGroupName in selectedGroupNames)
        {
            var taskItem = new OneDragonTaskItem(selectedGroupName)
            {
                IsEnabled = true
            };
            taskItem.Id = GenerateUniqueTaskId();
            
            var names = selectedGroupName.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(name => name.Trim())
                .ToList();
            bool containsAnyDefaultGroup =
                names.Any(name => ScriptGroupsdefault.Any(defaultSg => defaultSg.Name == name));
                
            if (containsAnyDefaultGroup)
            {
                int lastDefaultGroupIndex = -1;
                for (int i = TaskList.Count - 1; i >= 0; i--)
                {
                    if (ScriptGroupsdefault.Any(defaultSg => defaultSg.Name == TaskList[i].Name))
                    {
                        lastDefaultGroupIndex = i;
                        break;
                    }
                }
                if (lastDefaultGroupIndex >= 0)
                {
                    TaskList.Insert(lastDefaultGroupIndex + 1, taskItem);
                }
                else
                {
                    TaskList.Insert(0, taskItem);
                }
                if (pickTaskCount == 1)
                {
                    Toast.Success("One-stop task added successfully");
                }
            }
            else
            {
                TaskList.Add(taskItem);
                if (pickTaskCount == 1)
                {
                    Toast.Success("Configuration group added successfully");
                }
            }
        }
        if (pickTaskCount > 1)
        {
            Toast.Success(pickTaskCount + "tasks added successfully");  
        }
    }

    // The original OnStartMultiScriptGroupAsync method has been removed and the functionality has been moved to XAML Popup
    
    [ObservableProperty] private ObservableCollection<OneDragonFlowConfig> _configList = [];
    /// <summary>
    /// Current effective configuration
    /// </summary>
    [ObservableProperty] private OneDragonFlowConfig? _selectedConfig;

    [ObservableProperty] private List<string> _craftingBenchCountry = ["Fontaine", "rice wife", "Liyue", "Mond"];

    [ObservableProperty] private List<string> _adventurersGuildCountry = ["nordekale", "Fontaine", "rice wife", "Liyue", "Mond"];

    [ObservableProperty] private List<string> _domainNameList = ["", ..MapLazyAssets.Get().DomainNameList];

    [ObservableProperty] private List<string> _completionActionList = ["none", "Close game", "Close software", "Close games and software", "Shut down"];

    [ObservableProperty] private List<string> _sundayEverySelectedValueList = ["","1", "2", "3"];
    
    [ObservableProperty] private List<string> _sundaySelectedValueList = ["","1", "2", "3"];

    [ObservableProperty] private List<string> _secretTreasureObjectList = ["Fabric","Transient Resin","Hero's Wit","Wanderer's Advice","Mystic Enhancement Ore","Mora","Sanctifying Essence","Sanctifying Unction"];
    
    [ObservableProperty] private List<string> _sereniteaPotTpTypes = ["map transfer", "Dust Song Pot Props"];

    [ObservableProperty] private AutoFightViewModel? _autoFightViewModel;
    
    public AllConfig Config { get; set; }
    /// <summary>Shares the resin entrance of the global secret realm setting with the independent mission page. </summary>
    public ResinUsageEntryViewModel DomainResin { get; }

    /// <summary>
    /// Create a one-stop page ViewModel
    /// </summary>
    /// <param name="config">Configuration root: singleton </param> injected by DI container
    /// <param name="instanceService">Multi-instance connection and independent task operation service</param>
    /// <param name="soloTaskRegistry">Independent task registry</param>
    /// <param name="configService">Configure the service and save the configuration to disk for the target instance to read before starting it</param>
    /// <param name="dialogs">Public resin pop-up service. </param>
    public OneDragonFlowViewModel(AllConfig config, InstanceService instanceService,
        SoloTaskRegistry soloTaskRegistry, IConfigService configService, IResinSettingsDialogs? dialogs = null)
    {
        Config = config;
        var domainConfig = Config.AutoDomainConfig;
        DomainResin = ResinUsageConfigBinding.Create("Auto Domain", AutoDomainTask.ResinCapability, domainConfig,
            domainConfig.EnsureResinUsage, value => domainConfig.ResinUsage = value, dialogs);
        AutoFightViewModel = new AutoFightViewModel(Config);

        // The start button reuses the button behavior of independent tasks: a single instance starts and stops directly, and multiple instances open the instance management window.
        _soloTaskButtonController = new SoloTaskButtonController(instanceService, soloTaskRegistry, configService,
            [OneDragonSoloTaskState]);
        _soloTaskButtonController.Refreshed += OnSoloTaskButtonRefreshed;
        OneDragonFlowConfigStore.AutoBossCompletedRunCountSaved += OnAutoBossCompletedRunCountSaved;

        ConfigList.CollectionChanged += (sender, e) =>
        {
            if (e.NewItems != null)
            {
                foreach (OneDragonFlowConfig newItem in e.NewItems)
                {
                    newItem.PropertyChanged += ConfigPropertyChanged;
                }
            }

            if (e.OldItems != null)
            {
                foreach (OneDragonFlowConfig oldItem in e.OldItems)
                {
                    oldItem.PropertyChanged -= ConfigPropertyChanged;
                }
            }
        };

        TaskList.CollectionChanged += (sender, e) =>
        {
            if (e.NewItems != null)
            {
                foreach (OneDragonTaskItem newItem in e.NewItems)
                {
                    newItem.PropertyChanged += TaskPropertyChanged;
                }
            }

            if (e.OldItems != null)
            {
                foreach (OneDragonTaskItem oldItem in e.OldItems)
                {
                    oldItem.PropertyChanged -= TaskPropertyChanged;
                }
            }
            if (e.Action == NotifyCollectionChangedAction.Move)
            {
                SaveConfig();
            }
        };
    }

    public override void OnNavigatedTo()
    {
        InitConfigList();
    }

    private void InitConfigList()
    {
        Directory.CreateDirectory(OneDragonFlowConfigFolder);
        // Read all json configurations in the folder, in order of creation time
        var configFiles = Directory.GetFiles(OneDragonFlowConfigFolder, "*.json");
        var configs = new List<OneDragonFlowConfig>();

        OneDragonFlowConfig? selected = null;
        foreach (var configFile in configFiles)
        {
            var json = File.ReadAllText(configFile);
            var config = JsonConvert.DeserializeObject<OneDragonFlowConfig>(json);
            if (config != null)
            {
                configs.Add(config);
                if (config.Name == Config.SelectedOneDragonFlowConfigName)
                {
                    selected = config;
                }
            }
        }

        if (selected == null)
        {
            if (configs.Count > 0)
            {
                selected = configs[0];
            }
            else
            {
                selected = new OneDragonFlowConfig
                {
                    Name = "Default configuration"
                };
                configs.Add(selected);
            }
        }

        ConfigList.Clear();
        foreach (var config in configs)
        {
            ConfigList.Add(config);
        }

        SelectedConfig = selected;
        LoadDisplayTaskListFromConfig(); // Load DisplayTaskList from configuration file
        SetSomeSelectedConfig(SelectedConfig);
    }

    // New method: Load DisplayTaskList from configuration file

    public void LoadDisplayTaskListFromConfig()
    {
        if (SelectedConfig == null || SelectedConfig.TaskEnabledList == null)
        {
            return;
        }

        TaskList.Clear();
        foreach (var taskItem in OneDragonTaskItem.CreateListFromConfig(SelectedConfig))
        {
            TaskList.Add(taskItem);
        }
    }

    [RelayCommand]
    private void DeleteConfigDisplayTaskListFromConfig()
    {
        if (SelectedConfig == null || SelectedTask == null)
        {
            Toast.Warning("Please select the configuration group and task first");
            return;
        }

        var itemToDelete = TaskList.FirstOrDefault(t => t.Id == SelectedTask.Id);
        if (itemToDelete != null)
        {
            TaskList.Remove(itemToDelete);
            Toast.Information("Already deleted");
        }
    }

    [RelayCommand]
    private void OnConfigDropDownChanged()
    {
        SetSomeSelectedConfig(SelectedConfig);
        SelectedTask = null;
    }

    public void SaveConfig()
    {
        if (SelectedConfig == null)
        {
            return;
        }

        SelectedConfig.TaskDefinitions.Clear();
        SelectedConfig.TaskEnabledList.Clear();
        SelectedConfig.TaskOrder.Clear();
        foreach (var task in TaskList)
        {
            SelectedConfig.TaskDefinitions[task.Id] = task.Name;
            SelectedConfig.TaskEnabledList[task.Id] = task.IsEnabled;
            SelectedConfig.TaskOrder.Add(task.Id);
        }

        WriteConfig(SelectedConfig);
    }
    
    [RelayCommand]
    private void AddTaskGroup()
    {
        // Trigger the event displayed in the pop-up window and let the View layer handle it
        // We can notify the View to display the pop-up window through an attribute
        ShouldShowAddTaskGroupPopup = true;
    }
    
    [ObservableProperty]
    private bool _shouldShowAddTaskGroupPopup = false;

    [RelayCommand]
    private void SaveActionConfig()
    {
        SaveConfig();
        Toast.Information("Sort saved");
    }

    [RelayCommand]
    private void OnStrategyDropDownOpened(string type)
    {
        AutoFightViewModel?.OnStrategyDropDownOpened(type);
    }

    [RelayCommand]
    private void ResetAutoBossCompletedRunCount()
    {
        if (SelectedConfig == null)
        {
            return;
        }

        SelectedConfig.AutoBossCompletedRunCount = 0;
        Toast.Information("The accumulated number of successful boss defeats and rewards has been cleared.");
    }

    public void SetSomeSelectedConfig(OneDragonFlowConfig? selected)
    {
        if (SelectedConfig != null)
        {
            Config.SelectedOneDragonFlowConfigName = SelectedConfig.Name;
            foreach (var task in TaskList)
            {
                if (SelectedConfig.TaskEnabledList.TryGetValue(task.Id, out var value))
                {
                    task.IsEnabled = value;
                }
            }

            LoadDisplayTaskListFromConfig();
        }
    }

    private async void TaskPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        await Task.Delay(100); //Wait for it to load before saving.
        SaveConfig();
    }

    private void ConfigPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not OneDragonFlowConfig config)
        {
            return;
        }

        // The callback for the cumulative number of leader defeats comes from the task thread. To save the configuration, you need to access the WPF task list and uniformly schedule it back to the UI thread.
        if (Application.Current?.Dispatcher is { } dispatcher && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(() => ConfigPropertyChanged(sender, e));
            return;
        }

        if (ReferenceEquals(config, SelectedConfig))
        {
            SaveConfig();
            return;
        }

        WriteConfig(config);
    }

    public void WriteConfig(OneDragonFlowConfig? config)
    {
        if (config == null)
        {
            return;
        }

        try
        {
            // Atomic writes: A dragon running in another instance may be reading this file
            OneDragonFlowConfigStore.Write(config);
        }
        catch (Exception e)
        {
            _logger.LogDebug(e, "Failed to save configuration");
            Toast.Error("Failed to save configuration");
        }
    }
    
    private bool _autoRun = true;
    
    [RelayCommand]
    private void OnLoaded()
    {
        // Run once when the component is first loaded.
        if (!_autoRun)
        {
            return;
        }
        _autoRun = false;
        //
        var cmdOptions = CommandLineOptions.Instance;
        if (cmdOptions.Action == CommandLineAction.StartOneDragon)
        {
            // Start a train via command line parameters.
            if (cmdOptions.OneDragonConfigName != null)
            {
                // Extract the one-stop configuration name from the command line parameters.
                _logger.LogInformation($"One-stop configuration specified by parameters: {cmdOptions.OneDragonConfigName}");
                var argsOneDragonConfig = ConfigList.FirstOrDefault(x =>
                    string.Equals(x.Name, cmdOptions.OneDragonConfigName, StringComparison.Ordinal));
                if (argsOneDragonConfig != null)
                {
                    // Set the configuration and the configuration drop-down box will be selected.
                    SelectedConfig = argsOneDragonConfig;
                    // Call the selected update function.
                    OnConfigDropDownChanged();
                }
                else
                {
                    _logger.LogWarning("Not found, please check.");
                }
            }
            // Asynchronous execution of one-stop: the command line is only for the current instance and does not open the instance management window
            Toast.Information($"One-stop command line{SelectedConfig?.Name}」。");
            _ = StartOnCurrentInstanceAsync();
        }
    }

    /// <summary>
    /// Unified entry for one-stop startup buttons and shortcut keys: start or stop directly when using a single instance, and open the instance management window when using multiple instances.
    /// </summary>
    /// <param name="taskId">Task identification, fixed as one-stop </param>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task ManageSoloTask(string taskId)
    {
        return _soloTaskButtonController.ManageAsync(taskId, BuildOneDragonDefinitionAsync);
    }

    /// <summary>
    /// Generate task parameters according to the currently selected one-stop configuration. Before generation, write the modifications to the interface into the configuration file and remove the "execution from now on" mark (only takes effect once)
    /// </summary>
    /// <returns>Task parameters; prompts and returns null</returns> when there is no configured or enabled task
    public OneDragonParam? CreateOneDragonParam()
    {
        // The shortcut key may be triggered when the one-stop page has never been opened. In this case, the configuration list is loaded first.
        if (SelectedConfig == null)
        {
            InitConfigList();
        }

        if (SelectedConfig == null || !TaskList.Any(t => t.IsEnabled))
        {
            Toast.Warning("Please select a task first");
            return null;
        }

        // The target instance reads the one-stop configuration from the file
        SaveConfig();

        var startTaskId = SelectedConfig.NextTaskId;
        if (!string.IsNullOrEmpty(startTaskId))
        {
            SelectedConfig.NextTaskId = string.Empty;
            LoadDisplayTaskListFromConfig();
            SaveConfig();
        }

        return new OneDragonParam
        {
            ConfigName = SelectedConfig.Name,
            StartTaskId = string.IsNullOrEmpty(startTaskId) ? null : startTaskId
        };
    }

    /// <summary>
    /// Generate startup definition according to the currently selected one-stop configuration
    /// </summary>
    /// <returns>Start definition; return null</returns> when verification fails
    private Task<SoloTaskStartDefinition?> BuildOneDragonDefinitionAsync()
    {
        var param = CreateOneDragonParam();
        return Task.FromResult(param is null
            ? null
            : _soloTaskButtonController.CreateDefinition(OneDragonTask.TaskId, param));
    }

    /// <summary>
    /// Start a one-stop service in the current instance (command line entry)
    /// </summary>
    private async Task StartOnCurrentInstanceAsync()
    {
        try
        {
            var definition = await BuildOneDragonDefinitionAsync();
            if (definition is null)
            {
                return;
            }

            var response = await _soloTaskButtonController.StartOnCurrentInstanceAsync(definition);
            if (!response.Accepted)
            {
                Toast.Warning(response.ErrorMessage ?? "The current instance refuses to start a dragon.");
            }
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Failed to start one-stop service from command line");
            Toast.Error($"Failed to start one-stop service from command line: {e.Message}");
        }
    }

    /// <summary>
    /// After any instance is finished running, Yilong re-reads the cumulative number of leader defeats from the file: the cumulative results in the sub-instance will not be automatically synchronized to this process.
    /// </summary>
    private void OnSoloTaskButtonRefreshed(object? sender, EventArgs e)
    {
        var isRunning = OneDragonSoloTaskState.ActiveRunCount > 0;
        if (_wasOneDragonRunning && !isRunning)
        {
            ReloadAutoBossCompletedRunCounts();
        }

        _wasOneDragonRunning = isRunning;
    }

    /// <summary>
    /// Update the loaded configuration with the accumulated number of boss defeats in the file
    /// </summary>
    private void ReloadAutoBossCompletedRunCounts()
    {
        foreach (var config in ConfigList)
        {
            if (OneDragonFlowConfigStore.TryReadAutoBossCompletedRunCount(config.Name, out var count)
                && config.AutoBossCompletedRunCount != count)
            {
                config.AutoBossCompletedRunCount = count;
            }
        }
    }

    /// <summary>
    /// After a dragon in this process writes the cumulative number of leader defeats, it is synchronized to the configuration object on the interface.
    /// </summary>
    /// <param name="configName">Configuration name</param>
    /// <param name="count">New accumulated count</param>
    private void OnAutoBossCompletedRunCountSaved(string configName, int count)
    {
        UIDispatcherHelper.BeginInvoke(() =>
        {
            var config = ConfigList.FirstOrDefault(x => x.Name == configName);
            if (config != null && config.AutoBossCompletedRunCount != count)
            {
                config.AutoBossCompletedRunCount = count;
            }
        });
    }

    /// <summary>
    /// Generate a unique ID that is not a duplicate of an existing ID in the TaskList.
    /// </summary>
    private string GenerateUniqueTaskId()
    {
        var existingIds = new HashSet<string>(TaskList.Select(t => t.Id));
        string newId;
        do
        {
            newId = Guid.NewGuid().ToString();
        } while (existingIds.Contains(newId));
        return newId;
    }

    [RelayCommand]
    private void CopyTask(OneDragonTaskItem? taskItem)
    {
        if (taskItem == null) return;

        var copy = new OneDragonTaskItem(taskItem.Name) { IsEnabled = taskItem.IsEnabled };
        copy.Id = GenerateUniqueTaskId();

        var index = TaskList.IndexOf(taskItem);
        if (index >= 0)
        {
            TaskList.Insert(index + 1, copy);
        }
        else
        {
            TaskList.Add(copy);
        }

        SaveConfig();
        Toast.Success($"Copied tasks: {taskItem.Name}");
    }

    [RelayCommand]
    private void DeleteTask(OneDragonTaskItem? taskItem)
    {
        if (taskItem == null) return;

        TaskList.Remove(taskItem);
        SaveConfig();
        Toast.Success($"Deleted tasks: {taskItem.Name}");
    }

    [RelayCommand]
    private void SetTaskAsNext(OneDragonTaskItem? taskItem)
    {
        if (taskItem == null) return;
        if (SelectedConfig == null)
        {
            Toast.Warning("Please select the one-stop configuration list first");
            return;
        }
        if (!taskItem.IsEnabled)
        {
            Toast.Warning($"The current task <{taskItem.Name}> is disabled, please enable it first and then start execution from here");
            return;
        }

        SelectedConfig.NextTaskId = taskItem.Id;
        foreach (var task in TaskList)
        {
            task.IsNextTask = task.Id == taskItem.Id;
        }
        Toast.Success($"Set the task list to be executed starting from <{taskItem.Name}>");
        SaveConfig();
    }

    [RelayCommand]
    private void DeleteTaskGroup()
    {
        DeleteConfigDisplayTaskListFromConfig();
        SaveConfig();
        InputScriptGroupName = null;
    }

    [RelayCommand]
    private void NextTaskGroup()
    {
        if (SelectedConfig == null)
        {
            Toast.Warning("Please select the one-stop configuration list first");
            return;
        }

        var currentTask = SelectedTask;
        if (currentTask == null)
        {
            Toast.Warning("Please select a task to start from");
            return;
        }
        if (!currentTask.IsEnabled)
        {
            Toast.Warning($"The current task <{currentTask.Name}> is disabled, please enable it first and then start execution from here");
            return;
        }

        SelectedConfig.NextTaskId = currentTask.Id;
        foreach (var task in TaskList)
        {
            task.IsNextTask = task.Id == currentTask.Id;
        }
        Toast.Success($"Set the task list to be executed starting from <{currentTask.Name}>");
        SaveConfig();
    }

    [RelayCommand]
    private void ClearNextTaskGroup()
    {
        if (SelectedConfig == null)
        {
            Toast.Warning("Please select the one-stop configuration list first");
            return;
        }

        SelectedConfig.NextTaskId = string.Empty;
        foreach (var task in TaskList)
        {
            task.IsNextTask = false;
        }
        Toast.Success("Clear execution from mark completion");
        SaveConfig();
    }

    [RelayCommand]
    private void OnAddConfig()
    {
        // Add configuration
        var str = PromptDialog.Prompt("Please enter the one-stop configuration name", "Added one-stop configuration");
        if (!string.IsNullOrEmpty(str))
        {
            // Check if it already exists
            if (ConfigList.Any(x => x.Name == str))
            {
                Toast.Warning($"One-stop configuration {str} already exists, please do not add it again.");
            }
            else
            {
                var nc = new OneDragonFlowConfig { Name = str };
                ConfigList.Insert(0, nc);
                SelectedConfig = nc;
            }
        }

        SaveConfig();
    }

    [RelayCommand]
    private async Task DeleteConfig()
    {
        if (SelectedConfig == null)
        {
            Toast.Warning("Please select the configuration you want to delete first");
            return;
        }

        var displayName = SelectedConfig.Name.Length > 14 
            ? $"{SelectedConfig.Name[..4]}...{SelectedConfig.Name[^4..]}" 
            : SelectedConfig.Name;
        var result = await ThemedMessageBox.ShowAsync(
            $"Are you sure you want to delete the configuration '{displayName}'?", 
            "Delete configuration", 
            System.Windows.MessageBoxButton.YesNo, 
            ThemedMessageBox.MessageBoxIcon.Question);
        if (result != System.Windows.MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            // Delete the corresponding JSON file
            var configFile = Path.Combine(OneDragonFlowConfigFolder, $"{SelectedConfig.Name}.json");
            if (File.Exists(configFile))
            {
                File.Delete(configFile);
            }

            // Remove from list
            ConfigList.Remove(SelectedConfig);

            // If the list is empty, create a default configuration
            if (ConfigList.Count == 0)
            {
                var defaultConfig = new OneDragonFlowConfig
                {
                    Name = "Default configuration"
                };
                ConfigList.Add(defaultConfig);
                SelectedConfig = defaultConfig;
                WriteConfig(defaultConfig);
            }
            else
            {
                // If there are other configurations, select the first one
                SelectedConfig = ConfigList[0];
            }

            // Update global configuration name
            Config.SelectedOneDragonFlowConfigName = SelectedConfig.Name;
            
            // Refresh task list
            LoadDisplayTaskListFromConfig();
            SelectedTask = null!;
            InputScriptGroupName = string.Empty;
            
            // Save configuration
            SaveConfig();

            Toast.Success("Configuration deleted successfully");
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Failed when deleting configuration");
            Toast.Error("Failed when deleting configuration");
        }
    }

    [RelayCommand]
    private void RenameConfig()
    {
        if (SelectedConfig == null)
        {
            Toast.Warning("Please select the configuration you want to rename first");
            return;
        }

        var newName = PromptDialog.Prompt("Please enter a new configuration name", "Rename configuration", SelectedConfig.Name);
        if (string.IsNullOrEmpty(newName))
        {
            return;
        }

        if (newName == SelectedConfig.Name)
        {
            return;
        }

        if (ConfigList.Any(x => x.Name == newName))
        {
            Toast.Warning($"Configuration name '{newName}' already exists, please use another name");
            return;
        }

        try
        {
            // save old name
            var oldName = SelectedConfig.Name;
            
            // Update configuration name
            SelectedConfig.Name = newName;

            // Write new file first
            WriteConfig(SelectedConfig);

            // Delete the old file after successful writing
            var oldConfigFile = Path.Combine(OneDragonFlowConfigFolder, $"{oldName}.json");
            if (File.Exists(oldConfigFile))
            {
                File.Delete(oldConfigFile);
            }

            // Update global configuration name
            Config.SelectedOneDragonFlowConfigName = newName;

            Toast.Success("Configuration rename successful");
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Failed when renaming configuration");
            Toast.Error("Failed when renaming configuration");
        }
    }
}
