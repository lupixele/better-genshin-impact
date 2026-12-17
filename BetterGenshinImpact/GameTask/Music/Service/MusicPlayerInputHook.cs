using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace BetterGenshinImpact.GameTask.Music.Service;

/// <summary>
/// Keyboard input capture for guided follow-through.
///
/// Why can’t we reuse <see cref="BetterGenshinImpact.Model.KeyboardHook"/>:
/// It is a dictionary (AllKeyboardHooks) for "each key can only register one instance" for hot keys.
/// As long as one of the 21 keys is already occupied by a hotkey, the registration will conflict.
/// Moreover, it will check ChatUiHotkeyGuard and only care about BindKey. It cannot be used to monitor the entire key.
///
/// This class uses the WH_KEYBOARD_LL global low-level keyboard hook:
/// - Pure bystander: never write DLL in callback, never return 1, never swallow or rewrite the player's keys,
///   Therefore, it will not interfere with game input and BetterGI’s own simulated buttons (PostMessage/SendInput);
/// - Ignore injection events (LLKHF_INJECTED) to prevent BetterGI from being misjudged as player keys when playing automatically;
/// - Trigger only once on the pressed edge (maintain the pressed set yourself and block the system from automatically repeating).
///
/// Declare the hook's P/Invoke yourself (instead of using Vanara's SetWindowsHookEx),
/// This is to make the callback delegate type clearly visible in this project and avoid relying on the delegate name of a third-party library.
/// </summary>
public sealed class MusicPlayerInputHook : IDisposable
{
    private const int WhKeyboardLl = 13;
    private const int WmKeyDown = 0x0100;
    private const int WmKeyUp = 0x0101;
    private const int WmSysKeyDown = 0x0104;
    private const int WmSysKeyUp = 0x0105;
    private const uint LlkhfInjected = 0x00000010;

    private delegate nint LowLevelKeyboardProc(int nCode, nint wParam, nint lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, nint hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(nint hhk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint CallNextHookEx(nint hhk, int nCode, nint wParam, nint lParam);

    private readonly LowLevelKeyboardProc _proc;
    private readonly object _sync = new();
    private readonly HashSet<Keys> _pressed = [];

    private nint _hook;
    private bool _disposed;

    /// <summary>The player pressed a key (auto-repeat and injected events have been filtered out) </summary>
    public event Action<Keys>? KeyPressed;

    /// <summary>The player released a key</summary>
    public event Action<Keys>? KeyReleased;

    /// <summary>Whether the hook has been installed successfully</summary>
    public bool IsRunning => _hook != 0;

    public MusicPlayerInputHook()
    {
        _proc = HookCallback;
    }

    /// <summary>
    /// Install the hook. It must be called on a thread with a message loop (the main thread in WPF).
    /// It is safe to call repeatedly.
    /// </summary>
    public bool Start()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(MusicPlayerInputHook));
        }

        lock (_sync)
        {
            if (_hook != 0)
            {
                return true;
            }

            _pressed.Clear();
            _hook = SetWindowsHookEx(WhKeyboardLl, _proc, nint.Zero, 0);
            return _hook != 0;
        }
    }

    /// <summary>
    /// Uninstall hook. Must be called on the same thread where the hook is installed.
    /// </summary>
    public void Stop()
    {
        lock (_sync)
        {
            if (_hook != 0)
            {
                _ = UnhookWindowsHookEx(_hook);
                _hook = 0;
            }

            _pressed.Clear();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Stop();
        _disposed = true;
    }

    private nint HookCallback(int nCode, nint wParam, nint lParam)
    {
        if (nCode < 0)
        {
            return CallNextHookEx(nint.Zero, nCode, wParam, lParam);
        }

        var message = (int)wParam;
        if (message is not (WmKeyDown or WmKeyUp or WmSysKeyDown or WmSysKeyUp))
        {
            return CallNextHookEx(nint.Zero, nCode, wParam, lParam);
        }

        // KBDLLHOOKSTRUCT: vkCode(0) scanCode(4) flags(8) time(12) dwExtraInfo(16)
        var vkCode = Marshal.ReadInt32(lParam);
        if (vkCode <= 0)
        {
            return CallNextHookEx(nint.Zero, nCode, wParam, lParam);
        }

        var flags = (uint)Marshal.ReadInt32(lParam, 8);
        if ((flags & LlkhfInjected) != 0)
        {
            return CallNextHookEx(nint.Zero, nCode, wParam, lParam);
        }

        var key = (Keys)vkCode;
        if (message is WmKeyDown or WmSysKeyDown)
        {
            var isFirstPress = false;
            lock (_sync)
            {
                isFirstPress = _pressed.Add(key);
            }

            if (isFirstPress)
            {
                RaiseSafely(KeyPressed, key);
            }
        }
        else
        {
            var wasPressed = false;
            lock (_sync)
            {
                wasPressed = _pressed.Remove(key);
            }

            if (wasPressed)
            {
                RaiseSafely(KeyReleased, key);
            }
        }

        // Always a bystander: Don’t swallow keys, ensuring that the input behavior of games and BetterGI remains completely unchanged.
        return CallNextHookEx(nint.Zero, nCode, wParam, lParam);
    }

    private static void RaiseSafely(Action<Keys>? handler, Keys key)
    {
        if (handler == null)
        {
            return;
        }

        foreach (var callback in handler.GetInvocationList())
        {
            try
            {
                ((Action<Keys>)callback)(key);
            }
            catch
            {
                // Exceptions must not be thrown in hook callbacks, otherwise it will bring down the entire system input.
            }
        }
    }
}
