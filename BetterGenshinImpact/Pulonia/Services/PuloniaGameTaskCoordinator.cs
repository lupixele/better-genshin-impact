using System;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Script;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.View;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// Prepare the game runtime environment on demand and let Pulonia share the same input ownership with existing standalone tasks.
/// </summary>
public sealed class PuloniaGameTaskCoordinator
{
    /// <summary>
    /// A unified running environment entrance for game screenshots, windows and input backends.
    /// </summary>
    private readonly GameRuntimeService _runtimeService;

    /// <summary>
    /// Use the game runtime environment service to establish the coordinator.
    /// </summary>
    public PuloniaGameTaskCoordinator(GameRuntimeService runtimeService)
    {
        _runtimeService = runtimeService;
    }

    /// <summary>
    /// Wait for the global task lock, start a game session if necessary, wait for the subscription script automatic update to end, and enter existing task mode.
    /// The lease records the running environment returned by this startup, and the tasks within the node only use it.
    /// </summary>
    /// <exception cref="InvalidOperationException">The current asynchronous stream already holds a task session, or the game running environment cannot be prepared. </exception>
    /// <exception cref="TimeoutException">Timeout waiting for the subscription script to automatically update. </exception>
    public async Task<PuloniaGameTaskLease> AcquireAsync(CancellationToken ct)
    {
        // The task lock is already held in the session (the semaphore cannot be reentrant), and waiting again will cause permanent suspension; consistent with TaskRunner, an error will be reported directly for easy location.
        if (GameTaskSessionScope.IsActive)
            throw new InvalidOperationException("You are currently in a task session and cannot obtain the game task lease again. Please use the already held running environment directly.");

        // First try to obtain the task lock immediately; when it is occupied by an independent task or script, prompt first and then wait to avoid the log window having no output and looking like it is stuck.
        if (!await TaskControl.TaskSemaphore.WaitAsync(0, ct).ConfigureAwait(false))
        {
            TaskControl.Logger.LogInformation("One-stop: There are other tasks currently running, wait for it to end before continuing");
            await TaskControl.TaskSemaphore.WaitAsync(ct).ConfigureAwait(false);
        }
        GameRuntime? runtime = null;
        try
        {
            runtime = await _runtimeService.StartAsync(ct).ConfigureAwait(false);
            if (runtime is null || runtime.IsStopping)
                throw new InvalidOperationException("Unable to prepare the game running environment.");
            ct.ThrowIfCancellationRequested();

            // Auto-update deletes and re-checks out the user script directory, waiting for it to finish before executing the node like TaskRunner
            await ScriptRepoUpdater.Instance.WaitForAutoUpdateAsync(ct).ConfigureAwait(false);

            // Pulonia nodes always use this run token along the call chain and do not create independent task execution scopes.
            BeginTaskState(runtime);
            RunnerContext.Instance.Clear();
            return new PuloniaGameTaskLease(runtime);
        }
        catch
        {
            try
            {
                CleanupTaskState(runtime);
            }
            finally
            {
                TaskControl.TaskSemaphore.Release();
            }
            throw;
        }
    }

    /// <summary>
    /// Enters an existing mission mode for the Pulonia game node, but does not create another mission execution entry.
    /// </summary>
    /// <param name="runtime">The operating environment of this lease record</param>
    private static void BeginTaskState(GameRuntime runtime)
    {
        TaskTriggerDispatcher.Instance().BeginTask();
        runtime.MaskWindowMapState.Reset();
        runtime.MaskWindowDrawingBoard.ClearAll();
        runtime.Window.Activate();
    }

    /// <summary>
    /// Even if task mode cleanup fails, continue trying to release input and clear the temporary run context.
    /// </summary>
    /// <param name="runtime">The running environment of the lease record; if the startup fails, it is null, and the cleanup of the mask drawing board will be skipped in this case </param>
    internal static void CleanupTaskState(GameRuntime? runtime)
    {
        try
        {
            TaskTriggerDispatcher.InstanceNullable()?.EndTask();
        }
        finally
        {
            try
            {
                InputHub.ReleaseAll();
            }
            finally
            {
                try
                {
                    runtime?.MaskWindowDrawingBoard.ClearAll();
                }
                finally
                {
                    try
                    {
                        HtmlMaskWindow.CloseAll();
                    }
                    finally
                    {
                        RunnerContext.Instance.Clear();
                    }
                }
            }
        }
    }
}

/// <summary>
/// A game-type node holds ownership of mission modes and inputs.
/// </summary>
public sealed class PuloniaGameTaskLease : IDisposable
{
    /// <summary>
    /// Prevent task locks from being released repeatedly.
    /// </summary>
    private int _disposed;

    /// <summary>
    /// Action to replace the default release process; only used for test leases that do not touch the game, production leases are empty.
    /// </summary>
    private readonly Action? _release;

    /// <summary>
    /// The running environment bound when acquiring the lease. Tasks within the node only use it; after it stops, the node under this lease fails and does not switch to a new operating environment.
    /// </summary>
    public GameRuntime Runtime { get; }

    /// <summary>
    /// Create a game node lease that has entered mission mode.
    /// </summary>
    /// <param name="runtime">The operating environment returned by this startup</param>
    internal PuloniaGameTaskLease(GameRuntime runtime)
    {
        Runtime = runtime;
    }

    /// <summary>
    /// Create a lease that does not hold a task lock or enter task mode, and only calls the given action when released; it can be used for unit testing to replace the game session without touching the game.
    /// </summary>
    /// <param name="runtime"> is given to the running environment of the executor and number cutter. It can be a fake object in the test </param>
    /// Action called when <param name="release"> is released </param>
    internal PuloniaGameTaskLease(GameRuntime runtime, Action release)
    {
        Runtime = runtime;
        _release = release;
    }

    /// <summary>
    /// Releases all keys, exits mission mode, and returns the global mission lock; the game session is retained for reuse by subsequent nodes.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        if (_release is not null)
        {
            _release();
            return;
        }
        try
        {
            PuloniaGameTaskCoordinator.CleanupTaskState(Runtime);
        }
        finally
        {
            TaskControl.TaskSemaphore.Release();
        }
    }
}
