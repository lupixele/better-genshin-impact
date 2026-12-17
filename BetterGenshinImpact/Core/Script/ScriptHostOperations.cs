using System;
using System.Threading;
using System.Threading.Tasks;

namespace BetterGenshinImpact.Core.Script;

/// <summary>
/// Record the host operation initiated by JS once. The script waits for its finally cleanup before exiting. It does not depend on whether the JS Promise can still be completed.
/// </summary>
public sealed class ScriptHostOperations : IDisposable
{
    /// <summary>The current script scope flows with the host asynchronous call chain and does not affect other scripts or independent tasks. </summary>
    private static readonly AsyncLocal<ScriptHostOperations?> Current = new();

    /// <summary>The cancellation source is exclusive to this script. When the script returns early, it will also cancel the unfinished host operation. </summary>
    private readonly CancellationTokenSource _cancellation;

    /// <summary>Cache the token so that late calls do not need to access the already released cancellation source. </summary>
    private readonly CancellationToken _token;

    /// <summary>Protect host operation count and shutdown status. </summary>
    private readonly object _gate = new();

    /// <summary>The number of host operations that have not yet exited, including nested calls. </summary>
    private int _operationCount;

    /// <summary>Reject the new host operation after closing to prevent the script from continuing to start the route when stopped. </summary>
    private bool _stopping;

    /// <summary>Wait for all host operations to release its registration when closed. </summary>
    private readonly TaskCompletionSource _drained = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The cancellation token passed to all host capabilities of this round of scripts. </summary>
    public CancellationToken Token => _token;

    /// <summary>Establish independent host cancellation and cleanup boundaries for this round of scripts. </summary>
    internal ScriptHostOperations(CancellationToken ct)
    {
        _cancellation = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _token = _cancellation.Token;
    }

    /// <summary>Establish a local asynchronous context at the V8 entry, and restore the original caller context after the host returns. </summary>
    internal IDisposable Activate()
    {
        var previous = Current.Value;
        Current.Value = this;
        return new ContextRegistration(previous);
    }

    /// <summary>
    /// Register the current host method; non-JS calls without scope do not change the original behavior, and canceled script calls are explicitly interrupted.
    /// </summary>
    public static IDisposable? Enter()
    {
        var scope = Current.Value;
        if (scope is null)
            return null;
        lock (scope._gate)
        {
            scope._token.ThrowIfCancellationRequested();
            if (scope._stopping)
                throw new OperationCanceledException("JS script has stopped.", scope._token);
            scope._operationCount++;
        }
        return new OperationRegistration(scope);
    }

    /// <summary>Stop receiving new calls, cancel existing operations, and wait until they actually exit before allowing game ownership to be released. </summary>
    internal async Task StopAndDrainAsync()
    {
        lock (_gate)
        {
            _stopping = true;
            if (_operationCount == 0)
                _drained.TrySetResult();
        }
        try
        {
            await _cancellation.CancelAsync().ConfigureAwait(false);
        }
        finally
        {
            // Cleanup cannot reuse canceled business tokens, otherwise it will be released early before the route finally ends.
            await _drained.Task.ConfigureAwait(false);
        }
    }

    /// <summary>Return the host registration once and complete the shutdown wait after the last operation exits. </summary>
    private void Leave()
    {
        lock (_gate)
        {
            _operationCount--;
            if (_stopping && _operationCount == 0)
                _drained.TrySetResult();
        }
    }

    /// <summary>The cancellation source of this round is released after all host operations are cleaned up. </summary>
    public void Dispose() => _cancellation.Dispose();

    /// <summary>Registration of a single host operation, repeated releases will not destroy the count. </summary>
    private sealed class OperationRegistration(ScriptHostOperations owner) : IDisposable
    {
        /// <summary>The host operation scope that still needs to be returned will be atomically cleared when released. </summary>
        private ScriptHostOperations? _owner = owner;

        /// <summary>The registration is returned when the host method exits. </summary>
        public void Dispose() => Interlocked.Exchange(ref _owner, null)?.Leave();
    }

    /// <summary>Only restores the asynchronous context of the current entry, and does not change the context that has flowed into the host operation. </summary>
    private sealed class ContextRegistration(ScriptHostOperations? previous) : IDisposable
    {
        /// <summary>The outer context before entering the script. </summary>
        private readonly ScriptHostOperations? _previous = previous;

        /// <summary>Restore the caller's script context. </summary>
        public void Dispose() => Current.Value = _previous;
    }
}
