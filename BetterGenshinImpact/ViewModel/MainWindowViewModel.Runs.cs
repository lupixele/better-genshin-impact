using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Remote;
using BetterGenshinImpact.Pulonia.Services;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.ViewModel;

/// <summary>
/// The running Pulonia plan for each online sub-instance in the instance list of the main instance title bar (Coordinated Design 9.7): Read the active run of the instance state.json (read-only, cached by modification tag),
/// When it cannot be read, it returns to the running delivery run in the delivery tracker of the main instance. It is read every 5 seconds when there are online sub-instances, and is read immediately when the running status changes are issued.
/// </summary>
public partial class MainWindowViewModel
{
    /// <summary>There is an interval at which running plans are read when a child instance is online. </summary>
    private static readonly TimeSpan ChildRunRefreshInterval = TimeSpan.FromSeconds(5);

    /// <summary>Cross-instance running view, reads active runs in the running status of sub-instances; it is empty when not registered, and does not display running plans. </summary>
    private readonly PuloniaRunOverview? _puloniaRunOverview;

    /// <summary>The main instance delivers a running tracker; when the running status of the sub-instance cannot be read, it is displayed accordingly, and the reading is triggered when running changes are delivered. </summary>
    private readonly PuloniaRunDispatcher? _puloniaRunDispatcher;

    /// <summary> There is a scheduled read of the running plan during the online child instance; there is no stop during the online child instance. </summary>
    private DispatcherTimer? _childRunTimer;

    /// <summary>Read version number; read results initiated earlier and completed later are discarded. </summary>
    private int _childRunRefreshVersion;

    /// <summary>The main instance subscribes to the running changes; it is called in the constructor before the first read line sub-instance. </summary>
    private void InitializeChildInstanceRuns()
    {
        if (_puloniaRunDispatcher is not null)
            _puloniaRunDispatcher.Changed += OnPuloniaDispatchedRunsChanged;
    }

    /// <summary>Unsubscribe and stop scheduled reading; called when released. </summary>
    private void DisposeChildInstanceRuns()
    {
        if (_puloniaRunDispatcher is not null)
            _puloniaRunDispatcher.Changed -= OnPuloniaDispatchedRunsChanged;
        _childRunTimer?.Stop();
    }

    /// <summary>
    /// After the online sub-instance changes: Start scheduled reading and read once immediately when there is a sub-instance, and stop when there is no sub-instance.
    /// </summary>
    /// <param name="items">Online sub-instance display item</param>
    private void UpdateChildInstanceRunWatch(IReadOnlyList<ConnectedInstanceItem> items)
    {
        if (_puloniaRunOverview is null)
            return;
        if (items.Count == 0)
        {
            _childRunTimer?.Stop();
            return;
        }
        if (_childRunTimer is null && Application.Current?.Dispatcher is { } dispatcher)
        {
            _childRunTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = ChildRunRefreshInterval };
            _childRunTimer.Tick += OnChildRunTimerTick;
        }
        _childRunTimer?.Start();
        _ = RefreshChildInstanceRunsAsync(items);
    }

    /// <summary>Read regularly the plan currently running on the online sub-instance. </summary>
    private void OnChildRunTimerTick(object? sender, EventArgs e) => _ = RefreshChildInstanceRunsAsync(ConnectedChildInstances);

    /// <summary>Switch back to the UI thread for reading after issuing the running status or connection changes (from the pipeline background thread). </summary>
    private void OnPuloniaDispatchedRunsChanged(object? sender, EventArgs e)
        => RunOnUi(() => _ = RefreshChildInstanceRunsAsync(ConnectedChildInstances));

    /// <summary>
    /// Read the running plan name of each online sub-instance: take the active run of the instance state.json first; if it cannot be read, take the running run in the launch tracker and the connection is normal.
    /// If the read fails, only the log will be recorded and the plan name will not be displayed.
    /// </summary>
    /// <param name="items">Online sub-instance display item</param>
    private async Task RefreshChildInstanceRunsAsync(IReadOnlyList<ConnectedInstanceItem> items)
    {
        if (_disposed || _puloniaRunOverview is null || items.Count == 0)
            return;
        var version = ++_childRunRefreshVersion;
        IReadOnlyDictionary<string, PuloniaTaskRunView> active;
        try
        {
            active = await _puloniaRunOverview.ListOtherActiveRunsAsync();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogWarning(ex, "Failed to read the Pulonia running status of the sub-instance, and the title bar does not currently display the running plan.");
            active = new Dictionary<string, PuloniaTaskRunView>();
        }
        if (_disposed || version != _childRunRefreshVersion)
            return;

        var dispatched = _puloniaRunDispatcher?.ListRuns() ?? [];
        foreach (var item in items)
        {
            if (item.InstanceKey is not { } instanceKey)
            {
                item.RunningPlanName = null;
                continue;
            }
            item.RunningPlanName = active.TryGetValue(instanceKey, out var run)
                ? run.PlanName
                : dispatched.FirstOrDefault(tracked => tracked.Instance == instanceKey && !tracked.IsDisconnected
                    && tracked.Status is PuloniaTaskRunStatus.Running or PuloniaTaskRunStatus.Cancelling
                    && tracked.PlanName.Length > 0)?.PlanName;
        }
    }
}
