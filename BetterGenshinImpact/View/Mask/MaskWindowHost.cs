using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Mask;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.Service.Interface;
using Microsoft.Extensions.Logging;
using Vanara.PInvoke;

namespace BetterGenshinImpact.View.Mask;

/// <summary>
/// Mask window host. The strategies of revealing, hiding, and following are all concentrated here:
/// The caller only reports the fact of the game window. The host calculates the expected state on the calling thread, and only merges and delivers the changes to the UI thread application.
/// </summary>
public sealed class MaskWindowHost : IMaskWindowHost
{
    private readonly Func<MaskWindow> _windowFactory;
    private readonly MaskWindowConfig _config;
    private readonly ILogger<MaskWindowHost> _logger;
    private readonly UiCoalescer _applyCoalescer;
    private readonly object _lock = new();

    // Desired state, protected by _lock
    private bool _attached;
    private bool _desiredVisible;
    private RECT _desiredBounds;
    private bool _bringToTopPending;
    private bool _lastGameActive;
    private GameWindowState? _lastReport;

    // The following fields are only accessible on the UI thread
    private MaskWindow? _window;

    private MaskWindowState _state;

    public MaskWindowHost(Func<MaskWindow> windowFactory, IConfigService configService, ILogger<MaskWindowHost> logger)
    {
        _windowFactory = windowFactory;
        _logger = logger;
        _config = configService.Get().MaskWindowConfig;
        _config.PropertyChanged += OnMaskWindowConfigChanged;
        _applyCoalescer = new UiCoalescer(Apply, priority: DispatcherPriority.Normal);
    }

    public MaskWindowState State
    {
        get
        {
            lock (_lock)
            {
                return _state;
            }
        }
    }

    public event EventHandler<MaskWindowState>? StateChanged;

    public void Attach(nint gameHandle)
    {
        lock (_lock)
        {
            _attached = true;
            _lastReport = null;
            _lastGameActive = true;
            _desiredVisible = true;
            _desiredBounds = SystemControl.GetCaptureRect(gameHandle);
            _bringToTopPending = true;
        }

        RunOnUiThread(Apply);
    }

    public void Detach()
    {
        lock (_lock)
        {
            _attached = false;
            _lastReport = null;
            _desiredVisible = false;
            _bringToTopPending = false;
        }

        RunOnUiThread(Apply);
    }

    public void Close()
    {
        Detach();
        RunOnUiThread(() =>
        {
            var window = _window;
            _window = null;
            window?.Close();
        });
    }

    /// <summary>
    /// The caller of life cycle operations (Attach/Detach/Close) needs to wait for completion, and switches synchronously when not in the UI thread
    /// </summary>
    private static void RunOnUiThread(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.CheckAccess())
        {
            action();
            return;
        }

        if (!dispatcher.HasShutdownStarted)
        {
            dispatcher.Invoke(action);
        }
    }

    public void ReportGameWindow(GameWindowState state)
    {
        bool changed;
        lock (_lock)
        {
            if (!_attached)
            {
                return;
            }

            _lastReport = state;
            changed = EvaluateLocked(state);
        }

        if (changed)
        {
            _applyCoalescer.Request();
        }
    }

    private void OnMaskWindowConfigChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MaskWindowConfig.OverlayLayoutEditEnabled))
        {
            Reevaluate();
        }
    }

    /// <summary>
    /// When the strategy input (layout editing mode) changes, the latest report is used to recalculate
    /// </summary>
    private void Reevaluate()
    {
        bool changed;
        lock (_lock)
        {
            if (!_attached)
            {
                return;
            }

            if (_lastReport is { } report)
            {
                changed = EvaluateLocked(report);
            }
            else
            {
                var forced = IsForcedVisibleLocked();
                changed = forced && !_desiredVisible;
                _desiredVisible |= forced;
            }
        }

        if (changed)
        {
            _applyCoalescer.Request();
        }
    }

    private bool IsForcedVisibleLocked()
    {
        return _config.OverlayLayoutEditEnabled;
    }

    /// <summary>
    /// Judge according to priority from high to low, and stop when one is hit. Return null to leave unchanged
    /// </summary>
    private bool? DecideVisibleLocked(GameWindowState state)
    {
        if (IsForcedVisibleLocked())
        {
            return true;
        }

        if (!state.IsCapturing)
        {
            return false;
        }

        if (state.IsMinimized)
        {
            // Hide the mask when minimizing to prevent the log from remaining on the desktop after the game enters the background.
            return false;
        }

        if (state.IsActive)
        {
            return true;
        }

        // The mask is retained when the foreground belongs to BetterGI itself or the game process; another BetterGI instance is hidden when it is in the foreground to prevent multiple top masks from stacking together.
        if (state.IsForegroundOwnedByBetterGiOrGame)
        {
            return null;
        }

        return false;
    }

    private bool EvaluateLocked(GameWindowState state)
    {
        var changed = false;
        if (DecideVisibleLocked(state) is { } visible && visible != _desiredVisible)
        {
            _desiredVisible = visible;
            changed = true;
        }

        // The game will be pinned to the top once when it returns to the foreground from the background.
        if (state.IsActive && !_lastGameActive && _desiredVisible)
        {
            _bringToTopPending = true;
            changed = true;
        }

        // Minimizing is also considered out of focus, ensuring that the mask is reset when returning to the foreground.
        _lastGameActive = state.IsActive && !state.IsMinimized;

        if (state.Bounds.Width > 0 && state.Bounds.Height > 0 && state.Bounds != _desiredBounds)
        {
            _desiredBounds = state.Bounds;
            changed = true;
        }

        return changed;
    }

    /// <summary>
    /// UI thread: apply the desired state to the window
    /// </summary>
    private void Apply()
    {
        bool visible;
        bool bringToTop;
        RECT bounds;
        lock (_lock)
        {
            visible = _attached && _desiredVisible;
            bringToTop = _bringToTopPending;
            bounds = _desiredBounds;
            _bringToTopPending = false;
        }

        try
        {
            if (visible)
            {
                var window = EnsureWindow();
                var handle = new WindowInteropHelper(window).EnsureHandle();
                bringToTop |= AlignBounds(handle, bounds);

                if (!window.IsVisible)
                {
                    window.Show();
                    // The first display completes the WPF layout and checks again for the actual rectangle.
                    bringToTop |= AlignBounds(handle, bounds);
                }

                if (bringToTop)
                {
                    User32.BringWindowToTop(handle);
                }
            }
            else if (_window is { IsVisible: true } window)
            {
                window.Hide();
            }
        }
        catch (Exception e) when (e is InvalidOperationException or TaskCanceledException)
        {
            // The window may have been closed during program exit
            _logger.LogDebug(e, "Apply mask window state failed");
        }

        PublishState();
    }

    private MaskWindow EnsureWindow()
    {
        if (_window != null)
        {
            return _window;
        }

        var window = _windowFactory();
        window.DpiChanged += OnWindowDpiChanged;
        window.Closed += (_, _) =>
        {
            window.DpiChanged -= OnWindowDpiChanged;
            if (ReferenceEquals(_window, window))
            {
                _window = null;
                PublishState();
            }
        };
        _window = window;
        return window;
    }

    private void OnWindowDpiChanged(object sender, DpiChangedEventArgs e)
    {
        // WPF will also apply the rectangle suggested by the DPI message and wait until this message is processed before aligning the game.
        _applyCoalescer.Request();
    }

    private bool AlignBounds(HWND handle, RECT bounds)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0
            || (User32.GetWindowRect(handle, out var actualBounds) && actualBounds == bounds))
        {
            return false;
        }

        // When there is an actual parent window, the position of SetWindowPos is relative to the client area of ​​the parent window.
        var origin = new POINT(bounds.Left, bounds.Top);
        var parent = User32.GetAncestor(handle, User32.GetAncestorFlag.GA_PARENT);
        if (parent != HWND.NULL && parent != User32.GetDesktopWindow() && !User32.ScreenToClient(parent, ref origin))
        {
            return false;
        }

        var flags = User32.SetWindowPosFlags.SWP_NOZORDER | User32.SetWindowPosFlags.SWP_NOACTIVATE;
        if (User32.SetWindowPos(handle, HWND.NULL, origin.X, origin.Y, bounds.Width, bounds.Height, flags))
        {
            return true;
        }

        _logger.LogDebug("Mask window positioning failed, Win32 error code {Error}", Marshal.GetLastWin32Error());
        return false;
    }

    private void PublishState()
    {
        var window = _window;
        var state = window == null
            ? new MaskWindowState(false, default)
            : new MaskWindowState(window.IsVisible, new Rect(window.Left, window.Top, window.Width, window.Height));

        lock (_lock)
        {
            if (state == _state)
            {
                return;
            }

            _state = state;
        }

        StateChanged?.Invoke(this, state);
    }

}
