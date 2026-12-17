using Microsoft.Win32.SafeHandles;
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace BetterGenshinImpact.GameTask.KeyMacro;

/// <summary>
/// High-precision, immediately interruptible waiting.
/// The project does not call timeBeginPeriod, and the accuracy of Thread.Sleep is affected by the system timer (default is about 15.6 ms).
/// Here, a high-precision waitable timer is used (supported from Windows 10 1803), and returns to WaitHandle.WaitOne when it is not supported.
/// </summary>
internal static class PreciseDelay
{
    /// <summary>
    /// The maximum waiting time for each period. Check the stop condition between segments to ensure that it can be stopped in time after releasing the hotkey or switching out of the game.
    /// </summary>
    private const double SliceMilliseconds = 50;

    /// <summary>
    /// High precision flag for CreateWaitableTimerExW
    /// </summary>
    private const uint CreateWaitableTimerHighResolution = 0x00000002;

    /// <summary>
    /// Full access to timers
    /// </summary>
    private const uint TimerAllAccess = 0x1F0003;

    /// <summary>
    /// The timer for current thread reuse. Call <see cref="ReleaseThreadTimer"/> to close before the execution thread ends.
    /// </summary>
    [ThreadStatic]
    private static TimerWaitHandle? _timer;

    /// <summary>
    /// Whether the current thread creation timer has failed and will not be retried after failure.
    /// </summary>
    [ThreadStatic]
    private static bool _timerUnavailable;

    /// <summary>
    /// Wait for specified number of milliseconds
    /// </summary>
    /// <param name="milliseconds">Waiting time, if less than or equal to 0, only check the stop condition once</param>
    /// <param name="ct">Cancel token, return immediately when canceling </param>
    /// <param name="shouldContinue">Stop condition, end the wait immediately when false is returned </param>
    /// <returns> Returns true when waiting for complete completion; returns false when canceled or the stop condition is not met</returns>
    public static bool Wait(int milliseconds, CancellationToken ct, Func<bool> shouldContinue)
    {
        var deadline = Stopwatch.GetTimestamp() + (long)(milliseconds * (double)Stopwatch.Frequency / 1000);
        while (true)
        {
            if (ct.IsCancellationRequested || !shouldContinue())
            {
                return false;
            }

            // Use the deadline to calculate the remaining time, and wait in stages without accumulating errors.
            var remaining = (deadline - Stopwatch.GetTimestamp()) * 1000.0 / Stopwatch.Frequency;
            if (remaining <= 0)
            {
                return true;
            }

            if (!WaitSlice(Math.Min(remaining, SliceMilliseconds), ct))
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Close the timer for the current thread
    /// </summary>
    public static void ReleaseThreadTimer()
    {
        _timer?.Dispose();
        _timer = null;
    }

    /// <summary>
    /// Wait for a period of time and return false if canceled
    /// </summary>
    private static bool WaitSlice(double milliseconds, CancellationToken ct)
    {
        var timer = GetTimer();
        if (timer != null)
        {
            // Measured in 100 nanoseconds, negative numbers indicate relative time
            var dueTime = -Math.Max(1L, (long)(milliseconds * 10_000));
            if (SetWaitableTimer(timer.SafeWaitHandle, ref dueTime, 0, IntPtr.Zero, IntPtr.Zero, false))
            {
                return WaitHandle.WaitAny([timer, ct.WaitHandle]) == 0;
            }
        }

        return !ct.WaitHandle.WaitOne(TimeSpan.FromMilliseconds(milliseconds));
    }

    /// <summary>
    /// Get the high-precision timer of the current thread, return null if not supported
    /// </summary>
    private static TimerWaitHandle? GetTimer()
    {
        if (_timer != null || _timerUnavailable)
        {
            return _timer;
        }

        var handle = CreateWaitableTimerExW(IntPtr.Zero, null, CreateWaitableTimerHighResolution, TimerAllAccess);
        if (handle.IsInvalid)
        {
            handle.Dispose();
            _timerUnavailable = true;
            return null;
        }

        _timer = new TimerWaitHandle(handle);
        return _timer;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeWaitHandle CreateWaitableTimerExW(IntPtr lpTimerAttributes, string? lpTimerName, uint dwFlags,
        uint dwDesiredAccess);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWaitableTimer(SafeWaitHandle hTimer, ref long pDueTime, int lPeriod, IntPtr pfnCompletionRoutine,
        IntPtr lpArgToCompletionRoutine, [MarshalAs(UnmanagedType.Bool)] bool fResume);

    /// <summary>
    /// Wraps a timer handle for ease of use with cancellation token WaitAny
    /// </summary>
    private sealed class TimerWaitHandle : WaitHandle
    {
        /// <summary>
        /// Take over timer handle
        /// </summary>
        public TimerWaitHandle(SafeWaitHandle handle)
        {
            SafeWaitHandle = handle;
        }
    }
}
