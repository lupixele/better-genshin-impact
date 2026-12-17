using System;
using System.Threading;
using Vanara.PInvoke;

namespace BetterGenshinImpact.Core.Simulator;

/// <summary>
///     virtual key code
///     https://learn.microsoft.com/zh-cn/windows/win32/inputdev/virtual-key-codes
///     User32.VK.VK_SPACE keyboard space bar
/// </summary>
public class PostMessageSimulator
{
    public static readonly uint WM_LBUTTONDOWN = 0x201; //Press the left mouse button

    public static readonly uint WM_LBUTTONUP = 0x202; //Release the left mouse button

    public static readonly uint WM_RBUTTONDOWN = 0x204;
    public static readonly uint WM_RBUTTONUP = 0x205;

    private readonly IntPtr _hWnd;

    public PostMessageSimulator(IntPtr hWnd)
    {
        _hWnd = hWnd;
    }

    /// <summary>
    ///     lParam of the key message: the number of repetitions is 1, the scan code is calculated according to VK; the extended key band has the 24th bit, and the judgment rules are the same as the front-end SendInput channel (see ExtendedKeys);
    ///     Lift with "previously pressed" and "state transition" bits
    /// </summary>
    public static nint MakeKeyLParam(User32.VK vk, bool keyUp)
    {
        var scan = User32.MapVirtualKey((uint)vk, 0) & 0xFFu;
        var lParam = 1u | (scan << 16);
        if (ExtendedKeys.IsExtended(vk))
        {
            lParam |= 1u << 24;
        }

        if (keyUp)
        {
            lParam |= (1u << 30) | (1u << 31);
        }

        // Consistent with the original implementation of unchecked((nint)0xc01e0001): unsigned 32-bit zero-extended
        return unchecked((nint)lParam);
    }

    public static int MakeLParam(int x, int y) => (y << 16) | (x & 0xFFFF);

    /// <summary>
    ///     The notification window is activated and needs to be sent while the game is in the background before key presses and clicks will take effect.
    /// </summary>
    public PostMessageSimulator Activate()
    {
        User32.PostMessage(_hWnd, User32.WindowMessage.WM_ACTIVATE, 1, 0);
        return this;
    }

    /// <summary>
    ///     Specify the location and press the left button
    /// </summary>
    /// <param name="x"></param>
    /// <param name="y"></param>
    public PostMessageSimulator LeftButtonClick(int x, int y)
    {
        IntPtr p = MakeLParam(x, y);
        User32.PostMessage(_hWnd, WM_LBUTTONDOWN, IntPtr.Zero, p);
        Thread.Sleep(100);
        User32.PostMessage(_hWnd, WM_LBUTTONUP, IntPtr.Zero, p);
        return this;
    }

    /// <summary>
    ///     Specify the location and press the left button
    /// </summary>
    /// <param name="x"></param>
    /// <param name="y"></param>
    public PostMessageSimulator LeftButtonClickBackground(int x, int y)
    {
        Activate();
        var p = MakeLParam(x, y);
        User32.PostMessage(_hWnd, WM_LBUTTONDOWN, 1, p);
        Thread.Sleep(100);
        User32.PostMessage(_hWnd, WM_LBUTTONUP, 0, p);
        return this;
    }

    public PostMessageSimulator LeftButtonClick()
    {
        return LeftButtonClick(16, 16);
    }

    public PostMessageSimulator LeftButtonClickBackground()
    {
        Activate();
        return LeftButtonClick(16, 16);
    }

    /// <summary>
    ///     Default position left button pressed
    /// </summary>
    public PostMessageSimulator LeftButtonDown()
    {
        User32.PostMessage(_hWnd, WM_LBUTTONDOWN, IntPtr.Zero);
        return this;
    }

    /// <summary>
    ///     Default position left button release
    /// </summary>
    public PostMessageSimulator LeftButtonUp()
    {
        User32.PostMessage(_hWnd, WM_LBUTTONUP, IntPtr.Zero);
        return this;
    }

    /// <summary>
    ///     Press the left button at the specified position
    /// </summary>
    public PostMessageSimulator LeftButtonDown(int x, int y)
    {
        User32.PostMessage(_hWnd, WM_LBUTTONDOWN, IntPtr.Zero, MakeLParam(x, y));
        return this;
    }

    /// <summary>
    ///     Release the left button at the specified position
    /// </summary>
    public PostMessageSimulator LeftButtonUp(int x, int y)
    {
        User32.PostMessage(_hWnd, WM_LBUTTONUP, IntPtr.Zero, MakeLParam(x, y));
        return this;
    }

    /// <summary>
    ///     Default position right click
    /// </summary>
    public PostMessageSimulator RightButtonDown()
    {
        User32.PostMessage(_hWnd, WM_RBUTTONDOWN, IntPtr.Zero);
        return this;
    }

    /// <summary>
    ///     Right click and release in default position
    /// </summary>
    public PostMessageSimulator RightButtonUp()
    {
        User32.PostMessage(_hWnd, WM_RBUTTONUP, IntPtr.Zero);
        return this;
    }

    /// <summary>
    ///     Right click on the specified location
    /// </summary>
    public PostMessageSimulator RightButtonDown(int x, int y)
    {
        User32.PostMessage(_hWnd, WM_RBUTTONDOWN, IntPtr.Zero, MakeLParam(x, y));
        return this;
    }

    /// <summary>
    ///     Right click on the specified location and release
    /// </summary>
    public PostMessageSimulator RightButtonUp(int x, int y)
    {
        User32.PostMessage(_hWnd, WM_RBUTTONUP, IntPtr.Zero, MakeLParam(x, y));
        return this;
    }

    public PostMessageSimulator RightButtonClick()
    {
        return RightButtonClick(16, 16);
    }

    /// <summary>
    ///     Right click on the specified location
    /// </summary>
    public PostMessageSimulator RightButtonClick(int x, int y)
    {
        IntPtr p = MakeLParam(x, y);
        User32.PostMessage(_hWnd, WM_RBUTTONDOWN, IntPtr.Zero, p);
        Thread.Sleep(100);
        User32.PostMessage(_hWnd, WM_RBUTTONUP, IntPtr.Zero, p);
        return this;
    }

    public PostMessageSimulator KeyPress(User32.VK vk)
    {
        User32.PostMessage(_hWnd, User32.WindowMessage.WM_KEYDOWN, (nint)vk, MakeKeyLParam(vk, false));
        User32.PostMessage(_hWnd, User32.WindowMessage.WM_CHAR, (nint)vk, MakeKeyLParam(vk, false));
        User32.PostMessage(_hWnd, User32.WindowMessage.WM_KEYUP, (nint)vk, MakeKeyLParam(vk, true));
        return this;
    }

    public PostMessageSimulator KeyPress(User32.VK vk, int ms)
    {
        User32.PostMessage(_hWnd, User32.WindowMessage.WM_KEYDOWN, (nint)vk, MakeKeyLParam(vk, false));
        Thread.Sleep(ms);
        User32.PostMessage(_hWnd, User32.WindowMessage.WM_CHAR, (nint)vk, MakeKeyLParam(vk, false));
        User32.PostMessage(_hWnd, User32.WindowMessage.WM_KEYUP, (nint)vk, MakeKeyLParam(vk, true));
        return this;
    }

    public PostMessageSimulator LongKeyPress(User32.VK vk)
    {
        return KeyPress(vk, 1000);
    }

    public PostMessageSimulator KeyDown(User32.VK vk)
    {
        User32.PostMessage(_hWnd, User32.WindowMessage.WM_KEYDOWN, (nint)vk, MakeKeyLParam(vk, false));
        return this;
    }

    public PostMessageSimulator KeyUp(User32.VK vk)
    {
        User32.PostMessage(_hWnd, User32.WindowMessage.WM_KEYUP, (nint)vk, MakeKeyLParam(vk, true));
        return this;
    }

    public PostMessageSimulator KeyPressBackground(User32.VK vk)
    {
        Activate();
        return KeyPress(vk);
    }

    public PostMessageSimulator KeyDownBackground(User32.VK vk)
    {
        Activate();
        return KeyDown(vk);
    }

    public PostMessageSimulator KeyUpBackground(User32.VK vk)
    {
        Activate();
        return KeyUp(vk);
    }

    public PostMessageSimulator Sleep(int ms)
    {
        Thread.Sleep(ms);
        return this;
    }
}
