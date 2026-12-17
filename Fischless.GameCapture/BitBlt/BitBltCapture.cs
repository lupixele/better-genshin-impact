using System.Diagnostics;
using OpenCvSharp;
using Vanara.PInvoke;
using static System.Console;

namespace Fischless.GameCapture.BitBlt;

public class BitBltCapture : IGameCapture
{
    public bool IsCapturing { get; private set; }
    private readonly Stopwatch _sizeCheckTimer = new();
    private readonly ReaderWriterLockSlim _lockSlim = new();
    private volatile nint _hWnd; // Need to lock
    private BitBltSession? _session; // Need to lock
    private RECT? _captureRect;

    private volatile bool _lastCaptureFailed;

    public void Dispose()
    {
        Stop();
        GC.SuppressFinalize(this);
    }

    public GameCaptureFrame? Capture() => Capture(false);

    public void Start(nint hWnd, Dictionary<string, object>? settings = null)
    {
        // Under Win11, window optimization needs to be turned off to use BitBlt, which is handled by the caller before the game starts.
        _lockSlim.EnterWriteLock();
        try
        {
            _hWnd = hWnd;
            if (_hWnd == IntPtr.Zero)
            {
                return;
            }

            _session?.Dispose();
            _session = null;
            IsCapturing = true;
        }
        finally
        {
            _lockSlim.ExitWriteLock();
        }

        CheckSession();
    }


    /// <summary>
    /// Check the window size and update the screenshot size if it changes.
    /// </summary>
    private void CheckSession()
    {
        if (_lockSlim.WaitingWriteCount > 0 || !_lockSlim.TryEnterWriteLock(TimeSpan.FromSeconds(0.5)))
        {
            // There are only two situations where write locks are held: start and CheckSession. Either way will check & update the session.
            // So when there is a thread waiting for update, it will return directly
            return;
        }

        try
        {
            // Window state changes may cause session invalidation
            // If the last screenshot failed, reset the session to avoid continuous screenshot failures.
            if (_session is not null && (_session.Invalid || _lastCaptureFailed))
            {
                _session.Dispose();
                _session = null;
            }

            if (!User32.GetClientRect(_hWnd, out var clientRect) || clientRect == default)
            {
                //    Debug.Fail("Failed to get client rectangle");
                // The window cannot be obtained or is minimized
                _session?.Dispose();
                _session = null;
                _captureRect = null;
                return;
            }

            var width = clientRect.right - clientRect.left;
            var height = clientRect.bottom - clientRect.top;
            DwmApi.DwmGetWindowAttribute<RECT>(_hWnd, DwmApi.DWMWINDOWATTRIBUTE.DWMWA_EXTENDED_FRAME_BOUNDS, out var windowRect);
            var left = windowRect.Left;
            var top = windowRect.Top + windowRect.Height - clientRect.Height;
            var right = left + clientRect.Width;
            var bottom = top + clientRect.Height;
            _captureRect = new RECT(left, top, right, bottom);

            if (_session != null)
            {
                if (_session.Width == width && _session.Height == height)
                {
                    // Window size has not changed
                    return;
                }

                // The window size is changed, resources are released, and the session is re-created
                _session.Dispose();
            }

            _session = new BitBltSession(_hWnd, width, height);
        }
        catch (Exception e)
        {
            Error.WriteLine("[BitBlt]Failed to create session:{0}", e);
        }
        finally
        {
            _lockSlim.ExitWriteLock();
        }
    }

    /// <summary>
    /// The recursion is only tried once and the flag will be set. Just call it normally and set it to false.
    /// </summary>
    /// <param name="recursive">Recursion flag</param>
    /// <returns>Screenshot</returns>
    private GameCaptureFrame? Capture(bool recursive)
    {
        if (_hWnd == IntPtr.Zero)
        {
            return null;
        }

        if (!_sizeCheckTimer.IsRunning)
        {
            _sizeCheckTimer.Start();
        }

        // The window size will not be adjusted frequently, so just check it every once in a while.
        // If the screenshot failed last time, ignore the timer to avoid repeated screenshot failures.
        // The recursion flag also indicates that the last screenshot failed
        if (_lastCaptureFailed || recursive || _sizeCheckTimer.ElapsedMilliseconds > 1000)
        {
            _sizeCheckTimer.Reset();
            CheckSession();
        }

        try
        {
            _lockSlim.EnterReadLock();
            var mat = Capture0();
            var result = mat == null
                ? null
                : new GameCaptureFrame(mat, _captureRect);
            if (result is not null)
            {
                // Successful screenshot
                _lastCaptureFailed = false;
                return result;
            }
            else
            {
                if (_lastCaptureFailed) return result; // This is not the first failure, no more attempts will be made
                _lastCaptureFailed = true; // Set failure flag
                if (recursive) return result; // The recursion flag is set, indicating that this is not the first failure
            }
        }
        finally
        {
            if (_lockSlim.IsReadLockHeld)
            {
                _lockSlim.ExitReadLock();
            }
        }

        // If a screenshot exception occurs for the first time, it will jump here.
        // Retry the screenshot when an error occurs for the first time, and try to avoid screenshot failure (recursion)
        return Capture(true);
    }

    /// <summary>
    /// Implementation of screenshot function. It needs to be called after locking, and is generally only called by the Capture method.
    /// </summary>
    /// <returns></returns>
    private Mat? Capture0()
    {
        try
        {
            return _session?.GetImage();
        }
        catch (Exception e)
        {
            // In theory, there should be no exception here unless the window no longer exists or there is a bug.
            Error.WriteLine("[BitBlt]Failed to capture image {0}", e);
            return null;
        }
    }

    public void Stop()
    {
        _lockSlim.EnterWriteLock();
        try
        {
            _hWnd = IntPtr.Zero;
            _sizeCheckTimer.Stop();
            if (_session != null)
            {
                _session.Dispose();
                _session = null;
            }

            _captureRect = null;
        }
        finally
        {
            _lockSlim.ExitWriteLock();
        }

        IsCapturing = false;
    }
}
