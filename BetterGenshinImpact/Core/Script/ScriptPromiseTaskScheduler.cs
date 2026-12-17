using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BetterGenshinImpact.Core.Script;

/// <summary>
/// Receive ClearScript's Task/Promise completion callback, observe callback exceptions caused by interruptions, and notify the script entry without leaking to global exception handling.
/// </summary>
internal sealed class ScriptPromiseTaskScheduler : TaskScheduler
{
    /// <summary>Protect the collection of queued and executing tasks. </summary>
    private readonly object _gate = new();

    /// <summary>The script callback task that has not yet exited is used to wait for the end before the engine is released. </summary>
    private readonly HashSet<Task> _tasks = [];

    /// <summary>The first bridge exception that cannot be sent back to JS Promise, use the result instead of the fault task to prevent it from being unobserved again. </summary>
    private readonly TaskCompletionSource<Exception> _failure = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary> Completed when the current batch of scheduled tasks is cleared, and re-created when new tasks are added. </summary>
    private TaskCompletionSource _idle = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The Promise bridge error signal of the current script. </summary>
    public Task<Exception> Failure => _failure.Task;

    /// <summary>Create an initially idle script callback scheduler. </summary>
    public ScriptPromiseTaskScheduler() => _idle.SetResult();

    /// <summary>Give the V8 entry or Promise callback to the thread pool and do not occupy the WPF UI thread. </summary>
    protected override void QueueTask(Task task)
    {
        lock (_gate)
        {
            if (_tasks.Count == 0)
                _idle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _tasks.Add(task);
        }
        ThreadPool.UnsafeQueueUserWorkItem(static work => work.Scheduler.Execute(work.Task),
            (Scheduler: this, Task: task), preferLocal: false);
    }

    /// <summary>All tasks go through a unified entrance to avoid inline callbacks bypassing exception observation. </summary>
    protected override bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued) => false;

    /// <summary>Provides a debugger-readable snapshot of the scheduled task. </summary>
    protected override IEnumerable<Task> GetScheduledTasks()
    {
        lock (_gate)
            return _tasks.ToArray();
    }

    /// <summary>Execute and observe the callback result; when the Promise is no longer completed after V8 is interrupted, the running entry can still receive failures or cancellations. </summary>
    private void Execute(Task task)
    {
        try
        {
            TryExecuteTask(task);
            if (task.IsFaulted)
            {
                // Reading Exception means observing the continuation task within ClearScript that is not returned to the caller.
                _failure.TrySetResult(task.Exception!);
            }
        }
        finally
        {
            lock (_gate)
            {
                _tasks.Remove(task);
                if (_tasks.Count == 0)
                    _idle.TrySetResult();
            }
        }
    }

    /// <summary>Wait until the host cleanup is completed, and then wait for the currently delivered V8 callback to exit. </summary>
    public Task WaitForIdleAsync()
    {
        lock (_gate)
            return _idle.Task;
    }
}
