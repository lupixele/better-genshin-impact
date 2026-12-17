using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Simulator.Extensions;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Vanara.PInvoke;

namespace BetterGenshinImpact.Core.Input;

/// <summary>
/// Input channel base class.
/// An instance implements three interfaces: channel, keyboard, and mouse at the same time. Both <see cref="Keyboard"/> and <see cref="Mouse"/> return themselves.
/// Responsible for: pressed status recording, GIActions default mapping, mouse button VK forwarding, frequency limiting warn for unsupported operations.
/// Subclasses only need to implement the On* atomic operations.
/// </summary>
public abstract class InputChannelBase : IInputChannel, IKeyboardInput, IMouseInput
{
    /// <summary>
    /// Warn will only be issued once for the same unsupported operation during this period.
    /// </summary>
    private const long WarnIntervalMs = 10_000;

    private static ILogger? _logger;

    private readonly object _pressedLock = new();
    private readonly HashSet<User32.VK> _pressed = [];
    private readonly ConcurrentDictionary<string, long> _lastWarnTicks = new();

    protected static ILogger Logger => _logger ??= App.GetLogger<InputChannelBase>();

    public IKeyboardInput Keyboard => this;

    public IMouseInput Mouse => this;

    #region 子类实现的原子操作

    protected abstract void OnKeyDown(User32.VK key);

    protected abstract void OnKeyUp(User32.VK key);

    /// <summary>
    /// The default is press + lift, subclasses can override to maintain their own timing
    /// </summary>
    protected virtual void OnKeyPress(User32.VK key)
    {
        OnKeyDown(key);
        OnKeyUp(key);
    }

    protected abstract void OnMouseButton(InputMouseButton button, bool down);

    /// <summary>
    /// The default is press + lift, subclasses can override to maintain their own timing
    /// </summary>
    protected virtual void OnMouseClick(InputMouseButton button)
    {
        OnMouseButton(button, true);
        OnMouseButton(button, false);
    }

    protected abstract void OnMoveBy(int dx, int dy);

    protected abstract void OnMoveTo(double absX, double absY);

    protected abstract void OnScroll(int clicks);

    #endregion

    #region IInputChannel

    public virtual IInputChannel SimulateAction(GIActions action, KeyType type = KeyType.KeyPress)
    {
        var key = action.ToActionKey();
        if (key is KeyId.None or KeyId.Unknown)
        {
            return this;
        }

        // The mouse button value of KeyId is consistent with VK, and the mouse button is forwarded to the mouse by the Keyboard interface
        var vk = key.ToVK();
        switch (type)
        {
            case KeyType.KeyPress:
                KeyPress(vk);
                break;
            case KeyType.KeyDown:
                KeyDown(vk);
                break;
            case KeyType.KeyUp:
                KeyUp(vk);
                break;
            case KeyType.Hold:
                KeyDown(vk);
                Thread.Sleep(1000);
                KeyUp(vk);
                break;
        }

        return this;
    }

    public virtual bool IsKeyDown(User32.VK key)
    {
        lock (_pressedLock)
        {
            return _pressed.Contains(key);
        }
    }

    IInputChannel IInputChannel.Sleep(int ms)
    {
        Thread.Sleep(ms);
        return this;
    }

    /// <summary>
    /// Lift up one by one by recording. Failure of a single key does not affect the remaining keys
    /// </summary>
    public virtual void ReleaseAll()
    {
        foreach (var key in TakePressedKeys())
        {
            try
            {
                if (TryGetMouseButton(key, out var button))
                {
                    OnMouseButton(button, false);
                }
                else
                {
                    OnKeyUp(key);
                }
            }
            catch (Exception e)
            {
                Logger.LogDebug(e, "Release button {Key} failed", key);
            }
        }
    }

    #endregion

    #region IKeyboardInput

    public IKeyboardInput KeyDown(User32.VK key)
    {
        if (TryGetMouseButton(key, out var button))
        {
            ButtonDown(button);
            return this;
        }

        OnKeyDown(key);
        SetPressed(key, true);
        return this;
    }

    public IKeyboardInput KeyUp(User32.VK key)
    {
        if (TryGetMouseButton(key, out var button))
        {
            ButtonUp(button);
            return this;
        }

        SetPressed(key, false);
        OnKeyUp(key);
        return this;
    }

    public IKeyboardInput KeyPress(User32.VK key)
    {
        if (TryGetMouseButton(key, out var button))
        {
            ButtonClick(button);
            return this;
        }

        SetPressed(key, false);
        OnKeyPress(key);
        return this;
    }

    IKeyboardInput IKeyboardInput.Sleep(int ms)
    {
        Thread.Sleep(ms);
        return this;
    }

    #endregion

    #region IMouseInput

    public IMouseInput MoveMouseBy(int dx, int dy)
    {
        OnMoveBy(dx, dy);
        return this;
    }

    public IMouseInput MoveMouseTo(double absX, double absY)
    {
        OnMoveTo(absX, absY);
        return this;
    }

    public IMouseInput LeftButtonDown() => ButtonDown(InputMouseButton.Left);

    public IMouseInput LeftButtonUp() => ButtonUp(InputMouseButton.Left);

    public IMouseInput LeftButtonClick() => ButtonClick(InputMouseButton.Left);

    public IMouseInput RightButtonDown() => ButtonDown(InputMouseButton.Right);

    public IMouseInput RightButtonUp() => ButtonUp(InputMouseButton.Right);

    public IMouseInput RightButtonClick() => ButtonClick(InputMouseButton.Right);

    public IMouseInput MiddleButtonDown() => ButtonDown(InputMouseButton.Middle);

    public IMouseInput MiddleButtonUp() => ButtonUp(InputMouseButton.Middle);

    public IMouseInput MiddleButtonClick() => ButtonClick(InputMouseButton.Middle);

    public IMouseInput XButtonDown(int buttonId) => TryGetXButton(buttonId, out var b) ? ButtonDown(b) : this;

    public IMouseInput XButtonUp(int buttonId) => TryGetXButton(buttonId, out var b) ? ButtonUp(b) : this;

    public IMouseInput XButtonClick(int buttonId) => TryGetXButton(buttonId, out var b) ? ButtonClick(b) : this;

    public IMouseInput VerticalScroll(int scrollAmountInClicks)
    {
        OnScroll(scrollAmountInClicks);
        return this;
    }

    IMouseInput IMouseInput.Sleep(int ms)
    {
        Thread.Sleep(ms);
        return this;
    }

    #endregion

    #region 辅助

    /// <summary>
    /// Unsupported operation: Ignore the frequency limit and then hit warn
    /// </summary>
    protected void WarnUnsupported(string operation)
    {
        var now = Environment.TickCount64;
        var last = _lastWarnTicks.GetOrAdd(operation, long.MinValue);
        if (last != long.MinValue && now - last < WarnIntervalMs)
        {
            return;
        }

        _lastWarnTicks[operation] = now;
        Logger.LogWarning("[{Channel}] Unsupported input operation ignored: {Operation}", GetType().Name, operation);
    }

    /// <summary>
    /// Remove and clear press records
    /// </summary>
    protected IReadOnlyList<User32.VK> TakePressedKeys()
    {
        lock (_pressedLock)
        {
            var keys = _pressed.ToList();
            _pressed.Clear();
            return keys;
        }
    }

    protected static bool TryGetMouseButton(User32.VK key, out InputMouseButton button)
    {
        switch (key)
        {
            case User32.VK.VK_LBUTTON:
                button = InputMouseButton.Left;
                return true;
            case User32.VK.VK_RBUTTON:
                button = InputMouseButton.Right;
                return true;
            case User32.VK.VK_MBUTTON:
                button = InputMouseButton.Middle;
                return true;
            case User32.VK.VK_XBUTTON1:
                button = InputMouseButton.X1;
                return true;
            case User32.VK.VK_XBUTTON2:
                button = InputMouseButton.X2;
                return true;
            default:
                button = default;
                return false;
        }
    }

    protected static User32.VK ToVirtualKey(InputMouseButton button) => button switch
    {
        InputMouseButton.Left => User32.VK.VK_LBUTTON,
        InputMouseButton.Right => User32.VK.VK_RBUTTON,
        InputMouseButton.Middle => User32.VK.VK_MBUTTON,
        InputMouseButton.X1 => User32.VK.VK_XBUTTON1,
        InputMouseButton.X2 => User32.VK.VK_XBUTTON2,
        _ => throw new ArgumentOutOfRangeException(nameof(button), button, null),
    };

    private bool TryGetXButton(int buttonId, out InputMouseButton button)
    {
        switch (buttonId)
        {
            case 1:
                button = InputMouseButton.X1;
                return true;
            case 2:
                button = InputMouseButton.X2;
                return true;
            default:
                button = default;
                WarnUnsupported($"Side key number {buttonId}");
                return false;
        }
    }

    private InputChannelBase ButtonDown(InputMouseButton button)
    {
        OnMouseButton(button, true);
        SetPressed(ToVirtualKey(button), true);
        return this;
    }

    private InputChannelBase ButtonUp(InputMouseButton button)
    {
        SetPressed(ToVirtualKey(button), false);
        OnMouseButton(button, false);
        return this;
    }

    private InputChannelBase ButtonClick(InputMouseButton button)
    {
        SetPressed(ToVirtualKey(button), false);
        OnMouseClick(button);
        return this;
    }

    private void SetPressed(User32.VK key, bool pressed)
    {
        lock (_pressedLock)
        {
            if (pressed)
            {
                _pressed.Add(key);
            }
            else
            {
                _pressed.Remove(key);
            }
        }
    }

    #endregion
}
