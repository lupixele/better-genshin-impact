using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Script;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Exception;

using BetterGenshinImpact.View;
using Microsoft.Extensions.Logging;
using System;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Runtime;
using static BetterGenshinImpact.GameTask.Common.TaskControl;
using BetterGenshinImpact.Service;
using BetterGenshinImpact.Service.Notification;
using BetterGenshinImpact.Service.Notification.Model.Enum;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.GameTask.SoloTask.Execution;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.Helpers;
using Wpf.Ui.Violeta.Controls;

namespace BetterGenshinImpact.GameTask;

/// <summary>
/// Used to execute arbitrary methods as independent tasks
/// </summary>
public class TaskRunner
{
    private readonly ILogger<TaskRunner> _logger = App.GetLogger<TaskRunner>();

    /// <summary>
    /// Forward stop buttons, global hotkeys, and runtime environment shutdown to local CTS for this round.
    /// </summary>
    private readonly TaskStopService _taskStopService = App.GetService<TaskStopService>();

    /// <summary>
    /// Windows Notification Suppression Service during standalone task running.
    /// </summary>
    private readonly WindowsNotificationSuppressionService _windowsNotificationSuppressionService =
        App.GetService<WindowsNotificationSuppressionService>()!;

    /// <summary>
    /// The orchestration service of the game running environment is used to start the screenshotter on demand. TaskRunner has multiple direct news, which are temporarily obtained from the container.
    /// </summary>
    private readonly GameRuntimeService _gameRuntimeService = App.GetService<GameRuntimeService>()!;

    public TaskRunner()
    {
    }

    /// <summary>
    /// Lock and use this round's independent cancellation token to run the task.
    /// </summary>
    /// <param name="action">Receive the task operation of this round’s running environment and cancellation token. The task only uses this running environment and does not query "current"</param>
    /// <param name="waitForMainUi">Whether to wait to enter the game interface where the screenshot can be executed when the screenshot is started this round; it will not wait when the screenshot is already running. </param>
    /// <param name="requestToken">The cancellation token attached by the caller. </param>
    /// <param name="taskName">The name of the task to write the log, which can be empty. </param>
    public async Task RunCurrentAsync(Func<GameRuntime, CancellationToken, Task> action, bool waitForMainUi = true,
        CancellationToken requestToken = default, string? taskName = null)
    {
        _ = await RunCurrentWithResultAsync(action, waitForMainUi, requestToken, taskName);
    }

    /// <summary>
    /// Run any task operation with a lock and return a clear end reason.
    /// </summary>
    /// <param name="action">Receive the task operation of this round’s running environment and cancellation token. </param>
    /// <param name="waitForMainUi">Whether to wait to enter the game interface where the screenshot can be executed when the screenshot is started this round; it will not wait when the screenshot is already running. </param>
    /// <param name="requestToken">The cancellation token attached by the caller. </param>
    /// <param name="taskName">The name of the task to write the log, which can be empty. </param>
    public Task<SoloTaskRunResult> RunCurrentWithResultAsync(
        Func<GameRuntime, CancellationToken, Task> action,
        bool waitForMainUi = true,
        CancellationToken requestToken = default,
        string? taskName = null)
    {
        ArgumentNullException.ThrowIfNull(action);
        return RunCoreAsync(async (runtime, ct) =>
        {
            await action(runtime, ct);
            return null;
        }, waitForMainUi, taskName, requestToken);
    }

    /// <summary>
    /// Starts the task in the background without waiting for completion.
    /// </summary>
    /// <param name="action">Receive the task operation of this round’s running environment and cancellation token. </param>
    /// <param name="waitForMainUi">Whether to wait to enter the game interface where the screenshot can be executed when the screenshot is started this round; it will not wait when the screenshot is already running. </param>
    /// <param name="requestToken">The cancellation token attached by the caller. </param>
    public void FireAndForget(Func<GameRuntime, CancellationToken, Task> action, bool waitForMainUi = true,
        CancellationToken requestToken = default)
    {
        Task.Run(() => RunCurrentAsync(action, waitForMainUi, requestToken));
    }

    /// <summary>
    /// Run task operations in the thread pool.
    /// </summary>
    /// <param name="action">Receive the task operation of this round’s running environment and cancellation token. </param>
    /// <param name="waitForMainUi">Whether to wait to enter the game interface where the screenshot can be executed when the screenshot is started this round; it will not wait when the screenshot is already running. </param>
    /// <param name="requestToken">The cancellation token attached by the caller. </param>
    /// <param name="taskName">The name of the task to write the log, which can be empty. </param>
    public async Task RunThreadAsync(Func<GameRuntime, CancellationToken, Task> action, bool waitForMainUi = true,
        CancellationToken requestToken = default, string? taskName = null)
    {
        await Task.Run(() => RunCurrentAsync(action, waitForMainUi, requestToken, taskName));
    }

    /// <summary>
    /// Runs an independent task of a type known at compile time. The task is constructed after getting the running environment of this round, and the old value of the last binding will not be read during the construction period.
    /// </summary>
    /// <param name="create">Use this round’s running environment to construct tasks. </param>
    /// <param name="param">Business parameters for this run. </param>
    /// <param name="waitForMainUi">Whether to wait to enter the game interface where tasks can be executed when the screenshot is newly launched this round. </param>
    /// <param name="requestToken">The cancellation token attached by the caller. </param>
    /// <returns>Run result, including the task result when the task ends normally. </returns>
    public Task<SoloTaskRunResult> RunSoloTaskAsync<TParam, TData>(
        Func<GameRuntime, ISoloTask<TParam, TData>> create,
        TParam param,
        bool waitForMainUi = true,
        CancellationToken requestToken = default)
        where TParam : class, new()
        where TData : class
    {
        ArgumentNullException.ThrowIfNull(create);
        ArgumentNullException.ThrowIfNull(param);
        return Task.Run(() => RunCoreAsync(async (runtime, ct) =>
        {
            var task = create(runtime);
            return await task.ExecuteAsync(param, ct);
        }, waitForMainUi, null, requestToken));
    }

    /// <summary>
    /// Runs registered independent tasks by descriptor for use by the independent task running service.
    /// </summary>
    /// <param name="task">Task descriptor. </param>
    /// <param name="param">Parameter object, the type must be the parameter type of the descriptor. </param>
    /// <param name="onStarted"> Called after task construction and before running, the running service is switched to "running" accordingly. </param>
    /// <param name="config">Configuration root; resolved from the service container when empty. </param>
    /// <param name="requestToken">The cancellation token attached by the caller. </param>
    /// <returns>Run result, including the task result when the task ends normally. </returns>
    public Task<SoloTaskRunResult> RunSoloTaskAsync(
        SoloTaskDescriptor task,
        object param,
        Action? onStarted = null,
        AllConfig? config = null,
        CancellationToken requestToken = default)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(param);
        return Task.Run(() => RunCoreAsync(async (runtime, ct) =>
        {
            var instance = task.CreateTask(App.ServiceProvider, runtime, config);
            onStarted?.Invoke();
            return await task.RunAsync(instance, param, ct);
        }, task.WaitForMainUi, task.DisplayName, requestToken));
    }

    /// <summary>
    /// Lock and use this round's independent cancellation token to run the task, and map exceptions and task results to running results.
    /// </summary>
    /// <param name="action">Receive the task operation of this round’s running environment and cancellation token, and return the task result or null. </param>
    /// <param name="waitForMainUi">Whether to wait to enter the game interface where tasks can be executed when the screenshot is newly launched this round. </param>
    /// <param name="taskName">The name of the task to write the log, which can be empty. </param>
    /// <param name="requestToken">The cancellation token attached by the caller. </param>
    /// <exception cref="InvalidOperationException">The current asynchronous stream already holds a task session. </exception>
    private async Task<SoloTaskRunResult> RunCoreAsync(
        Func<GameRuntime, CancellationToken, Task<ISoloTaskResult?>> action,
        bool waitForMainUi,
        string? taskName,
        CancellationToken requestToken)
    {
        // The code in the session already holds the task lock, and re-entry will only be rejected. An error will be reported directly for easy location.
        if (GameTaskSessionScope.IsActive)
        {
            throw new InvalidOperationException("Currently in the task session, the task can no longer be started through TaskRunner. Please call RunAsync of the task directly.");
        }

        // Lock
        var hasLock = await TaskSemaphore.WaitAsync(0);
        if (!hasLock)
        {
            _logger.LogError("Task startup failed: There is currently an independent task running. Please do not execute the task repeatedly!");
            return new SoloTaskRunResult
            {
                Outcome = SoloTaskRunOutcome.Rejected,
                ErrorMessage = "There are independent tasks running on the current instance"
            };
        }

        var name = string.IsNullOrEmpty(taskName) ? string.Empty : taskName;
        var runCancellation = requestToken.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(requestToken)
            : new CancellationTokenSource();
        var stopReasonValue = -1;
        IDisposable? stopRegistration = null;
        IDisposable? notificationSuppression = null;
        var result = new SoloTaskRunResult { Outcome = SoloTaskRunOutcome.Completed };
        // It only has value after entering the mission mode, and it will be used to exit the mission mode at the end.
        GameRuntime? taskRuntime = null;
        try
        {
            // Modify the system settings after successfully obtaining the independent task lock to avoid briefly switching to Do Not Disturb when the startup request is rejected.
            notificationSuppression = _windowsNotificationSuppressionService.TrySuppressForSoloTask();
            stopRegistration = _taskStopService.Register(reason =>
            {
                Interlocked.CompareExchange(ref stopReasonValue, (int)reason, -1);
                TryCancel(runCancellation);
            });
            _logger.LogInformation("→ {Text}", name + "Mission starts!");

            // This round of tokens covers game startup waiting, mission mode and all business operations.
            var runtime = await AcquireRuntimeAsync(waitForMainUi, runCancellation.Token);
            runCancellation.Token.ThrowIfCancellationRequested();
            Init(runtime);
            taskRuntime = runtime;
            RunnerContext.Instance.Clear();

            ISoloTaskResult? taskResult;
            using (GameTaskSessionScope.Enter())
            {
                taskResult = await action(runtime, runCancellation.Token);
            }

            result = new SoloTaskRunResult
            {
                Outcome = SoloTaskRunOutcome.Completed,
                ErrorMessage = taskResult is { Kind: SoloTaskResultKind.Failed } ? taskResult.Message : null,
                TaskResult = taskResult
            };
            ReportTaskResult(name, taskResult);
        }
        catch (NormalEndException e)
        {
            if (!runCancellation.IsCancellationRequested)
            {
                Notify.Event(NotificationEvent.TaskCancel).Success("The task ends normally");
            }
            _logger.LogInformation("Task interrupted:{Msg}", e.Message);
            if (RunnerContext.Instance.IsContinuousRunGroup)
            {
                // During continuous execution, an exception is thrown and execution is terminated.
                throw;
            }

            result = new SoloTaskRunResult
            {
                Outcome = runCancellation.IsCancellationRequested
                    ? SoloTaskRunOutcome.Cancelled
                    : SoloTaskRunOutcome.Completed
            };
        }
        catch (OperationCanceledException)
        {
            var stopReason = Volatile.Read(ref stopReasonValue) >= 0
                ? ((TaskStopReason)Volatile.Read(ref stopReasonValue)).ToString()
                : "caller cancels";
            _logger.LogInformation("Task interrupted:{Msg}, source:{Reason}", "Task canceled", stopReason);
            if (RunnerContext.Instance.IsContinuousRunGroup)
            {
                // During continuous execution, an exception is thrown and execution is terminated.
                throw;
            }

            result = new SoloTaskRunResult { Outcome = SoloTaskRunOutcome.Cancelled };
        }
        catch (Exception e)
        {
            Notify.Event(NotificationEvent.TaskError).Error("Task execution exception", e);
            _logger.LogError(e.Message);
            _logger.LogDebug(e.StackTrace);
            result = new SoloTaskRunResult
            {
                Outcome = SoloTaskRunOutcome.Faulted,
                ErrorMessage = e.GetBaseException().Message
            };
        }
        finally
        {
            try
            {
                if (taskRuntime is not null)
                {
                    End(taskRuntime);
                }
            }
            catch (Exception e)
            {
                _logger.LogWarning(e, "Exception occurred while cleaning up independent task mode: {Message}", e.Message);
            }
            finally
            {
                _logger.LogInformation("→ {Text}", name + "Mission ended");
                try
                {
                    RunnerContext.Instance.Clear();
                }
                finally
                {
                    try
                    {
                        notificationSuppression?.Dispose();
                    }
                    finally
                    {
                        stopRegistration?.Dispose();
                        runCancellation.Dispose();

                        // release lock
                        if (hasLock)
                        {
                            TaskSemaphore.Release();
                        }
                    }
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Record the business results returned by the task; send task exception notifications for failed results, keeping the same reminder as when the original exception failed.
    /// </summary>
    /// <param name="name">Task name. </param>
    /// <param name="taskResult">Task result, null when the delegate runs. </param>
    private void ReportTaskResult(string name, ISoloTaskResult? taskResult)
    {
        if (taskResult is null)
        {
            return;
        }

        if (taskResult.Kind == SoloTaskResultKind.Failed)
        {
            _logger.LogError("{Name}Task failed: {Message}({Reason})", name, taskResult.Message, taskResult.ReasonCode);
            Notify.Event(NotificationEvent.TaskError).Error($"{name}Task failed: {taskResult.Message}");
            return;
        }

        if (!string.IsNullOrEmpty(taskResult.Message))
        {
            _logger.LogInformation("{Name}Task results: {Kind}, {Message}", name, taskResult.Kind, taskResult.Message);
        }
    }

    /// <summary>
    /// Obtain the running environment used by this round of tasks: start the screenshotter on demand → wait to enter the executable task interface when this round is newly started → wait for the automatic update of the subscription script to complete
    /// </summary>
    /// <param name="waitForMainUi">Whether to wait to enter the executable task interface when starting the screenshotter this round; do not wait when the screenshotter is already running</param>
    /// <param name="ct">Cancellation token for this round of tasks</param>
    /// <returns>The running environment used by this round of tasks</returns>
    /// <exception cref="NormalEndException">The screenshot maker cannot be started, or the screenshot maker is stopped while waiting</exception>
    /// <exception cref="TimeoutException">Timeout waiting to enter the game or waiting for the subscription script to update</exception>
    private async Task<GameRuntime> AcquireRuntimeAsync(bool waitForMainUi, CancellationToken ct)
    {
        var runtime = _gameRuntimeService.Current;
        if (runtime is null)
        {
            var started = await StartRuntimeOrThrowAsync(ct);
            if (waitForMainUi)
            {
                // The screenshots identified as synchronous are matched with the template and put into the thread pool for execution to prevent the caller from getting stuck in the interface when using the UI thread.
                await Task.Run(() => new WaitForGameReadyTask(started).Start(ct), ct);
            }

            runtime = started;
        }

        // Auto-update deletes and re-checks out the user scripts directory and waits for it to finish before executing the task
        await ScriptRepoUpdater.Instance.WaitForAutoUpdateAsync(ct);
        return runtime;
    }

    /// <summary>
    /// Start the screenshot and return to the bound running environment; prompt the user if it cannot be started, and end the current round of tasks according to normal interruption.
    /// </summary>
    /// <param name="ct">Cancellation token for this round of tasks</param>
    /// <returns>The running environment bound to this startup</returns>
    /// <exception cref="NormalEndException">Screenshot maker cannot be started</exception>
    private async Task<GameRuntime> StartRuntimeOrThrowAsync(CancellationToken ct)
    {
        var runtime = await _gameRuntimeService.StartAsync(ct);
        ct.ThrowIfCancellationRequested();
        if (runtime is not null)
        {
            return runtime;
        }

        // Reasons such as window not found, user cancellation, etc. have been prompted by the startup process. End the task directly here, no more waiting.
        UIDispatcherHelper.Invoke(() => { Toast.Warning("Please start the screenshot taker on the startup page before using this function."); });
        throw new NormalEndException("Screenshotter does not start");
    }

    /// <summary>
    /// Try your best to cancel this round of CTS; there is no need to process it again when the CTS has been released due to the end of concurrency.
    /// </summary>
    private static void TryCancel(CancellationTokenSource cancellation)
    {
        try
        {
            cancellation.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The task has been completed and entered the resource release phase without repeated cancellation.
        }
    }

    /// <summary>
    /// Enter mission mode: clean mask and activate game window
    /// </summary>
    /// <param name="runtime">Operating environment of this round</param>
    private static void Init(GameRuntime runtime)
    {
        // When the running environment is stopped during the startup waiting period, the current round of tasks ends directly.
        runtime.ThrowIfStopping();

        // Enter task mode: real-time triggers enabled by the user are deactivated in the next frame, and only triggers enabled by tasks or scripts through AddTrigger are run during the task.
        TaskTriggerDispatcher.Instance().BeginTask();

        // The map mask trigger will also be reset when it is deactivated, but it will have to wait for the next frame; here it is reset synchronously to ensure that click penetration is restored before the first click of the task.
        // Clear drawing content
        runtime.MaskWindowMapState.Reset();
        runtime.MaskWindowDrawingBoard.ClearAll();

        // Activate the Genshin Impact window; the display of the mask will be automatically restored after being reported to IMaskWindowHost in the next frame.
        runtime.Window.Activate();

        // The game gets focus and then releases it to prevent mouse-up events from falling on the BGI interface.
        // [Input state security] Release all remaining keys before starting the task.
        // When the assistant triggers the command, the game character may be rushing/encouraging (long press W/Shift/Space, etc.), and the button may remain pressed.
        // If not released before the start of a new mission, the remaining keystrokes will cause the character in the new mission to continue to move or behave abnormally.
        // Symmetric with InputHub.ReleaseAll() in End(), ensuring that the task enters in a clean input state.
        InputHub.ReleaseAll();
    }

    /// <summary>
    /// Exit mission mode: release the button and clear the mask
    /// </summary>
    /// <param name="runtime">Operating environment of this round</param>
    private static void End(GameRuntime runtime)
    {
        // Exit task mode and resume real-time triggers according to user configuration in the next frame.
        // Put it at the front: Even if the screenshot maker has been stopped in the task, make sure that it will not stay in task mode the next time it is started.
        TaskTriggerDispatcher.InstanceNullable()?.EndTask();

        // The running environment has been stopped in the task: keys and masks have been cleaned up by the unbinding process
        if (runtime.IsStopping)
        {
            return;
        }

        InputHub.ReleaseAll();

        runtime.MaskWindowDrawingBoard.ClearAll();
        HtmlMaskWindow.CloseAll();
    }

}
