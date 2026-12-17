using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.GameTask.SoloTask.Execution;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Service.Instance;
using BetterGenshinImpact.Service.Interface;
using BetterGenshinImpact.View.Windows;
using Newtonsoft.Json.Linq;
using Wpf.Ui.Violeta.Controls;

namespace BetterGenshinImpact.ViewModel;

/// <summary>
/// Behavior of standalone task button (<see cref="BetterGenshinImpact.View.Controls.SoloTaskButton"/>):
/// Press the instance status refresh button to directly start or stop a single instance, and open the instance management window for multiple instances. The independent task page is shared with the one-stop page
/// </summary>
public sealed class SoloTaskButtonController
{
    /// <summary>
    /// Multi-instance connection and independent task operation service
    /// </summary>
    private readonly InstanceService _instanceService;

    /// <summary>
    /// Independent task registry, providing display name and parameter serialization
    /// </summary>
    private readonly SoloTaskRegistry _registry;

    /// <summary>
    /// Configure the service and put the configuration on disk before generating the startup definition for the target instance to read.
    /// </summary>
    private readonly IConfigService _configService;

    /// <summary>
    /// Button state refreshed by this controller
    /// </summary>
    private readonly IReadOnlyList<SoloTaskButtonState> _states;

    /// <summary>
    /// Whether the start or stop request issued by this controller is still waiting for confirmation by the target instance; when true, all buttons are disabled
    /// </summary>
    private bool _operationPending;

    /// <summary>
    /// Triggered on the UI thread after the button state is refreshed
    /// </summary>
    public event EventHandler? Refreshed;

    /// <summary>
    /// Create a button controller, subscribe to instance connection and task status changes and refresh it immediately
    /// </summary>
    /// <param name="instanceService">Multi-instance connection and independent task operation service</param>
    /// <param name="registry">Independent task registry</param>
    /// <param name="configService">Configuration Service</param>
    /// <param name="states">Button status refreshed by this controller</param>
    public SoloTaskButtonController(
        InstanceService instanceService,
        SoloTaskRegistry registry,
        IConfigService configService,
        IEnumerable<SoloTaskButtonState> states)
    {
        _instanceService = instanceService;
        _registry = registry;
        _configService = configService;
        _states = states.ToList();
        _instanceService.ConnectedInstancesChanged += OnInstancesChanged;
        _instanceService.SoloTaskStatusesChanged += OnInstancesChanged;
        Refresh();
    }

    /// <summary>
    /// Refresh all buttons based on the current number of manageable instances and real task status
    /// </summary>
    public void Refresh()
    {
        var targets = _instanceService.GetSoloTaskTargets();
        var statuses = targets.Select(_instanceService.GetSoloTaskStatus).ToArray();
        foreach (var state in _states)
        {
            var taskId = state.TaskId;
            var activeRunCount = statuses.Count(status => status.IsActive && status.TaskId == taskId);
            var singleState = targets.Length == 1 && statuses[0].TaskId == taskId
                ? statuses[0].State
                : SoloTaskRunState.Idle;
            var isBlockedByOtherTask = targets.Length == 1
                                       && statuses[0].IsActive
                                       && statuses[0].TaskId != taskId;
            state.Update(targets.Length, activeRunCount, singleState, isBlockedByOtherTask, _operationPending);
        }

        Refreshed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Generate launch definition by parameter object. Put the configuration to disk before generation: the sub-instance reads the remaining configuration used by the task from the same configuration file
    /// </summary>
    /// <param name="taskId">Task ID</param>
    /// <param name="param">Parameter object, the type must be the parameter type of the task </param>
    /// <returns>Startup definition</returns>
    public SoloTaskStartDefinition CreateDefinition(string taskId, object param)
    {
        var descriptor = _registry.Get(taskId);
        _configService.Flush();
        return new SoloTaskStartDefinition
        {
            TaskId = taskId,
            Parameters = JObject.Parse(descriptor.SerializeParam(param))
        };
    }

    /// <summary>
    /// Process button click: Open the instance management window when there are multiple instances; stop when running when a single instance is running, and start when idle.
    /// </summary>
    /// <param name="taskId">Task ID</param>
    /// <param name="definitionFactory"> Generate startup definition before startup; return null to indicate verification failure or user cancellation </param>
    public async Task ManageAsync(string taskId, Func<Task<SoloTaskStartDefinition?>> definitionFactory)
    {
        var targets = _instanceService.GetSoloTaskTargets();
        if (targets.Length > 1)
        {
            var window = new SoloTaskInstanceWindow(_instanceService, _registry, taskId, definitionFactory)
            {
                Owner = Application.Current.MainWindow
            };
            window.ShowDialog();
            Refresh();
            return;
        }

        var target = targets.Single();
        var status = _instanceService.GetSoloTaskStatus(target);
        if (status.IsActive && status.TaskId != taskId)
        {
            Toast.Warning($"The current instance is running '{_registry.GetDisplayName(status.TaskId)}', please wait for the task to end or use its stop entry.");
            return;
        }

        _operationPending = true;
        Refresh();
        try
        {
            SoloTaskOperationResponse response;
            if (status.IsActive && status.RunId is Guid runId)
            {
                response = await _instanceService.StopSoloTaskAsync(target, runId);
            }
            else
            {
                var definition = await definitionFactory();
                if (definition is null)
                {
                    return;
                }

                response = await _instanceService.StartSoloTaskAsync(target, definition.CreateRequest());
            }

            if (!response.Accepted)
            {
                Toast.Warning(response.ErrorMessage ?? "The target instance rejected this operation.");
            }
        }
        catch (TimeoutException ex)
        {
            try
            {
                await _instanceService.RefreshSoloTaskStatusAsync(target);
            }
            catch
            {
                // The original timeout prompt is retained when the query fails, and the connection status event continues to correct the button.
            }

            await ThemedMessageBox.WarningAsync($"Independent task operation waiting for confirmation timeout: {ex.Message}", "Independent Tasks");
        }
        catch (Exception ex)
        {
            await ThemedMessageBox.ErrorAsync($"Independent task operation failed: {ex.Message}", "Independent Tasks");
        }
        finally
        {
            _operationPending = false;
            Refresh();
        }
    }

    /// <summary>
    /// Start the task in the current instance without opening the instance management window. Used for command lines and other entries only for this instance.
    /// </summary>
    /// <param name="definition">Startup definition</param>
    /// <returns>Startup result of current instance</returns>
    public Task<SoloTaskOperationResponse> StartOnCurrentInstanceAsync(SoloTaskStartDefinition definition)
    {
        return _instanceService.StartSoloTaskAsync(_instanceService.Context.ToEndpoint(), definition.CreateRequest());
    }

    /// <summary>
    /// Switch back to the UI thread to refresh after the instance connection or task status changes.
    /// </summary>
    private void OnInstancesChanged(object? sender, EventArgs e)
    {
        UIDispatcherHelper.BeginInvoke(Refresh);
    }
}
