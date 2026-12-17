using System;
using System.Threading;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Exception;

namespace BetterGenshinImpact.GameTask.Common;

/// <summary>
/// The synchronization waiting boundary of game tasks: Exit when canceled or the original running environment fails, to avoid restoring focus, pausing and long delays blocking the completion of tasks.
/// </summary>
public sealed class GameTaskWait
{
    /// <summary>
    /// Old calls without a cancellation token also need to check the runtime environment periodically, at most every 100 milliseconds.
    /// </summary>
    private const int CheckIntervalMilliseconds = 100;

    /// <summary>
    /// Check whether the running environment bound when this wait starts is still available and will not follow the newly bound environment.
    /// </summary>
    private readonly Func<bool> _isRuntimeAvailable;

    /// <summary>
    /// A local cancellation token for the current task, which does not hold or release its source.
    /// </summary>
    private readonly CancellationToken _cancellationToken;

    /// <summary>
    /// Use running environment checks and current round cancellation tokens to establish waiting boundaries without accessing the application host or real game resources.
    /// </summary>
    public GameTaskWait(Func<bool> isRuntimeAvailable, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(isRuntimeAvailable);
        _isRuntimeAvailable = isRuntimeAvailable;
        _cancellationToken = cancellationToken;
    }

    /// <summary>
    /// Stop conditions are checked before each wait or resume window, using the normal interrupt exceptions from the old task.
    /// </summary>
    public void ThrowIfStopped()
    {
        if (_cancellationToken.IsCancellationRequested)
            throw new NormalEndException("Cancel automatic tasks");
        if (!_isRuntimeAvailable())
            throw new NormalEndException("The game running environment has stopped");
    }

    /// <summary>
    /// Cut the synchronization delay into an interruptible short wait; the token cancellation can wake up immediately, and there will be no infinite wait for invalid environment without token entry.
    /// </summary>
    public void Sleep(int millisecondsTimeout)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(millisecondsTimeout, Timeout.Infinite);
        ThrowIfStopped();
        var remaining = millisecondsTimeout;
        while (remaining != 0)
        {
            var interval = remaining == Timeout.Infinite
                ? CheckIntervalMilliseconds
                : Math.Min(remaining, CheckIntervalMilliseconds);
            if (_cancellationToken.CanBeCanceled)
                _cancellationToken.WaitHandle.WaitOne(interval);
            else
                Thread.Sleep(interval);

            // When the environment has been unbound or the game process has exited, the old window is no longer used to restore focus or continue simulation input.
            ThrowIfStopped();
            if (remaining != Timeout.Infinite)
                remaining -= interval;
        }
    }
}
