using BetterGenshinImpact.GameTask.Common.BgiVision;

namespace BetterGenshinImpact.GameTask;

/// <summary>
/// trigger interface
/// * Can be used for task triggering and control display before task triggering
/// * It can also be the task itself
///
/// If you need to continuously obtain game images in a short period of time, use triggers;
/// If you need to sleep and wait and have a certain process, you should implement the Task yourself.
///
/// Life cycle: The instance is created when the screenshot is started and discarded when the screenshot is stopped. It will not be rebuilt during this period.
/// Whether to run is determined by <see cref="TaskTriggerDispatcher"/> every frame: look at <see cref="IsEnabledByConfig"/> when not in the task,
/// Only triggers enabled by the task or script via AddTrigger are run in the task. Callback <see cref="OnEnabled"/> / <see cref="OnDisabled"/> when the status changes.
/// All callbacks are executed serially in the scheduler's Tick, and there is no need to lock them inside the trigger.
/// </summary>
public interface ITaskTrigger
{
    /// <summary>
    /// Trigger name
    /// </summary>
    string Name { get; }

    /// <summary>
    /// Execution priority, the larger the execution priority, the higher the execution priority.
    /// </summary>
    int Priority { get; }

    /// <summary>
    /// Whether the user has enabled it. The scheduler reads every frame, and the configuration is read directly in the implementation without caching.
    /// </summary>
    bool IsEnabledByConfig { get; }

    /// <summary>
    /// Whether it is currently in exclusive mode
    /// </summary>
    bool IsExclusive { get; }

    /// <summary>
    /// It is in a state where it can run in the background (the Genshin Impact window is not active). Scheduler reads every frame
    /// </summary>
    bool IsBackgroundRunning => false;

    /// <summary>
    /// When the current interface category remains unchanged beyond the scheduling grace period, whether it is still necessary to receive screenshots of this category. Default matches Unknown.
    /// </summary>
    bool SupportsGameUiCategory(GameUiCategory category) => category == GameUiCategory.Unknown;

    /// <summary>
    /// Disable → Called when enabled, used to reset running status and load derived data
    /// </summary>
    /// <param name="options">The parameters passed in by the script through AddTrigger, if not, it will be null</param>
    void OnEnabled(object? options)
    {
    }

    /// <summary>
    /// Enable → Called when disabled, used to clean up its own drawing, UI state and waiting
    /// </summary>
    void OnDisabled()
    {
    }

    /// <summary>
    /// Operation after capturing the image. Only called when enabled and not paused
    /// </summary>
    /// <param name="content">Captured pictures and other content</param>
    void OnCapture(CaptureContent content);
}
