using System;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.ClearScript.V8;

namespace BetterGenshinImpact.Core.Script;

/// <summary>
/// Independent JS life cycle entry: Cancel waiting does not rely on Promise rejection callback, and at the same time wait for the started host operation to be cleaned up before exiting.
/// </summary>
public static class ScriptExecution
{
    /// <summary>
    /// This round of engine is created and evaluated, compatible with ordinary scripts and modules; engine, deregistration, Promise bridging and hosting operations are all concluded in this round.
    /// </summary>
    public static async Task ExecuteAsync(Func<CancellationToken, V8ScriptEngine> createEngine,
        Func<V8ScriptEngine, object?> evaluate, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var operations = new ScriptHostOperations(ct);
        var scheduler = new ScriptPromiseTaskScheduler();
        V8ScriptEngine? engine = null;
        CancellationTokenRegistration registration = default;
        try
        {
            // ClearScript 7.4.5 uses TaskScheduler.Current when converting Task to Promise.
            // Fixed to the current round scheduler, neither modifying global exception filtering nor leaving post-interrupt callbacks unobserved.
            var evaluation = await Task.Factory.StartNew(() =>
            {
                using var context = operations.Activate();
                ct.ThrowIfCancellationRequested();
                engine = createEngine(operations.Token);
                registration = ct.Register(() => TryInterrupt(engine));
                ct.ThrowIfCancellationRequested();
                return evaluate(engine);
            }, CancellationToken.None, TaskCreationOptions.DenyChildAttach, scheduler).ConfigureAwait(false);

            if (evaluation is Task promise)
            {
                Observe(promise);
                // Interruption may cause the Promise to never settle; cancellation must have an independent exit and cannot just await the promise.
                var completed = await Task.WhenAny(promise, scheduler.Failure).WaitAsync(ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                if (completed == scheduler.Failure)
                    ExceptionDispatchInfo.Capture(await scheduler.Failure.ConfigureAwait(false)).Throw();
                await promise.ConfigureAwait(false);
            }
            ct.ThrowIfCancellationRequested();
        }
        catch (Exception ex) when (ct.IsCancellationRequested)
        {
            throw new OperationCanceledException("JS script has stopped.", ex, ct);
        }
        finally
        {
            try
            {
                try
                {
                    // Terminate code execution; only JS is interrupted here, the host business must actually exit to return ownership of the game input.
                    TryInterrupt(engine);
                }
                finally
                {
                    // Even if the interrupt itself fails, the cleanup of the started host cannot be skipped to avoid releasing new tasks while the old tasks are still operating the game.
                    await operations.StopAndDrainAsync().ConfigureAwait(false);
                    await scheduler.WaitForIdleAsync().ConfigureAwait(false);
                }
            }
            finally
            {
                // Unregister the interrupt callback first and then release the engine to avoid canceling concurrent access to the same engine with Dispose.
                registration.Dispose();
                engine?.Dispose();
            }
        }
    }

    /// <summary>Observe the subsequent failure of the Promise that cancels the exit and no longer waits to avoid it turning into a global exception event later. </summary>
    private static void Observe(Task promise)
    {
        _ = promise.ContinueWith(completed =>
        {
            if (completed.IsFaulted)
                _ = completed.Exception;
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    /// <summary>
    /// A best effort is made to interrupt V8 execution; no need to overwrite the original execution results when the engine has finished or been released.
    /// Only interrupt competition that has been released by the engine is ignored, and normal script execution errors are not suppressed.
    /// </summary>
    private static void TryInterrupt(V8ScriptEngine? engine)
    {
        try
        {
            engine?.Interrupt();
        }
        catch (ObjectDisposedException)
        {
            // A late stop signal should not overwrite the results of an already completed script.
        }
    }
}
