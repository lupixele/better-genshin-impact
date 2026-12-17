using BetterGenshinImpact.GameTask.SoloTask.Execution;
using BetterGenshinImpact.Model;
using BetterGenshinImpact.Service.Instance;
using CommunityToolkit.Mvvm.ComponentModel;
using System;

namespace BetterGenshinImpact.ViewModel.Windows;

/// <summary>
/// The instance row in the Yuanyuanshen management window only displays the known status of processes, connections, and independent tasks.
/// </summary>
public sealed partial class CloudWebInstanceRowViewModel : ObservableObject
{
    /// <summary>
    /// The instance name is also the identifier of its independent browser data directory.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// The current online endpoint; the connection is still re-verified by the instance service during operation.
    /// </summary>
    public InstanceEndpoint? Endpoint { get; private set; }

    /// <summary>
    /// Whether the instance process is still running.
    /// </summary>
    [ObservableProperty]
    private bool _isRunning;

    /// <summary>
    /// Whether the main instance is connected; a successful connection does not mean that the game is logged in or that the screenshot maker is ready.
    /// </summary>
    [ObservableProperty]
    private bool _isConnected;

    /// <summary>
    /// Connection status displayed inline.
    /// </summary>
    [ObservableProperty]
    private string _statusText = "Not started";

    /// <summary>
    /// Current independent task or next step operation prompt.
    /// </summary>
    [ObservableProperty]
    private string _detailText = "Login status is saved independently";

    /// <summary>
    /// The main action opens a game or view window based on the process status display.
    /// </summary>
    [ObservableProperty]
    private string _actionText = "Open the game";

    /// <summary>
    /// Whether to allow processes to be launched or connected game windows to be activated.
    /// </summary>
    [ObservableProperty]
    private bool _canOpen;

    /// <summary>
    /// Is it possible to gracefully shut down the instance via the online endpoint.
    /// </summary>
    [ObservableProperty]
    private bool _canClose;

    /// <summary>
    /// Deletion of browser data is only allowed if the process has exited and no other operations are being performed.
    /// </summary>
    [ObservableProperty]
    private bool _canDelete;

    /// <summary>
    /// Create long-term reusable display rows by instance name to avoid rebuilding the control during polling.
    /// </summary>
    public CloudWebInstanceRowViewModel(string name)
    {
        Name = name;
    }

    /// <summary>
    /// Merge instance basic information, online connections and independent task snapshots, and update display and operation permissions.
    /// </summary>
    public void Update(
        CloudWebInstanceItem instance,
        InstanceEndpoint? endpoint,
        SoloTaskStatusSnapshot? status,
        Func<string?, string> getTaskDisplayName,
        bool isOperationPending)
    {
        Endpoint = endpoint;
        IsConnected = endpoint is not null;
        IsRunning = instance.IsRunning || IsConnected;
        StatusText = IsConnected ? "Connected" : IsRunning ? "Waiting for connection" : "Not started";
        ActionText = IsConnected ? "View window" : IsRunning ? "Waiting for connection" : "Open the game";
        CanOpen = !isOperationPending && (!IsRunning || IsConnected);
        CanClose = !isOperationPending && IsConnected;
        CanDelete = !isOperationPending && !IsRunning;

        // A connection only indicates that the process is online; IPC registrations are not mistaken for game readiness, and Pulonia's running status is not speculated.
        if (status?.IsActive == true)
        {
            var phase = status.State switch
            {
                SoloTaskRunState.Starting => "Task starting",
                SoloTaskRunState.Stopping => "Task is stopped",
                _ => "Executing"
            };
            DetailText = $"{phase} · {getTaskDisplayName(status.TaskId)}";
        }
        else
        {
            DetailText = IsConnected ? "No independent tasks yet" : IsRunning
                ? "Please wait for the connection, or you can close it manually from the game window"
                : "Login status is saved independently";
        }
    }
}
