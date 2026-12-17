using Fischless.WindowsInput;
using System;
using BetterGenshinImpact.GameTask.Common;
using Microsoft.Extensions.Logging;
using Vanara.PInvoke;

namespace BetterGenshinImpact.Core.Simulator;

public class Simulation
{
    public static InputSimulator SendInput { get; } = new();

    public static MouseEventSimulator MouseEvent { get; } = new();

    public static PostMessageSimulator PostMessage(IntPtr hWnd)
    {
        return new PostMessageSimulator(hWnd);
    }

    public static void ReleaseAllKey()
    {
        foreach (User32.VK key in Enum.GetValues(typeof(User32.VK)))
        {
            // The mouse button cannot be raised as a keyboard key. The mouse button event is handled uniformly below.
            if (IsMouseButtonVk(key))
            {
                continue;
            }

            // Check if keyboard keys are pressed
            if (IsKeyDown(key))
            {
                TaskControl.Logger.LogDebug($"Release the pressed state of {key}.");
                SendInput.Keyboard.KeyUp(key);
            }
        }

        // Lift is sent only when the mouse button is pressed.
        // Unconditionally sending a right-click raise will generate an orphaned WM_RBUTTONUP, from which DefWindowProc can generate WM_CONTEXTMENU.
        // WPF's right-click menu may also be triggered if the event lands on a BGI control under the cursor.
        ReleaseMouseButtonIfPressed(User32.VK.VK_LBUTTON, () => SendInput.Mouse.LeftButtonUp());
        ReleaseMouseButtonIfPressed(User32.VK.VK_RBUTTON, () => SendInput.Mouse.RightButtonUp());
        ReleaseMouseButtonIfPressed(User32.VK.VK_MBUTTON, () => SendInput.Mouse.MiddleButtonUp());
        ReleaseMouseButtonIfPressed(User32.VK.VK_XBUTTON1, () => SendInput.Mouse.XButtonUp(0x0001));
        ReleaseMouseButtonIfPressed(User32.VK.VK_XBUTTON2, () => SendInput.Mouse.XButtonUp(0x0002));
    }

    /// <summary>
    /// The lift is sent only when the mouse button is pressed to avoid isolated lift messages that are separated from the press event.
    /// </summary>
    /// <param name="mouseButton">The mouse button virtual key code to be checked. </param>
    /// <param name="release">A way to actually send the lift action. </param>
    private static void ReleaseMouseButtonIfPressed(User32.VK mouseButton, Action release)
    {
        if (!IsKeyDown(mouseButton))
        {
            return;
        }

        TaskControl.Logger.LogDebug($"Release the pressed state of {mouseButton}.");
        release();
    }

    /// <summary> Determine whether the virtual key code corresponds to the mouse button. </summary>
    private static bool IsMouseButtonVk(User32.VK key) => key is User32.VK.VK_LBUTTON or User32.VK.VK_RBUTTON
        or User32.VK.VK_MBUTTON or User32.VK.VK_XBUTTON1 or User32.VK.VK_XBUTTON2;

    public static bool IsKeyDown(User32.VK key)
    {
        // Get button status
        var state = User32.GetAsyncKeyState((int)key);

        // Check whether the high bit is 1 (indicating that the button is pressed)
        return (state & 0x8000) != 0;
    }
}