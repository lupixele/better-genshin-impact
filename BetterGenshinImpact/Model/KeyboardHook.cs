using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.Runtime;
using Fischless.HotkeyCapture;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Vanara.PInvoke;

namespace BetterGenshinImpact.Model;

public class KeyboardHook
{
    public static Dictionary<Keys, KeyboardHook> AllKeyboardHooks = [];

    public event EventHandler<KeyPressedEventArgs>? KeyPressedEvent = null;

    public event EventHandler<KeyPressedEventArgs>? KeyDownEvent = null;

    public event EventHandler<KeyPressedEventArgs>? KeyUpEvent = null;

    public bool IsHold { get; set; }

    public Keys BindKey { get; set; } = Keys.None;

    public bool IsPressed { get; set; }

    public string ConfigPropertyName { get; set; } = string.Empty;

    /// <summary>
    /// Determine whether the game is in the foreground: if there is a running environment, look at the binding window; if not, judge by the foreground process name.
    /// Keyboard and mouse hooks are distributed by static dictionaries and directly new by HotKeySettingModel. There is no creation entry that can be injected into the service.
    /// Therefore, get <see cref="GameRuntimeService"/> from the container (L5 class, see task-context-removal.md section 4.6), read Current every time, and do not cache the running environment
    /// </summary>
    /// <returns>Returns true when the game is in the foreground</returns>
    private static bool IsGameForeground()
    {
        return SystemControl.IsGameForeground(App.GetService<GameRuntimeService>()?.Current?.Window);
    }

    /// <summary>
    /// Note that KeyDown will always be triggered when long pressed.
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    public void KeyDown(object? sender, KeyEventArgs e)
    {
        if (!IsGameForeground())
        {
            return;
        }

        if (e.KeyCode == BindKey)
        {
            if (ChatUiHotkeyGuard.ShouldBlockHotkey(ConfigPropertyName))
            {
                return;
            }

            IsPressed = true;
            KeyDownEvent?.Invoke(this, new KeyPressedEventArgs(User32.HotKeyModifiers.MOD_NONE, e.KeyCode));
            if (IsHold)
            {
                if (KeyPressedEvent != null)
                {
                    Task.Run(() => RunAction(e));
                }
            }
            else
            {
                KeyPressedEvent?.Invoke(this, new KeyPressedEventArgs(User32.HotKeyModifiers.MOD_NONE, e.KeyCode));
                IsPressed = false;
            }
        }
    }

    /// <summary>
    /// Long press to continue execution
    /// </summary>
    /// <param name="e"></param>
    private void RunAction(KeyEventArgs e)
    {
        lock (this)
        {
            while (IsPressed && KeyPressedEvent != null)
            {
                if (ChatUiHotkeyGuard.ShouldBlockHotkey(ConfigPropertyName))
                {
                    Thread.Sleep(10);
                    continue;
                }

                KeyPressedEvent?.Invoke(this, new KeyPressedEventArgs(User32.HotKeyModifiers.MOD_NONE, e.KeyCode));
            }
        }
    }

    public void KeyUp(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == BindKey)
        {
            IsPressed = false;
            if (IsGameForeground() && !ChatUiHotkeyGuard.ShouldBlockHotkey(ConfigPropertyName))
            {
                KeyUpEvent?.Invoke(this, new KeyPressedEventArgs(User32.HotKeyModifiers.MOD_NONE, e.KeyCode));
            }
        }
    }

    public void RegisterHotKey(Keys key)
    {
        BindKey = key;
        AllKeyboardHooks.Add(key, this);
    }

    public void UnregisterHotKey()
    {
        IsPressed = false;
        IsHold = false;
        // The object whose duplicate key registration fails does not own the key, and the original function listener cannot be removed during cleanup.
        if (AllKeyboardHooks.TryGetValue(BindKey, out var owner) && ReferenceEquals(owner, this))
            AllKeyboardHooks.Remove(BindKey);
    }

    public void Dispose()
    {
        UnregisterHotKey();
    }
}
