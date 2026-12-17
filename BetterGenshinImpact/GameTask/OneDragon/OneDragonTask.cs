using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Script.Group;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.Model;
using BetterGenshinImpact.Service.Interface;
using BetterGenshinImpact.Service.Notification;
using BetterGenshinImpact.Service.Notification.Model.Enum;
using BetterGenshinImpact.ViewModel.Pages;
using Microsoft.Extensions.Logging;
using Wpf.Ui.Violeta.Controls;

namespace BetterGenshinImpact.GameTask.OneDragon;

/// <summary>
/// One-stop: Execute built-in tasks and configuration groups sequentially according to configuration, and finally check rewards and perform post-completion actions.
/// After registering as an independent task, the buttons of the independent task, the multi-instance management window and task.* cross-instance requests can be directly reused.
/// </summary>
[SoloTaskInfo(TaskId, "One Dragon", Group = "daily rewards", Order = 100, Scopes = SoloTaskScopes.Standalone)]
public class OneDragonTask : ISoloTask<OneDragonParam, NoData>
{
    /// <summary>
    /// Stable task ID
    /// </summary>
    public const string TaskId = "one_dragon";

    /// <summary>
    /// Reason code when the configuration does not exist or cannot be read
    /// </summary>
    public const string ConfigNotFoundReason = "one_dragon_config_not_found";

    /// <summary>
    /// Reason code when the task is not enabled in the configuration
    /// </summary>
    public const string NoEnabledTaskReason = "one_dragon_no_enabled_task";

    /// <summary>
    /// The directory where the configuration group file is located
    /// </summary>
    private static readonly string ScriptGroupFolder = Global.Absolute(@"User\ScriptGroup");

    /// <summary>
    /// One-stop log
    /// </summary>
    private readonly ILogger<OneDragonTask> _logger = App.GetLogger<OneDragonTask>();

    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Configure root. Passed in by the independent task running service the latest configuration read from disk at startup
    /// </summary>
    private readonly AllConfig _config;

    /// <summary>
    /// Configure group execution services
    /// </summary>
    private readonly IScriptService _scriptService;

    /// <summary>
    /// Create a one-stop task
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    /// <param name="config">Configure root </param>
    /// <param name="scriptService">Configuration Group Execution Service</param>
    public OneDragonTask(GameRuntime runtime, AllConfig config, IScriptService scriptService)
    {
        _runtime = runtime;
        _config = config;
        _scriptService = scriptService;
    }

    /// <summary>
    /// Execute one-stop service. If a single subtask fails, only the log will be recorded and subsequent tasks will continue; OperationCanceledException will be thrown when cancelled.
    /// </summary>
    /// <param name="param">One-stop parameter</param>
    /// <param name="ct">Cancel token</param>
    /// <returns>Task Result</returns>
    public async Task<SoloTaskResult<NoData>> RunAsync(OneDragonParam param, CancellationToken ct)
    {
        // 1. Read one-stop configuration
        var configName = string.IsNullOrEmpty(param.ConfigName) ? _config.SelectedOneDragonFlowConfigName : param.ConfigName;
        OneDragonFlowConfig? flowConfig;
        try
        {
            flowConfig = OneDragonFlowConfigStore.Load(configName);
        }
        catch (Exception e) when (e is IOException or Newtonsoft.Json.JsonException or UnauthorizedAccessException)
        {
            _logger.LogDebug(e, "Failed to read one-stop configuration");
            return SoloTaskResult.Failed(ConfigNotFoundReason, $"Failed to read one-stop configuration '{configName}': {e.Message}");
        }

        if (flowConfig is null)
        {
            return SoloTaskResult.Failed(ConfigNotFoundReason, $"One-stop configuration '{configName}' not found");
        }

        _logger.LogInformation("Enable one-stop configuration:{Name}", flowConfig.Name);

        // 2. Restore the task list and press the "Execute from now on" mark to skip the previous tasks
        var tasks = SkipToStartTask(OneDragonTaskItem.CreateListFromConfig(flowConfig), param.StartTaskId);
        var enabledTasks = tasks.Where(t => t.IsEnabled).ToList();
        if (enabledTasks.Count == 0)
        {
            return SoloTaskResult.Skipped(NoEnabledTaskReason, "There are no tasks enabled in the one-stop configuration");
        }

        foreach (var task in tasks)
        {
            task.InitAction(_config, flowConfig);
        }

        var builtInCount = enabledTasks.Count(t => t.IsBuiltIn);
        var scriptGroupCount = enabledTasks.Count - builtInCount;
        _logger.LogInformation("Number of enabled one-stop tasks: {Count}", builtInCount);
        _logger.LogInformation("Number of enabled configuration group tasks: {Count}", scriptGroupCount);

        // The cumulative number of rewards received from boss defeats is modified by the task callback, and is written back to the file immediately after modification.
        flowConfig.PropertyChanged += OnFlowConfigPropertyChanged;
        try
        {
            // 3. Execute tasks in sequence
            Notify.Event(NotificationEvent.DragonStart).Success("One-stop start");
            var builtInIndex = 1;
            var scriptGroupIndex = 1;
            foreach (var task in enabledTasks)
            {
                ct.ThrowIfCancellationRequested();
                if (task.IsBuiltIn)
                {
                    _logger.LogInformation("一条龙任务执行: {Index}/{Count}", builtInIndex++, builtInCount);
                    await task.Action!(_runtime, ct);
                    await Task.Delay(1000, ct);
                }
                else
                {
                    _logger.LogInformation("配置组任务执行: {Index}/{Count}", scriptGroupIndex++, scriptGroupCount);
                    await RunScriptGroupAsync(task.Name, ct);
                }
            }
        }
        finally
        {
            flowConfig.PropertyChanged -= OnFlowConfigPropertyChanged;
        }

        // 4. Check rewards and notify
        await new CheckRewardsTask(_runtime, _config).Start(ct);
        await Task.Delay(500, ct);
        Notify.Event(NotificationEvent.DragonEnd).Success("One-stop and configuration group tasks end");
        _logger.LogInformation("One-stop and configuration group tasks end");

        // 5. Operation after completion
        RunCompletionAction(flowConfig.CompletionAction);
        return SoloTaskResult.Success();
    }

    /// <summary>
    /// When there is an "Execute from here" mark, start from the marked task; if the marked task cannot be found, start from the beginning.
    /// </summary>
    /// <param name="tasks">Full Task List</param>
    /// <param name="startTaskId">Start Task Id</param>
    /// <returns>List of tasks to be performed this time</returns>
    private List<OneDragonTaskItem> SkipToStartTask(List<OneDragonTaskItem> tasks, string? startTaskId)
    {
        if (string.IsNullOrEmpty(startTaskId))
        {
            return tasks;
        }

        var index = tasks.FindIndex(t => t.Id == startTaskId);
        if (index < 0)
        {
            _logger.LogWarning("One-stop: If the marked task is not found, it will be executed from the beginning");
            return tasks;
        }

        _logger.LogInformation("One-stop: The task will be executed starting from {Name}", tasks[index].Name);
        return tasks.Skip(index).ToList();
    }

    /// <summary>
    /// Execute a configuration group. In case of failure, only logs and prompts are recorded, without interrupting the process.
    /// </summary>
    /// <param name="groupName">Configuration group name </param>
    /// <param name="ct">Cancel token</param>
    private async Task RunScriptGroupAsync(string groupName, CancellationToken ct)
    {
        try
        {
            Notify.Event(NotificationEvent.DragonStart).Success("Configuration group task starts");
            await Task.Delay(500, ct);
            var filePath = Path.Combine(ScriptGroupFolder, $"{groupName}.json");
            var group = ScriptGroup.FromJson(await File.ReadAllTextAsync(filePath, ct));
            await _scriptService.RunMulti(_runtime, ScriptControlViewModel.GetNextProjects(group), group.Name, ct);
            await Task.Delay(1000, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception e)
        {
            _logger.LogDebug(e, "Failed while executing configuration group task");
            Toast.Error("Failed while executing configuration group task");
        }
    }

    /// <summary>
    /// The file is written back when the cumulative number of boss defeats and rewards received changes; if writing fails, only the log is recorded and the task is not interrupted.
    /// </summary>
    private void OnFlowConfigPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not OneDragonFlowConfig flowConfig
            || e.PropertyName != nameof(OneDragonFlowConfig.AutoBossCompletedRunCount))
        {
            return;
        }

        try
        {
            OneDragonFlowConfigStore.SaveAutoBossCompletedRunCount(flowConfig.Name, flowConfig.AutoBossCompletedRunCount);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Failed to save the accumulated number of boss defeats and rewards.");
        }
    }

    /// <summary>
    /// Execute the operations after the end of the one-stop process
    /// </summary>
    /// Post-completion actions in <param name="completionAction">Configuration</param>
    private static void RunCompletionAction(string completionAction)
    {
        switch (completionAction)
        {
            case "Close game":
                SystemControl.CloseGame();
                break;
            case "Close software":
                Application.Current.Dispatcher.Invoke(() => { Application.Current.Shutdown(); });
                break;
            case "Close games and software":
                SystemControl.CloseGame();
                Application.Current.Dispatcher.Invoke(() => { Application.Current.Shutdown(); });
                break;
            case "Shut down":
                SystemControl.CloseGame();
                SystemControl.Shutdown();
                break;
        }
    }
}
