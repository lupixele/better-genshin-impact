using BetterGenshinImpact.Core.Simulator;
using BetterGenshinImpact.Helpers;
using System;
using System.Drawing;
using Vanara.PInvoke;

namespace BetterGenshinImpact.Core.Input.Backends.Win32;

/// <summary>
/// Background channel: wraps PostMessageSimulator and delivers messages to the game window.
/// When the game is not in the foreground, WM_ACTIVATE is reissued before each operation.
/// Relative movement, middle button, side button, and scroll wheel are not supported (ignored after warning)
/// </summary>
internal sealed class PostMessageChannel : InputChannelBase
{
    private readonly IntPtr _hWnd;
    private readonly PostMessageSimulator? _simulator;

    /// <summary>
    /// Client area coordinates used for subsequent clicks. When MoveMouseTo has not been called, the original implementation is used (16,16)
    /// </summary>
    private Point _pointer = new(16, 16);

    public PostMessageChannel(IntPtr hWnd)
    {
        _hWnd = hWnd;
        _simulator = hWnd == IntPtr.Zero ? null : new PostMessageSimulator(hWnd);
    }

    protected override void OnKeyDown(User32.VK key)
    {
        if (TryPrepare("button"))
        {
            _simulator!.KeyDown(key);
        }
    }

    protected override void OnKeyUp(User32.VK key)
    {
        if (TryPrepare("button"))
        {
            _simulator!.KeyUp(key);
        }
    }

    protected override void OnKeyPress(User32.VK key)
    {
        if (TryPrepare("button"))
        {
            _simulator!.KeyPress(key);
        }
    }

    protected override void OnMouseButton(InputMouseButton button, bool down)
    {
        if (!IsSupported(button) || !TryPrepare("mouse"))
        {
            return;
        }

        var (x, y) = (_pointer.X, _pointer.Y);
        _ = (button, down) switch
        {
            (InputMouseButton.Left, true) => _simulator!.LeftButtonDown(x, y),
            (InputMouseButton.Left, false) => _simulator!.LeftButtonUp(x, y),
            (InputMouseButton.Right, true) => _simulator!.RightButtonDown(x, y),
            _ => _simulator!.RightButtonUp(x, y),
        };
    }

    protected override void OnMouseClick(InputMouseButton button)
    {
        if (!IsSupported(button) || !TryPrepare("mouse"))
        {
            return;
        }

        _ = button == InputMouseButton.Left
            ? _simulator!.LeftButtonClick(_pointer.X, _pointer.Y)
            : _simulator!.RightButtonClick(_pointer.X, _pointer.Y);
    }

    protected override void OnMoveBy(int dx, int dy) => WarnUnsupported("Background relative movement MoveMouseBy");

    /// <summary>
    /// Converted to client area coordinates, recorded as the position of subsequent clicks, without moving the real cursor
    /// </summary>
    protected override void OnMoveTo(double absX, double absY)
    {
        if (_simulator is null)
        {
            WarnUnsupported("Background mouse when the game window is not bound");
            return;
        }

        var screen = PrimaryScreen.WorkingArea;
        var point = new POINT(
            (int)Math.Round(absX * screen.Width / 65535d),
            (int)Math.Round(absY * screen.Height / 65535d));
        if (!User32.ScreenToClient(_hWnd, ref point))
        {
            WarnUnsupported("Background mouse coordinate conversion");
            return;
        }

        _pointer = new Point(point.X, point.Y);
    }

    protected override void OnScroll(int clicks) => WarnUnsupported("Background scroll wheel VerticalScroll");

    private bool IsSupported(InputMouseButton button)
    {
        if (button is InputMouseButton.Left or InputMouseButton.Right)
        {
            return true;
        }

        WarnUnsupported($"Background mouse button {button}");
        return false;
    }

    /// <summary>
    /// Check whether the window is bound and reissue WM_ACTIVATE when the game is not in the foreground
    /// </summary>
    private bool TryPrepare(string operation)
    {
        if (_simulator is null)
        {
            WarnUnsupported($"Backstage when the game window is not bound{operation}");
            return false;
        }

        if (User32.GetForegroundWindow() != _hWnd)
        {
            _simulator.Activate();
        }

        return true;
    }
}
