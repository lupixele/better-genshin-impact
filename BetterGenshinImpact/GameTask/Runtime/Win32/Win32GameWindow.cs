using BetterGenshinImpact.Helpers;
using System;
using System.ComponentModel;
using System.Diagnostics;
using Vanara.PInvoke;

namespace BetterGenshinImpact.GameTask.Runtime.Win32;

/// <summary>
/// Native Win32 game window.
/// <para>
/// Must be created and released on the UI thread: WinEventHook needs to install the thread's message loop to deliver events, and the hook must also be released on the same thread.
/// </para>
/// </summary>
public class Win32GameWindow : IGameWindow
{
    private const uint EventSystemMoveSizeStart = 0x000A;
    private const uint EventSystemMoveSizeEnd = 0x000B;
    private const uint EventObjectLocationChange = 0x800B;

    /// <summary>
    /// WINEVENT_OUTOFCONTEXT: The event is delivered asynchronously through the message loop of the installation thread, and the callback will not re-enter synchronously in calls such as SetWindowPos.
    /// </summary>
    private const User32.WINEVENT OutOfContext = 0;

    private readonly Process _process;

    /// <summary>
    /// Hold the delegate reference to prevent the hook from calling back to the released function pointer after being recycled by GC
    /// </summary>
    private readonly User32.WinEventProc _winEventProc;

    private User32.HWINEVENTHOOK _hookMoveSize;
    private User32.HWINEVENTHOOK _hookLocation;
    private bool _disposed;

    public Win32GameWindow(nint hWnd)
    {
        if (hWnd == IntPtr.Zero)
        {
            throw new ArgumentException("Game window handle is empty", nameof(hWnd));
        }

        Handle = hWnd;
        _process = SystemControl.GetProcessByHandle(hWnd) ?? throw new ArgumentException("Failed to obtain game process through handle");
        ProcessId = _process.Id;
        ProcessName = _process.ProcessName;

        // Only subscribe to events of the process to which the window belongs: no longer receive system-wide LOCATIONCHANGE (cursor and caret movement will also trigger),
        // There is no need for SKIPOWNPROCESS / SKIPOWNTHREAD. When the window is in the same process as BetterGI (web version host), it can also be received.
        _winEventProc = OnWinEvent;
        _hookMoveSize = User32.SetWinEventHook(EventSystemMoveSizeStart, EventSystemMoveSizeEnd, default,
            _winEventProc, (uint)ProcessId, 0, OutOfContext);
        _hookLocation = User32.SetWinEventHook(EventObjectLocationChange, EventObjectLocationChange, default,
            _winEventProc, (uint)ProcessId, 0, OutOfContext);
    }

    public nint Handle { get; }

    public int ProcessId { get; }

    /// <summary>
    /// Game process name, used to determine the foreground, find and close the game by process
    /// </summary>
    public string ProcessName { get; }

    public virtual GameViewport Viewport => new(SystemControl.GetCaptureRect(Handle), DpiHelper.GetScale(Handle).Y);

    public virtual bool IsAlive
    {
        get
        {
            try
            {
                return !_process.HasExited;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
            catch (Win32Exception)
            {
                // If you do not have the right to query the exit status, it will be treated as alive to avoid accidentally stopping the screenshot.
                return true;
            }
        }
    }

    public bool IsForeground => (nint)User32.GetForegroundWindow() == Handle;

    public bool IsMinimized => User32.IsIconic(Handle);

    public virtual bool RequiresForeground => true;

    public virtual void Activate() => SystemControl.ActivateWindow(Handle);

    public event EventHandler? ViewportChanged;

    private void OnWinEvent(User32.HWINEVENTHOOK hWinEventHook, uint @event, HWND hwnd, int idObject, int idChild,
        uint dwEventThread, uint dwmsEventTime)
    {
        // idObject == 0 (OBJID_WINDOW): the window itself, excluding sub-objects such as the cursor and caret
        if (idObject != 0 || hwnd.DangerousGetHandle() != Handle)
        {
            return;
        }

        ViewportChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_hookMoveSize != default)
        {
            User32.UnhookWinEvent(_hookMoveSize);
            _hookMoveSize = default;
        }

        if (_hookLocation != default)
        {
            User32.UnhookWinEvent(_hookLocation);
            _hookLocation = default;
        }

        ViewportChanged = null;
        if (disposing)
        {
            _process.Dispose();
        }
    }
}
