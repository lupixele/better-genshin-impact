using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Recorder;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Model;
using BetterGenshinImpact.Service;
using Gma.System.MouseKeyHook;
using System;
using System.Diagnostics;
using System.Threading;
using System.Windows.Forms;
using Vanara.PInvoke;
using Timer = System.Timers.Timer;

// Wine platform adaptation
using BetterGenshinImpact.Platform.Wine;
namespace BetterGenshinImpact.Core.Monitor;

public partial class MouseKeyMonitor : IDisposable
{
    private bool _isSubscribed;
    private bool _disposed;

    /// <summary>
    ///     Configure root. Directly new from the page, no injection entry, temporary reading of the configuration root (see task-context-removal.md Section 5)
    /// </summary>
    private static AllConfig Config => ConfigService.Config!;

    /// <summary>
    ///     Long press F to change to F burst
    /// </summary>
    private readonly Timer _fTimer = new();

    private Keys _pickUpKey = Keys.F;

    private User32.VK _pickUpKeyCode = User32.VK.VK_F;

    //private readonly Random _random = new();

    /// <summary>
    ///     Long press the space to change the space burst
    /// </summary>
    private readonly Timer _spaceTimer = new();

    private Keys _releaseControlKey = Keys.Space;

    private User32.VK _releaseControlKeyCode = User32.VK.VK_SPACE;

    private DateTime _firstFKeyDownTime = DateTime.MaxValue;

    /// <summary>
    ///     DateTime.MaxValue means not pressed
    /// </summary>
    private DateTime _firstSpaceKeyDownTime = DateTime.MaxValue;

    private static IKeyboardMouseEvents? _globalHook;
    private static readonly object GlobalHookLock = new object();
    public static IKeyboardMouseEvents GlobalHook
    {
        get
        {
            if (_globalHook == null)
            {
                lock (GlobalHookLock)
                {
                    if (_globalHook == null)
                    {
                        _globalHook = Hook.GlobalEvents();
                    }
                }
            }
            return _globalHook;
        }
    }
    public MouseKeyMonitor()
    {
        _spaceTimer.Elapsed += OnSpaceTimerElapsed;
        _fTimer.Elapsed += OnFTimerElapsed;
    }

    public void Subscribe(nint gameHandle)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        // The keys are sent to the game window bound to the current running environment via InputHub.Background, and gameHandle is the same as it

        _pickUpKey = Config.KeyBindingsConfig.PickUpOrInteract.ToWinFormKeys();
        _pickUpKeyCode = Config.KeyBindingsConfig.PickUpOrInteract.ToVK();
        _releaseControlKey = Config.KeyBindingsConfig.Jump.ToWinFormKeys();
        _releaseControlKeyCode = Config.KeyBindingsConfig.Jump.ToVK();

        _firstSpaceKeyDownTime = DateTime.MaxValue;
        var si = Config.MacroConfig.SpaceFireInterval;
        _spaceTimer.Interval = si;

        var fi = Config.MacroConfig.FFireInterval;
        _fTimer.Interval = fi;

        // No keyboard and mouse monitoring is installed when the switch is disabled
        if (Config.DisableInputMonitor)
        {
            if (_isSubscribed) Unsubscribe();
            return;
        }

        if (_isSubscribed)
        {
            return;
        }

        // Note: for the application hook, use the Hook.AppEvents() instead
        if (!WinePlatformAddon.IsRunningOnWine)
        {
            GlobalHook.KeyDown += GlobalHookKeyDown;
            GlobalHook.KeyUp += GlobalHookKeyUp;
            GlobalHook.MouseDownExt += GlobalHookMouseDownExt;
            GlobalHook.MouseUpExt += GlobalHookMouseUpExt;
            GlobalHook.MouseMoveExt += GlobalHookMouseMoveExt;
            GlobalHook.MouseWheelExt += GlobalHookMouseWheelExt;
        }
        TrySubscribeWinePolling();
        //_globalHook.KeyPress += GlobalHookKeyPress;
        _isSubscribed = true;
    }

    private void OnSpaceTimerElapsed(object? sender, System.Timers.ElapsedEventArgs e)
    {
        InputHub.Background.Keyboard.KeyPress(_releaseControlKeyCode);
    }

    private void OnFTimerElapsed(object? sender, System.Timers.ElapsedEventArgs e)
    {
        InputHub.Background.Keyboard.KeyPress(_pickUpKeyCode);
    }

    private void GlobalHookKeyDown(object? sender, KeyEventArgs e)
    {
        // Debug.WriteLine("KeyDown: \t{0}", e.KeyCode);
        GlobalKeyMouseRecord.Instance.GlobalHookKeyDown(e, DateTime.UtcNow);

        // Directly new from the page, there is no injection entry, you can only get the GameRuntimeService in the hook callback;
        // Read Current (not cached) every time a key is pressed, and judge by the foreground process name when there is no running environment.
        if (SystemControl.IsGameForeground(App.GetService<GameRuntimeService>()?.Current?.Window))
        {
            ChatUiHotkeyGuard.PrimeFromChatKey(e.KeyCode);
        }

        // hotkey press event
        HotKeyDown(sender, e);

        if (e.KeyCode == _releaseControlKey)
        {
            if (_firstSpaceKeyDownTime == DateTime.MaxValue)
            {
                _firstSpaceKeyDownTime = DateTime.Now;
            }
            else
            {
                var timeSpan = DateTime.Now - _firstSpaceKeyDownTime;
                if (timeSpan.TotalMilliseconds > 300 && Config.MacroConfig.SpacePressHoldToContinuationEnabled)
                    if (!_spaceTimer.Enabled)
                        _spaceTimer.Start();
            }
        }
        else if (e.KeyCode == _pickUpKey)
        {
            if (_firstFKeyDownTime == DateTime.MaxValue)
            {
                _firstFKeyDownTime = DateTime.Now;
            }
            else
            {
                var timeSpan = DateTime.Now - _firstFKeyDownTime;
                if (timeSpan.TotalMilliseconds > 200 && Config.MacroConfig.FPressHoldToContinuationEnabled)
                    if (!_fTimer.Enabled)
                        _fTimer.Start();
            }
        }
    }

    private void GlobalHookKeyUp(object? sender, KeyEventArgs e)
    {
        // Debug.WriteLine("KeyUp: \t{0}", e.KeyCode);
        GlobalKeyMouseRecord.Instance.GlobalHookKeyUp(e, DateTime.UtcNow);

        // hotkey release event
        HotKeyUp(sender, e);

        if (e.KeyCode == _releaseControlKey)
        {
            if (_firstSpaceKeyDownTime != DateTime.MaxValue)
            {
                var timeSpan = DateTime.Now - _firstSpaceKeyDownTime;
                Debug.WriteLine($"Space press time: {timeSpan.TotalMilliseconds}ms");
                _firstSpaceKeyDownTime = DateTime.MaxValue;
                _spaceTimer.Stop();
            }
        }
        else if (e.KeyCode == _pickUpKey)
        {
            if (_firstFKeyDownTime != DateTime.MaxValue)
            {
                var timeSpan = DateTime.Now - _firstFKeyDownTime;
                Debug.WriteLine($"F press time: {timeSpan.TotalMilliseconds}ms");
                _firstFKeyDownTime = DateTime.MaxValue;
                _fTimer.Stop();
            }
        }
    }

    private void HotKeyDown(object? sender, KeyEventArgs e)
    {
        if (KeyboardHook.AllKeyboardHooks.TryGetValue(e.KeyCode, out var hook)) hook.KeyDown(sender, e);
    }

    private void HotKeyUp(object? sender, KeyEventArgs e)
    {
        if (KeyboardHook.AllKeyboardHooks.TryGetValue(e.KeyCode, out var hook)) hook.KeyUp(sender, e);
    }

    //private void GlobalHookKeyPress(object? sender, KeyPressEventArgs e)
    //{
    //    Debug.WriteLine("KeyPress: \t{0}", e.KeyChar);
    //}

    private void GlobalHookMouseDownExt(object? sender, MouseEventExtArgs e)
    {
        // Debug.WriteLine("MouseDown: {0}; \t Location: {1};\t System Timestamp: {2}", e.Button, e.Location, e.Timestamp);
        GlobalKeyMouseRecord.Instance.GlobalHookMouseDown(e, DateTime.UtcNow);

        if (e.Button != MouseButtons.Left)
            if (MouseHook.AllMouseHooks.TryGetValue(e.Button, out var hook))
                hook.MouseDown(sender, e);
    }

    private void GlobalHookMouseUpExt(object? sender, MouseEventExtArgs e)
    {
        // Debug.WriteLine("MouseUp: {0}; \t Location: {1};\t System Timestamp: {2}", e.Button, e.Location, e.Timestamp);
        GlobalKeyMouseRecord.Instance.GlobalHookMouseUp(e, DateTime.UtcNow);

        if (e.Button != MouseButtons.Left)
            if (MouseHook.AllMouseHooks.TryGetValue(e.Button, out var hook))
                hook.MouseUp(sender, e);
    }

    private void GlobalHookMouseMoveExt(object? sender, MouseEventExtArgs e)
    {
        // Debug.WriteLine("MouseMove: {0}; \t Location: {1};\t System Timestamp: {2}", e.Button, e.Location, e.Timestamp);
        GlobalKeyMouseRecord.Instance.GlobalHookMouseMoveTo(e, DateTime.UtcNow);    
    }
    
    private void GlobalHookMouseWheelExt(object? sender, MouseEventExtArgs e)
    {
        // Debug.WriteLine("MouseMove: {0}; \t Location: {1};\t Delta: {2};\t System Timestamp: {3}", e.Button, e.Location, e.Delta, e.Timestamp);
        GlobalKeyMouseRecord.Instance.GlobalHookMouseWheel(e, DateTime.UtcNow);
    }

    public void Unsubscribe()
    {
        _spaceTimer.Stop();
        _fTimer.Stop();
        _firstSpaceKeyDownTime = DateTime.MaxValue;
        _firstFKeyDownTime = DateTime.MaxValue;

        if (!_isSubscribed)
        {
            return;
        }

        if (_globalHook != null && !WinePlatformAddon.IsRunningOnWine)
        {
            _globalHook.KeyDown -= GlobalHookKeyDown;
            _globalHook.KeyUp -= GlobalHookKeyUp;
            _globalHook.MouseDownExt -= GlobalHookMouseDownExt;
            _globalHook.MouseUpExt -= GlobalHookMouseUpExt;
            _globalHook.MouseMoveExt -= GlobalHookMouseMoveExt;
            _globalHook.MouseWheelExt -= GlobalHookMouseWheelExt;
            //_globalHook.KeyPress -= GlobalHookKeyPress;
            _globalHook.Dispose();
            _globalHook = null;
        }
        if (WinePlatformAddon.IsRunningOnWine){
          DisposeWineAddon();
        }
        _isSubscribed = false;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Unsubscribe();
        _disposed = true;
        _spaceTimer.Elapsed -= OnSpaceTimerElapsed;
        _fTimer.Elapsed -= OnFTimerElapsed;
        _spaceTimer.Dispose();
        _fTimer.Dispose();
        GC.SuppressFinalize(this);
    }
}
