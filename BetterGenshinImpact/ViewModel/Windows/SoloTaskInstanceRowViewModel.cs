using BetterGenshinImpact.GameTask.SoloTask.Execution;
using BetterGenshinImpact.Service.Instance;
using CommunityToolkit.Mvvm.ComponentModel;
using System;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.ViewModel.Windows;

/// <summary>
/// Single instance display row in the independent task instance management window.
/// </summary>
public sealed partial class SoloTaskInstanceRowViewModel : ObservableObject
{
    /// <summary>
    /// The instance endpoint corresponding to this row.
    /// </summary>
    public InstanceEndpoint Endpoint { get; }

    /// <summary>
    /// The display name of the current instance.
    /// </summary>
    public string DisplayName { get; }

    /// <summary>
    /// WPF-UI icon matching the instance type.
    /// </summary>
    public SymbolRegular InstanceIcon { get; }

    /// <summary>
    /// Returns the task display name according to the task ID, which is used to prompt which task the instance is occupied by.
    /// </summary>
    private readonly Func<string?, string> _getTaskDisplayName;

    /// <summary>
    /// The actual running status of the interface that was last synchronized.
    /// </summary>
    public SoloTaskStatusSnapshot Status { get; private set; } = SoloTaskStatusSnapshot.Idle();

    /// <summary>
    /// Whether this instance is still online.
    /// </summary>
    [ObservableProperty]
    private bool _isOnline = true;

    /// <summary>
    /// Chinese description of the current running status.
    /// </summary>
    [ObservableProperty]
    private string _statusText = "bootable";

    /// <summary>
    /// Supplementary explanation of the previous run failure or failed request.
    /// </summary>
    [ObservableProperty]
    private string? _detailText;

    /// <summary>
    /// Row action button text.
    /// </summary>
    [ObservableProperty]
    private string _actionText = "Start";

    /// <summary>
    /// Whether start or stop requests are currently allowed for this row.
    /// </summary>
    [ObservableProperty]
    private bool _canOperate = true;

    /// <summary>
    /// Create an instance display row.
    /// </summary>
    /// <param name="endpoint">Instance endpoint</param>
    /// <param name="getTaskDisplayName"> Press the task ID to return the task display name </param>
    public SoloTaskInstanceRowViewModel(InstanceEndpoint endpoint, Func<string?, string> getTaskDisplayName)
    {
        Endpoint = endpoint;
        _getTaskDisplayName = getTaskDisplayName;
        DisplayName = GetDisplayName(endpoint);
        InstanceIcon = endpoint.InstanceType == BetterGiInstanceType.WebView
            ? SymbolRegular.Cloud24
            : SymbolRegular.DesktopCursor24;
    }

    /// <summary>
    /// Refresh the entire row display with instance online status and task status.
    /// </summary>
    /// <param name="status">Instance current task status </param>
    /// <param name="managedTaskId">Task ID managed by this window</param>
    /// Is the <param name="isOnline"> instance online? </param>
    /// <param name="isOperationPending"> Are there any unconfirmed operations in the window </param>
    public void Update(
        SoloTaskStatusSnapshot status,
        string managedTaskId,
        bool isOnline,
        bool isOperationPending)
    {
        Status = status;
        IsOnline = isOnline;
        DetailText = status.ErrorMessage;

        if (!isOnline)
        {
            StatusText = "Offline";
            ActionText = "Not available";
            CanOperate = false;
            return;
        }

        if (!status.IsActive)
        {
            StatusText = "bootable";
            ActionText = "Start";
            CanOperate = !isOperationPending;
            return;
        }

        if (status.TaskId != managedTaskId)
        {
            StatusText = $"Currently occupied by '{_getTaskDisplayName(status.TaskId)}'";
            ActionText = "Already occupied";
            CanOperate = false;
            return;
        }

        switch (status.State)
        {
            case SoloTaskRunState.Starting:
                StatusText = "Starting";
                ActionText = "Please wait";
                CanOperate = false;
                break;
            case SoloTaskRunState.Running:
                StatusText = "Running";
                ActionText = "Stop";
                CanOperate = !isOperationPending;
                break;
            case SoloTaskRunState.Stopping:
                StatusText = "Stopping";
                ActionText = "Please wait";
                CanOperate = false;
                break;
            default:
                StatusText = "bootable";
                ActionText = "Start";
                CanOperate = !isOperationPending;
                break;
        }
    }

    /// <summary>
    /// Generate stable and distinguishable display names by instance type.
    /// </summary>
    private static string GetDisplayName(InstanceEndpoint endpoint)
    {
        return endpoint.InstanceType switch
        {
            BetterGiInstanceType.Primary => "master instance",
            BetterGiInstanceType.ChildSession => $"Desktop clone (session {endpoint.WindowsSessionId})",
            BetterGiInstanceType.WebView => $"Yunyuan Shen ({endpoint.InstanceName ?? endpoint.ProcessId.ToString()}）",
            _ => $"Example {endpoint.ProcessId}"
        };
    }
}
