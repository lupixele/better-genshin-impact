using BetterGenshinImpact.Core.Script;
using Microsoft.ClearScript;
using Microsoft.ClearScript.JavaScript;
using Microsoft.ClearScript.V8;

namespace BetterGenshinImpact.UnitTest.ScriptTests;

/// <summary>
/// Use real V8 with controlled hosting to validate JS cancellation without initializing the app, launching the game, or simulating input.
/// </summary>
[Collection("ScriptExecution")]
public sealed class ScriptExecutionTests
{
    /// <summary>Pure JS Promises that no longer settle must also have independent cancellation exits. </summary>
    [Fact]
    public async Task NeverSettledPromise_CanBeStopped()
    {
        using var cancellation = new CancellationTokenSource();
        var entered = Signal();
        var execution = ScriptExecution.ExecuteAsync(_ =>
        {
            var engine = CreateEngine();
            engine.AddHostObject("entered", new Action(() => entered.TrySetResult()));
            return engine;
        }, engine => engine.Evaluate("new Promise(() => entered())"), cancellation.Token);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => execution.WaitAsync(TimeSpan.FromSeconds(15)));
        }
        finally
        {
            cancellation.Cancel();
        }
    }

    /// <summary>The synchronization infinite loop is still interrupted by V8, and you cannot just cancel the Promise wait and retain the JS execution thread. </summary>
    [Fact]
    public async Task SynchronousLoop_CanBeStopped()
    {
        using var cancellation = new CancellationTokenSource();
        var entered = Signal();
        var execution = ScriptExecution.ExecuteAsync(_ =>
        {
            var engine = CreateEngine();
            engine.AddHostObject("entered", new Action(() => entered.TrySetResult()));
            return engine;
        }, engine => engine.Evaluate("entered(); while (true) {}"), cancellation.Token);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => execution.WaitAsync(TimeSpan.FromSeconds(15)));
        }
        finally
        {
            cancellation.Cancel();
        }
    }

    /// <summary>After the host cancels, neither JS catch nor Promise bridge interruption can prevent the execution from ending. The host finally must exit first. </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HostCancellation_WaitsForCleanupEvenIfScriptCatches(bool catchesCancellation)
    {
        using var cancellation = new CancellationTokenSource();
        var entered = Signal();
        var cleanupEntered = Signal();
        var allowCleanup = Signal();
        var cleaned = false;
        var execution = ScriptExecution.ExecuteAsync(token =>
        {
            var engine = CreateEngine();
            engine.AddHostObject("route", new Func<Task>(async () =>
            {
                using var operation = ScriptHostOperations.Enter();
                entered.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, token).ConfigureAwait(false);
                }
                finally
                {
                    cleanupEntered.TrySetResult();
                    await allowCleanup.Task.ConfigureAwait(false);
                    cleaned = true;
                }
            }));
            return engine;
        }, engine => engine.Evaluate(catchesCancellation
            ? "(async () => { try { await route(); } catch (error) {} await new Promise(() => {}); })()"
            : "(async () => { await route(); })()"), cancellation.Token);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
            cancellation.Cancel();
            await cleanupEntered.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.False(execution.IsCompleted);
            allowCleanup.TrySetResult();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => execution.WaitAsync(TimeSpan.FromSeconds(15)));
            Assert.True(cleaned);
        }
        finally
        {
            allowCleanup.TrySetResult();
            cancellation.Cancel();
        }
    }

    /// <summary>Even if the script does not await the started route, returning early does not bypass host cleanup. </summary>
    [Fact]
    public async Task UnawaitedHostOperation_IsCancelledAndDrainedBeforeReturn()
    {
        var cleanupEntered = Signal();
        var allowCleanup = Signal();
        var cleaned = false;
        var execution = ScriptExecution.ExecuteAsync(token =>
        {
            var engine = CreateEngine();
            engine.AddHostObject("route", new Func<Task>(async () =>
            {
                using var operation = ScriptHostOperations.Enter();
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                }
                finally
                {
                    cleanupEntered.TrySetResult();
                    await allowCleanup.Task;
                    cleaned = true;
                }
            }));
            return engine;
        }, engine => engine.Evaluate("route(); 1;"), CancellationToken.None);
        try
        {
            await cleanupEntered.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.False(execution.IsCompleted);
            allowCleanup.TrySetResult();
            await execution.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.True(cleaned);
        }
        finally
        {
            allowCleanup.TrySetResult();
        }
    }

    /// <summary>Normal hosting of Task to Promise can still await, and script errors will not be suppressed as user stops. </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AwaitedHostResult_PreservesScriptErrors(bool throwsScriptError)
    {
        var execution = ScriptExecution.ExecuteAsync(_ =>
        {
            var engine = CreateEngine();
            engine.AddHostObject("value", new Func<Task<int>>(() => Task.FromResult(42)));
            return engine;
        }, engine => engine.Evaluate(throwsScriptError
            ? "(async () => { await value(); throw new Error('脚本业务失败'); })()"
            : "(async () => { if (await value() !== 42) throw new Error('结果错误'); })()"), CancellationToken.None);
        if (throwsScriptError)
        {
            var exception = await Assert.ThrowsAnyAsync<ScriptEngineException>(() => execution.WaitAsync(TimeSpan.FromSeconds(15)));
            Assert.Contains("脚本业务失败", exception.Message);
        }
        else
            await execution.WaitAsync(TimeSpan.FromSeconds(15));
    }

    /// The top-level await of the <summary> module also uses the current round scheduler and independent cancellation exits. </summary>
    [Fact]
    public async Task ModuleTopLevelAwait_CanBeStopped()
    {
        using var cancellation = new CancellationTokenSource();
        var entered = Signal();
        var execution = ScriptExecution.ExecuteAsync(token =>
        {
            var engine = CreateEngine();
            engine.AddHostObject("route", new Func<Task>(async () =>
            {
                using var operation = ScriptHostOperations.Enter();
                entered.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }));
            return engine;
        }, engine => engine.Evaluate(new DocumentInfo("stop-test-module") { Category = ModuleCategory.Standard },
            "export const started = true; await route();"), cancellation.Token);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => execution.WaitAsync(TimeSpan.FromSeconds(15)));
        }
        finally
        {
            cancellation.Cancel();
        }
    }

    /// <summary>When the bridge callback cannot access the engine, it must notify the caller of the failure and cannot wait forever for a Promise that is no longer completed. </summary>
    [Fact]
    public async Task BrokenPromiseCallback_ReportsFailureInsteadOfHanging()
    {
        var entered = Signal();
        var evaluated = Signal();
        var release = Signal();
        V8ScriptEngine? currentEngine = null;
        var execution = ScriptExecution.ExecuteAsync(_ =>
        {
            currentEngine = CreateEngine();
            currentEngine.AddHostObject("route", new Func<Task>(async () =>
            {
                using var operation = ScriptHostOperations.Enter();
                entered.TrySetResult();
                await release.Task;
            }));
            return currentEngine;
        }, engine =>
        {
            var promise = engine.Evaluate("(async () => { await route(); })()");
            evaluated.TrySetResult();
            return promise;
        }, CancellationToken.None);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
            await evaluated.Task.WaitAsync(TimeSpan.FromSeconds(15));
            // Make a deterministic bridge failure using an engine held only by this test; Interrupt on an idle engine does not guarantee failure of the next callback.
            currentEngine!.Dispose();
            release.TrySetResult();
            var exception = await Assert.ThrowsAnyAsync<Exception>(() => execution.WaitAsync(TimeSpan.FromSeconds(15)));
            Assert.IsNotType<TimeoutException>(exception);
        }
        finally
        {
            release.TrySetResult();
        }
    }

    /// <summary>The shortcut key cancellation of one script cannot affect the host scope and engine of another script. </summary>
    [Fact]
    public async Task ConcurrentExecutions_CancellationIsIsolated()
    {
        using var firstCancellation = new CancellationTokenSource();
        var firstEntered = Signal();
        var secondEntered = Signal();
        var releaseSecond = Signal();
        var first = ScriptExecution.ExecuteAsync(token =>
        {
            var engine = CreateEngine();
            engine.AddHostObject("route", new Func<Task>(async () =>
            {
                using var operation = ScriptHostOperations.Enter();
                firstEntered.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }));
            return engine;
        }, engine => engine.Evaluate("(async () => { await route(); })()"), firstCancellation.Token);
        var second = ScriptExecution.ExecuteAsync(token =>
        {
            var engine = CreateEngine();
            engine.AddHostObject("route", new Func<Task>(async () =>
            {
                using var operation = ScriptHostOperations.Enter();
                secondEntered.TrySetResult();
                await releaseSecond.Task;
                token.ThrowIfCancellationRequested();
            }));
            return engine;
        }, engine => engine.Evaluate("(async () => { await route(); })()"), CancellationToken.None);
        try
        {
            await Task.WhenAll(firstEntered.Task, secondEntered.Task).WaitAsync(TimeSpan.FromSeconds(15));
            firstCancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(TimeSpan.FromSeconds(15)));
            Assert.False(second.IsCompleted);
            releaseSecond.TrySetResult();
            await second.WaitAsync(TimeSpan.FromSeconds(15));
        }
        finally
        {
            firstCancellation.Cancel();
            releaseSecond.TrySetResult();
        }
    }

    /// <summary>Promise callback exceptions generated by interrupts must be observed in this round and cannot trigger the application's global exception event after GC. </summary>
    [Fact]
    public async Task CancelledPromiseCallbacks_DoNotRaiseUnobservedScriptInterruptions()
    {
        var unobserved = new System.Collections.Concurrent.ConcurrentQueue<Exception>();
        void OnUnobserved(object? sender, UnobservedTaskExceptionEventArgs args)
        {
            foreach (var exception in args.Exception.Flatten().InnerExceptions)
                if (exception is ScriptInterruptedException)
                    unobserved.Enqueue(exception);
        }

        TaskScheduler.UnobservedTaskException += OnUnobserved;
        try
        {
            for (var i = 0; i < 8; i++)
                await ExecuteCancelledHostPromiseAsync();
            // The callback task has exited; force collection of short-lived objects of only the test process, verify that there are no interrupt exceptions masked by global filters.
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Assert.Empty(unobserved);
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= OnUnobserved;
        }
    }

    /// <summary>Create and completely end a short-lived engine that triggers Task/Promise cancellation and does not retain its objects to GC assertions. </summary>
    private static async Task ExecuteCancelledHostPromiseAsync()
    {
        using var cancellation = new CancellationTokenSource();
        var entered = Signal();
        var execution = ScriptExecution.ExecuteAsync(token =>
        {
            var engine = CreateEngine();
            engine.AddHostObject("route", new Func<Task>(async () =>
            {
                using var operation = ScriptHostOperations.Enter();
                entered.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }));
            return engine;
        }, engine => engine.Evaluate("(async () => { await route(); })()"), cancellation.Token);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => execution.WaitAsync(TimeSpan.FromSeconds(15)));
        }
        finally
        {
            cancellation.Cancel();
        }
    }

    /// <summary>Each test only creates production-flag compatible V8 and does not add real BetterGI host objects. </summary>
    private static V8ScriptEngine CreateEngine() => new(V8ScriptEngineFlags.UseCaseInsensitiveMemberBinding
        | V8ScriptEngineFlags.EnableTaskPromiseConversion);

    /// <summary>Create signals that are controllable and will not synchronize the subsequent steps of the test. </summary>
    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}

/// <summary>Global exception observation tests are not run in parallel with other tests to prevent object collection from other tests from being attributed to this round of scripts. </summary>
[CollectionDefinition("ScriptExecution", DisableParallelization = true)]
public sealed class ScriptExecutionCollection
{
}
