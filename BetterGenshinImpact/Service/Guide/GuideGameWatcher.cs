using System;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.Runtime;
using Vanara.PInvoke;

namespace BetterGenshinImpact.Service.Guide;

/// <summary>
/// Monitor the foreground, minimization and position changes of the game window, allowing the small window to automatically show, hide and follow (see section 5.4 of the design document).
/// Use system event hooks and do not rely on the scheduler Tick; it must be mounted and released on the interface thread, and events are also triggered on the interface thread.
/// </summary>
public sealed class GuideGameWatcher : IDisposable
{
    /// <summary>
    /// Front window changes
    /// </summary>
    private const uint EventSystemForeground = 0x0003;

    /// <summary>
    /// The window starts to minimize
    /// </summary>
    private const uint EventSystemMinimizeStart = 0x0016;

    /// <summary>
    /// Window ends minimized
    /// </summary>
    private const uint EventSystemMinimizeEnd = 0x0017;

    /// <summary>
    /// Events are delivered asynchronously via the message loop of the installation thread
    /// </summary>
    private const User32.WINEVENT OutOfContext = 0;

    /// <summary>
    /// Hold the delegate reference to prevent the hook from calling back to the released function pointer after being recycled
    /// </summary>
    private readonly User32.WinEventProc _winEventProc;

    /// <summary>
    /// Foreground change hook (all processes)
    /// </summary>
    private User32.HWINEVENTHOOK _foregroundHook;

    /// <summary>
    /// Minimize the hook (only watch the game process)
    /// </summary>
    private User32.HWINEVENTHOOK _minimizeHook;

    /// <summary>
    /// The currently attached game window
    /// </summary>
    private IGameWindow? _window;

    /// <summary>
    /// Whether the most recent foreground window outside of BetterGI was a game.
    /// When a small window enters interactive mode or accidentally gains focus, it will be used to determine whether to return focus to the game after the end.
    /// </summary>
    public bool LastExternalForegroundWasGame { get; private set; }

    public GuideGameWatcher()
    {
        _winEventProc = OnWinEvent;
    }

    /// <summary>
    /// Whether the game window has been mounted
    /// </summary>
    public bool IsAttached => _window is not null;

    /// <summary>
    /// Game window handle, 0 when not mounted
    /// </summary>
    public nint GameHandle => _window?.Handle ?? 0;

    /// <summary>
    /// Is the game in the foreground?
    /// </summary>
    public bool IsGameForeground => _window is { } window && window.IsForeground;

    /// <summary>
    /// Is the game minimized?
    /// </summary>
    public bool IsGameMinimized => _window is { } window && window.IsMinimized;

    /// <summary>
    /// Game screen area (physical pixels), returns false when not mounted or cannot be obtained
    /// </summary>
    public bool TryGetGameRect(out RECT rect)
    {
        rect = default;
        if (_window is not { } window || !User32.IsWindow(window.Handle))
        {
            return false;
        }

        rect = SystemControl.GetCaptureRect(window.Handle);
        return rect.Width > 0 && rect.Height > 0;
    }

    /// <summary>
    /// Foreground window or game minimized state changes
    /// </summary>
    public event EventHandler? StateChanged;

    /// <summary>
    /// Game window moves or zooms
    /// </summary>
    public event EventHandler? GameMoved;

    /// <summary>
    /// Mount the game window. Called in the interface thread
    /// </summary>
    public void Attach(IGameWindow window)
    {
        Detach();
        _window = window;
        LastExternalForegroundWasGame = window.IsForeground;
        window.ViewportChanged += OnViewportChanged;
        _foregroundHook = User32.SetWinEventHook(EventSystemForeground, EventSystemForeground, default,
            _winEventProc, 0, 0, OutOfContext);
        _minimizeHook = User32.SetWinEventHook(EventSystemMinimizeStart, EventSystemMinimizeEnd, default,
            _winEventProc, (uint)window.ProcessId, 0, OutOfContext);
    }

    /// <summary>
    /// Unhook. Called in the interface thread, repeated calls have no side effects
    /// </summary>
    public void Detach()
    {
        if (_window is { } window)
        {
            window.ViewportChanged -= OnViewportChanged;
            _window = null;
        }

        if (_foregroundHook != default)
        {
            User32.UnhookWinEvent(_foregroundHook);
            _foregroundHook = default;
        }

        if (_minimizeHook != default)
        {
            User32.UnhookWinEvent(_minimizeHook);
            _minimizeHook = default;
        }
    }

    /// <summary>
    /// Whether the foreground window belongs to BetterGI itself (main window, small window in interactive mode, etc.)
    /// </summary>
    public static bool IsForegroundOwnedByBetterGi()
    {
        var foreground = User32.GetForegroundWindow();
        if (foreground.IsNull)
        {
            return false;
        }

        _ = User32.GetWindowThreadProcessId(foreground, out var pid);
        return pid == (uint)Environment.ProcessId;
    }

    /// <summary>
    /// Return focus to the game window. Do not process when the game has been minimized or the window no longer exists, to avoid forcibly popping up the minimized game.
    /// </summary>
    public void FocusGame()
    {
        var handle = GameHandle;
        if (handle == 0 || !User32.IsWindow(handle) || User32.IsIconic(handle))
        {
            return;
        }

        _ = User32.SetForegroundWindow(handle);
        _ = User32.BringWindowToTop(handle);
    }

    /// <summary>
    /// Whether the two windows are on the same monitor
    /// </summary>
    public static bool IsOnSameMonitor(nint first, nint second)
    {
        if (first == 0 || second == 0)
        {
            return true;
        }

        var a = User32.MonitorFromWindow(first, User32.MonitorFlags.MONITOR_DEFAULTTONEAREST);
        var b = User32.MonitorFromWindow(second, User32.MonitorFlags.MONITOR_DEFAULTTONEAREST);
        return a == b;
    }

    /// <summary>
    /// System event callback: only care about the events of the window itself
    /// </summary>
    private void OnWinEvent(User32.HWINEVENTHOOK hWinEventHook, uint @event, HWND hwnd, int idObject, int idChild,
        uint dwEventThread, uint dwmsEventTime)
    {
        if (idObject != 0 || _window is null)
        {
            return;
        }

        if (@event is EventSystemMinimizeStart or EventSystemMinimizeEnd
            && hwnd.DangerousGetHandle() != _window.Handle)
        {
            return;
        }

        if (@event == EventSystemForeground && !hwnd.IsNull)
        {
            _ = User32.GetWindowThreadProcessId(hwnd, out var pid);
            if (pid != (uint)Environment.ProcessId)
            {
                LastExternalForegroundWasGame = hwnd.DangerousGetHandle() == _window.Handle || pid == (uint)_window.ProcessId;
            }
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Game window moves or zooms
    /// </summary>
    private void OnViewportChanged(object? sender, EventArgs e)
    {
        GameMoved?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Detach();
    }
}
