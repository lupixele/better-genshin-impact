using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.GameTask.KeyMacro.Script;
using BetterGenshinImpact.GameTask.Model.Area;
using System;
using System.Collections.Generic;
using System.Threading;
using Vanara.PInvoke;

namespace BetterGenshinImpact.GameTask.KeyMacro;

/// <summary>
/// Execute key macro. The keys are sent as they are without game key mapping; the keys pressed during this execution are recorded and released at the end.
/// Only used on the execution thread, not thread-safe
/// </summary>
internal sealed class KeyMacroExecutor
{
    /// <summary>
    /// Clicks with coordinates wait after moving the mouse and before pressing the mouse button, giving the game one frame (about 33 ms at 30 fps) to process the cursor position.
    /// </summary>
    private const int ClickAfterMoveDelayMs = 30;

    /// <summary>
    /// Keyboard keys pressed and not released during this execution
    /// </summary>
    private readonly HashSet<User32.VK> _pressedKeys = [];

    /// <summary>
    /// The mouse button pressed and not released during this execution
    /// </summary>
    private readonly HashSet<KeyMacroMouseButton> _pressedButtons = [];

    /// <summary>
    /// Get the area (physical pixels) of the game screen on the screen, used to convert 1920×1080 coordinates to screen coordinates; return null if it cannot be obtained
    /// </summary>
    private readonly Func<RECT?> _getGameArea;

    /// <summary>
    /// Create executor
    /// </summary>
    /// <param name="getGameArea">Get the area of ​​the game screen on the screen, call </param> when the absolute coordinate command is executed
    public KeyMacroExecutor(Func<RECT?> getGameArea)
    {
        _getGameArea = getGameArea;
    }

    /// <summary>
    /// Execute an instruction. Each instruction re-fetches the input channel (InputHub’s convention)
    /// </summary>
    /// <param name="step">Command</param>
    /// <param name="ct">Cancel token</param>
    /// <param name="shouldContinue">Stop condition, check by segment during waiting period </param>
    /// <returns>wait or when the wait with coordinate click is interrupted, returns false, otherwise returns true</returns>
    public bool Execute(KeyMacroStep step, CancellationToken ct, Func<bool> shouldContinue)
    {
        var input = InputHub.Foreground;
        switch (step.Kind)
        {
            case KeyMacroCommandKind.KeyDown:
                input.Keyboard.KeyDown(step.Key);
                _pressedKeys.Add(step.Key);
                return true;
            case KeyMacroCommandKind.KeyUp:
                input.Keyboard.KeyUp(step.Key);
                _pressedKeys.Remove(step.Key);
                return true;
            case KeyMacroCommandKind.KeyPress:
                input.Keyboard.KeyPress(step.Key);
                _pressedKeys.Remove(step.Key);
                return true;
            case KeyMacroCommandKind.MouseDown:
                ButtonDown(input.Mouse, step.Button);
                _pressedButtons.Add(step.Button);
                return true;
            case KeyMacroCommandKind.MouseUp:
                ButtonUp(input.Mouse, step.Button);
                _pressedButtons.Remove(step.Button);
                return true;
            case KeyMacroCommandKind.Click:
                if (step.HasPosition)
                {
                    // Move to the specified coordinates first, and then click again to avoid the game not processing the cursor position.
                    MoveToGamePosition(step.X, step.Y);
                    if (!PreciseDelay.Wait(ClickAfterMoveDelayMs, ct, shouldContinue))
                    {
                        return false;
                    }

                    // During the waiting period, the input channel may be replaced and reacquired.
                    input = InputHub.Foreground;
                }

                ButtonClick(input.Mouse, step.Button);
                _pressedButtons.Remove(step.Button);
                return true;
            case KeyMacroCommandKind.MoveBy:
                input.Mouse.MoveMouseBy(step.X, step.Y);
                return true;
            case KeyMacroCommandKind.MoveTo:
                MoveToGamePosition(step.X, step.Y);
                return true;
            case KeyMacroCommandKind.Scroll:
                input.Mouse.VerticalScroll(step.Amount);
                return true;
            case KeyMacroCommandKind.Wait:
                return PreciseDelay.Wait(step.WaitMs, ct, shouldContinue);
            default:
                return true;
        }
    }

    /// <summary>
    /// Release all keys pressed during this execution. Failure of a single key does not affect the remaining keys
    /// </summary>
    /// <param name="onError">Callback when release fails, used to record logs</param>
    public void ReleaseAll(Action<Exception>? onError = null)
    {
        var input = InputHub.Foreground;
        foreach (var key in _pressedKeys)
        {
            try
            {
                input.Keyboard.KeyUp(key);
            }
            catch (Exception e)
            {
                onError?.Invoke(e);
            }
        }

        foreach (var button in _pressedButtons)
        {
            try
            {
                ButtonUp(input.Mouse, button);
            }
            catch (Exception e)
            {
                onError?.Invoke(e);
            }
        }

        _pressedKeys.Clear();
        _pressedButtons.Clear();
    }

    /// <summary>
    /// Move the mouse to the game screen coordinates. The conversion rules are the same as GameRegion1080PPosMove:
    /// Scale according to the smaller value of the width and height relative to the 1920×1080 scaling ratio, with the upper left corner of the game screen as the origin
    /// </summary>
    /// The abscissa </param> at <param name="x">1920×1080
    /// Vertical coordinate </param> at <param name="y">1920×1080
    private void MoveToGamePosition(int x, int y)
    {
        if (_getGameArea() is not { Width: > 0, Height: > 0 } area)
        {
            throw new InvalidOperationException("The game screen area cannot be obtained, and the absolute coordinate command cannot be executed.");
        }

        var scale = Math.Min(area.Width / (double)KeyMacroParser.GameWidth, area.Height / (double)KeyMacroParser.GameHeight);
        DesktopRegion.DesktopRegionMove(area.X + x * scale, area.Y + y * scale);
    }

    /// <summary>
    /// press mouse button
    /// </summary>
    private static void ButtonDown(IMouseInput mouse, KeyMacroMouseButton button)
    {
        _ = button switch
        {
            KeyMacroMouseButton.Right => mouse.RightButtonDown(),
            KeyMacroMouseButton.Middle => mouse.MiddleButtonDown(),
            KeyMacroMouseButton.X1 => mouse.XButtonDown(1),
            KeyMacroMouseButton.X2 => mouse.XButtonDown(2),
            _ => mouse.LeftButtonDown()
        };
    }

    /// <summary>
    /// Release mouse button
    /// </summary>
    private static void ButtonUp(IMouseInput mouse, KeyMacroMouseButton button)
    {
        _ = button switch
        {
            KeyMacroMouseButton.Right => mouse.RightButtonUp(),
            KeyMacroMouseButton.Middle => mouse.MiddleButtonUp(),
            KeyMacroMouseButton.X1 => mouse.XButtonUp(1),
            KeyMacroMouseButton.X2 => mouse.XButtonUp(2),
            _ => mouse.LeftButtonUp()
        };
    }

    /// <summary>
    /// click mouse button
    /// </summary>
    private static void ButtonClick(IMouseInput mouse, KeyMacroMouseButton button)
    {
        _ = button switch
        {
            KeyMacroMouseButton.Right => mouse.RightButtonClick(),
            KeyMacroMouseButton.Middle => mouse.MiddleButtonClick(),
            KeyMacroMouseButton.X1 => mouse.XButtonClick(1),
            KeyMacroMouseButton.X2 => mouse.XButtonClick(2),
            _ => mouse.LeftButtonClick()
        };
    }
}
