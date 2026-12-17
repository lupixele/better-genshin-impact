using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.GameTask.SoloTask.Execution;
using BetterGenshinImpact.Service.Instance;
using BetterGenshinImpact.View.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace BetterGenshinImpact.ViewModel.Windows;

/// <summary>
/// Manage the starting and stopping of the same independent task in multiple online instances.
/// </summary>
public sealed partial class SoloTaskInstanceWindowViewModel : ObservableObject, IDisposable
{
    /// <summary>
    /// Multi-instance connection and independent task operation service.
    /// </summary>
    private readonly InstanceService _instanceService;

    /// <summary>
    /// The task ID of the current window management.
    /// </summary>
    private readonly string _taskId;

    /// <summary>
    /// Independent task registry, used to display task names.
    /// </summary>
    private readonly SoloTaskRegistry _registry;

    /// <summary>
    /// A callback that collects task-specific parameters when the instance is first started.
    /// </summary>
    private readonly Func<Task<SoloTaskStartDefinition?>> _definitionFactory;

    /// <summary>
    /// Instances that have been offline are also retained until the window is closed, so that the results of the disconnection are clearly displayed.
    /// </summary>
    private readonly Dictionary<int, SoloTaskInstanceRowViewModel> _rowsByProcessId = [];

    /// <summary>
    /// Task-specific parameters fixed when the current window is first started.
    /// </summary>
    private SoloTaskStartDefinition? _definition;

    /// <summary>
    /// Prevents instance events from continuing to be received after the window is closed.
    /// </summary>
    private bool _disposed;

    /// <summary>
    /// When any start or stop request is not confirmed, all inputs in the window are closed simultaneously.
    /// </summary>
    [ObservableProperty]
    private bool _isOperationPending;

    /// <summary>
    /// Example rows displayed in a stable order.
    /// </summary>
    public ObservableCollection<SoloTaskInstanceRowViewModel> Instances { get; } = [];

    /// <summary>
    /// Window title.
    /// </summary>
    public string Title => $"Management · {_registry.GetDisplayName(_taskId)}";

    /// <summary>
    /// Requests that the window hosting this ViewModel be closed.
    /// </summary>
    public event EventHandler? CloseRequested;

    /// <summary>
    /// Create an instance to manage window status and subscribe to connections and task status changes.
    /// </summary>
    /// <param name="instanceService">Multi-instance connection and independent task operation service</param>
    /// <param name="registry">Independent task registry</param>
    /// <param name="taskId">Task ID to be managed</param>
    /// <param name="definitionFactory">Callback for collecting task parameters when starting for the first time</param>
    public SoloTaskInstanceWindowViewModel(
        InstanceService instanceService,
        SoloTaskRegistry registry,
        string taskId,
        Func<Task<SoloTaskStartDefinition?>> definitionFactory)
    {
        _instanceService = instanceService;
        _registry = registry;
        _taskId = taskId;
        _definitionFactory = definitionFactory;
        _instanceService.ConnectedInstancesChanged += OnInstancesChanged;
        _instanceService.SoloTaskStatusesChanged += OnInstancesChanged;
        RefreshInstances();
    }

    /// <summary>
    /// Start the current task on an idle instance, or stop the exact running ID corresponding to the current task in this instance.
    /// </summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task ToggleInstanceAsync(SoloTaskInstanceRowViewModel? row)
    {
        if (row is null || IsOperationPending || !row.CanOperate)
        {
            return;
        }

        IsOperationPending = true;
        RefreshInstances();
        try
        {
            SoloTaskOperationResponse response;
            if (row.Status.IsActive && row.Status.TaskId == _taskId && row.Status.RunId is Guid runId)
            {
                response = await _instanceService.StopSoloTaskAsync(row.Endpoint, runId);
            }
            else
            {
                _definition ??= await _definitionFactory();
                if (_definition is null)
                {
                    return;
                }

                response = await _instanceService.StartSoloTaskAsync(row.Endpoint, _definition.CreateRequest());
            }

            if (!response.Accepted)
            {
                await ThemedMessageBox.WarningAsync(response.ErrorMessage ?? "The target instance rejected this operation.", "Independent Tasks");
            }
        }
        catch (TimeoutException ex)
        {
            // The request may have reached the target instance. Query the true status first and then decide whether to reopen the operation.
            try
            {
                await _instanceService.RefreshSoloTaskStatusAsync(row.Endpoint);
            }
            catch
            {
                // When the query fails, the original timeout prompt is still retained, and the connection event continues to correct the online status.
            }

            await ThemedMessageBox.WarningAsync($"Instance operation timeout waiting for confirmation: {ex.Message}", "Independent Tasks");
        }
        catch (Exception ex)
        {
            await ThemedMessageBox.ErrorAsync($"Instance operation failed: {ex.Message}", "Independent Tasks");
        }
        finally
        {
            IsOperationPending = false;
            RefreshInstances();
        }
    }

    /// <summary>
    /// Close the instance management window.
    /// </summary>
    [RelayCommand]
    private void Close()
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Switch back to the window UI thread refresh when the instance connection or task status changes.
    /// </summary>
    private void OnInstancesChanged(object? sender, EventArgs e)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted)
        {
            return;
        }

        if (dispatcher.CheckAccess())
        {
            RefreshInstances();
        }
        else
        {
            dispatcher.BeginInvoke(RefreshInstances);
        }
    }

    /// <summary>
    /// Merge the current online instance and the offline instances already displayed in this window, and refresh the status of each row.
    /// </summary>
    private void RefreshInstances()
    {
        if (_disposed)
        {
            return;
        }

        var onlineTargets = _instanceService.GetSoloTaskTargets();
        var onlineProcessIds = onlineTargets.Select(endpoint => endpoint.ProcessId).ToHashSet();
        foreach (var endpoint in onlineTargets)
        {
            if (_rowsByProcessId.ContainsKey(endpoint.ProcessId))
            {
                continue;
            }

            var row = new SoloTaskInstanceRowViewModel(endpoint, _registry.GetDisplayName);
            _rowsByProcessId.Add(endpoint.ProcessId, row);
            Instances.Add(row);
        }

        ApplyStableInstanceOrder();

        foreach (var row in Instances)
        {
            var isOnline = onlineProcessIds.Contains(row.Endpoint.ProcessId);
            var status = isOnline
                ? _instanceService.GetSoloTaskStatus(row.Endpoint)
                : row.Status;
            row.Update(status, _taskId, isOnline, IsOperationPending);
        }
    }

    /// <summary>
    /// They are always sorted by the main instance, desktop clone session, and Yuanshen name, and the offline rows also maintain the same sorting rule.
    /// </summary>
    private void ApplyStableInstanceOrder()
    {
        var orderedRows = _rowsByProcessId.Values
            .OrderBy(row => row.Endpoint.InstanceType switch
            {
                BetterGiInstanceType.Primary => 0,
                BetterGiInstanceType.ChildSession => 1,
                BetterGiInstanceType.WebView => 2,
                _ => 3
            })
            .ThenBy(row => row.Endpoint.InstanceType == BetterGiInstanceType.ChildSession
                ? row.Endpoint.WindowsSessionId.ToString("D10")
                : row.Endpoint.InstanceName ?? string.Empty,
                StringComparer.OrdinalIgnoreCase)
            .ThenBy(row => row.Endpoint.ProcessId)
            .ToArray();
        if (Instances.SequenceEqual(orderedRows))
        {
            return;
        }

        Instances.Clear();
        foreach (var row in orderedRows)
        {
            Instances.Add(row);
        }
    }

    /// <summary>
    /// Unsubscribe from background events to prevent the closed window from being referenced by the service for a long time.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _instanceService.ConnectedInstancesChanged -= OnInstancesChanged;
        _instanceService.SoloTaskStatusesChanged -= OnInstancesChanged;
    }
}
