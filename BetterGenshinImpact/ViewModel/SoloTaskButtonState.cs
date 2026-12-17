using BetterGenshinImpact.GameTask.SoloTask.Execution;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel;

/// <summary>
/// The read-only display state of a standalone task button.
/// </summary>
/// <param name="taskId">The independent task identifier managed by this button</param>
public sealed partial class SoloTaskButtonState(string taskId) : ObservableObject
{
    /// <summary>
    /// This button is responsible for managing the independent task identity.
    /// </summary>
    public string TaskId { get; } = taskId;

    /// <summary>
    /// The total number of instances currently manageable.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ButtonText))]
    private int _targetCount = 1;

    /// <summary>
    /// The number of instances currently running this task.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ButtonText))]
    private int _activeRunCount;

    /// <summary>
    /// The current running status in a single instance target; when there are multiple instances, it does not participate in button text judgment.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ButtonText))]
    [NotifyPropertyChangedFor(nameof(CanInteract))]
    private SoloTaskRunState _singleTargetState;

    /// <summary>
    /// Whether the start or stop request issued by this button is still waiting for confirmation by the target instance.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ButtonText))]
    [NotifyPropertyChangedFor(nameof(CanInteract))]
    private bool _isOperationPending;

    /// <summary>
    /// Whether the single instance is currently occupied by other independent tasks.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanInteract))]
    private bool _isBlockedByOtherTask;

    /// <summary>
    /// Generate button text based on number of instances and number of activity runs.
    /// </summary>
    public string ButtonText => IsOperationPending
        ? "Processing…"
        : TargetCount <= 1
            ? SingleTargetState switch
            {
                SoloTaskRunState.Starting => "Starting",
                SoloTaskRunState.Running => "Stop",
                SoloTaskRunState.Stopping => "Stopping",
                _ => "Start"
            }
            : ActiveRunCount > 0 ? $"Management({ActiveRunCount})" : "Start";

    /// <summary>
    /// Whether re-entering the startup or management process is currently allowed.
    /// </summary>
    public bool CanInteract => !IsOperationPending
                               && !IsBlockedByOtherTask
                               && (TargetCount > 1 || SingleTargetState is SoloTaskRunState.Idle or SoloTaskRunState.Running);

    /// <summary>
    /// Refresh button display with latest instance snapshot.
    /// </summary>
    public void Update(
        int targetCount,
        int activeRunCount,
        SoloTaskRunState singleTargetState,
        bool isBlockedByOtherTask,
        bool isOperationPending)
    {
        TargetCount = targetCount;
        ActiveRunCount = activeRunCount;
        SingleTargetState = singleTargetState;
        IsBlockedByOtherTask = isBlockedByOtherTask;
        IsOperationPending = isOperationPending;
    }
}
