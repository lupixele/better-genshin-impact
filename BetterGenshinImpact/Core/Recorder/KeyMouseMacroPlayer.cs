using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Recorder.Model;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.Map;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Helpers;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Vanara.PInvoke;
using Wpf.Ui.Violeta.Controls;

namespace BetterGenshinImpact.Core.Recorder;

public class KeyMouseMacroPlayer
{
    /// <summary>
    /// Deserialize and replay keyboard and mouse macros. Whether the screenshotter has been started is checked by the caller (getting the runtime means it has been bound)
    /// </summary>
    /// <param name="runtime">Replay the operating environment used for resolution adaptation, activation window and perspective correction screenshots</param>
    /// <param name="macro">Keyboard and mouse macro JSON</param>
    /// <param name="ct">Cancel token</param>
    /// <param name="withDelay"> Whether to count down 3 seconds before starting </param>
    public static async Task PlayMacro(GameRuntime runtime, string macro, CancellationToken ct, bool withDelay = true)
    {
        var script = JsonSerializer.Deserialize<KeyMouseScript>(macro, KeyMouseRecorder.JsonOptions) ?? throw new Exception("Failed to deserialize macro");
        // Adapt the coordinates when recording according to the screenshot area and DPI of this running environment
        script.Adapt(runtime.SystemInfo.CaptureAreaRect, runtime.SystemInfo.DpiScale);
        runtime.Window.Activate();

        if (withDelay)
        {
            for (var i = 3; i >= 1; i--)
            {
                TaskControl.Logger.LogInformation("Replay in {Sec} seconds...", i);
                await Task.Delay(1000, ct);
            }

            TaskControl.Logger.LogInformation("Start replay");
        }

        await PlayMacro(runtime, script.MacroEvents, ct);
    }

    /// <summary>
    /// Replay resolution-adapted keyboard and mouse events according to the timeline
    /// </summary>
    /// <param name="runtime">Replay the operating environment and take screenshots from it when correcting the perspective </param>
    /// <param name="macroEvents">Keyboard and mouse event list</param>
    /// <param name="ct">Cancel token</param>
    public static async Task PlayMacro(GameRuntime runtime, List<MacroEvent> macroEvents, CancellationToken ct)
    {
        WorkingArea = PrimaryScreen.WorkingArea;
        var startTime = DateTime.UtcNow;
        foreach (var e in macroEvents)
        {
            if (ct.IsCancellationRequested)
            {
                return;
            }

            var timeToWait = e.Time - (DateTime.UtcNow - startTime).TotalMilliseconds;
            if (timeToWait < -1)
            {
                TaskControl.Logger.LogDebug("Unable to replay event {Event} at full speed, behind {TimeToWait}ms", e.Type.ToString(), (-timeToWait).ToString("F0"));
            }
            else
            {
                await Task.Delay(TimeSpan.FromMilliseconds(timeToWait), ct);
            }

            // Each event takes the current channel from the InputHub and is not cached: the backend is replaced when the screenshotter is stopped during playback.
            // The extended key flag is determined by the channel according to the real keyboard (see ExtendedKeys for Win32), and the web version is mapped by the WebSdk backend
            var input = InputHub.Foreground;
            switch (e.Type)
            {
                case MacroEventType.KeyDown:
                    input.Keyboard.KeyDown((User32.VK)e.KeyCode!);
                    break;

                case MacroEventType.KeyUp:
                    input.Keyboard.KeyUp((User32.VK)e.KeyCode!);
                    break;

                case MacroEventType.MouseDown:
                    var buttonMouseDown = Enum.Parse<MouseButtons>(e.MouseButton!);
                    var xMouseDown = ToVirtualDesktopX(e.MouseX);
                    var yMouseDown = ToVirtualDesktopY(e.MouseY);
                    switch (buttonMouseDown)
                    {
                        case MouseButtons.Left:
                            input.Mouse.MoveMouseTo(xMouseDown, yMouseDown).LeftButtonDown();
                            break;

                        case MouseButtons.Right:
                            input.Mouse.MoveMouseTo(xMouseDown, yMouseDown).RightButtonDown();
                            break;

                        case MouseButtons.Middle:
                            input.Mouse.MoveMouseTo(xMouseDown, yMouseDown).MiddleButtonDown();
                            break;

                        case MouseButtons.None:
                            break;

                        case MouseButtons.XButton1:
                            break;

                        case MouseButtons.XButton2:
                            break;

                        default:
                            throw new ArgumentOutOfRangeException();
                    }

                    break;

                case MacroEventType.MouseUp:
                    var buttonMouseUp = Enum.Parse<MouseButtons>(e.MouseButton!);
                    var xMouseUp = ToVirtualDesktopX(e.MouseX);
                    var yMouseUp = ToVirtualDesktopY(e.MouseY);
                    switch (buttonMouseUp)
                    {
                        case MouseButtons.Left:
                            input.Mouse.MoveMouseTo(xMouseUp, yMouseUp).LeftButtonUp();
                            break;

                        case MouseButtons.Right:
                            input.Mouse.MoveMouseTo(xMouseUp, yMouseUp).RightButtonUp();
                            break;

                        case MouseButtons.Middle:
                            input.Mouse.MoveMouseTo(xMouseUp, yMouseUp).MiddleButtonUp();
                            break;

                        case MouseButtons.None:
                            break;

                        case MouseButtons.XButton1:
                            break;

                        case MouseButtons.XButton2:
                            break;

                        default:
                            throw new ArgumentOutOfRangeException();
                    }

                    break;

                case MacroEventType.MouseMoveTo:
                    input.Mouse.MoveMouseTo(ToVirtualDesktopX(e.MouseX), ToVirtualDesktopY(e.MouseY));
                    break;

                case MacroEventType.MouseWheel:
                    var num = (int)(e.MouseY / 120.0);
                    if (num != 0)
                    {
                        // Multiple scenarios are not supported, but this will not happen
                        input.Mouse.VerticalScroll(num);
                    }

                    break;

                case MacroEventType.MouseMoveBy:
                    // The same event will be replayed in a loop. The angle correction only applies to this input and cannot rewrite the recorded data.
                    var mouseX = e.MouseX;
                    if (e.CameraOrientation != null)
                    {
                        using var capture = runtime.CaptureToRectArea();
                        var cao = CameraOrientation.Compute(capture.SrcMat);
                        var diff = ((int)Math.Round(cao) - (int)e.CameraOrientation + 180) % 360 - 180;
                        diff += diff < -180 ? 360 : 0;
                        //Filter out particularly large angle deviations
                        if (diff != 0 && diff < 8 && diff > -8)
                        {
                            TaskControl.Logger.LogWarning("Viewing angle playback deviation {diff}°, try to correct it", diff);
                            mouseX -= diff;
                        }
                    }

                    input.Mouse.MoveMouseBy(mouseX, e.MouseY);
                    break;

                default:
                    throw new ArgumentOutOfRangeException();
            }
        }
    }

    public static Size WorkingArea;

    public static double ToVirtualDesktopX(int x)
    {
        return x * 65535 * 1d / WorkingArea.Width;
    }

    public static double ToVirtualDesktopY(int y)
    {
        return y * 65535 * 1d / WorkingArea.Height;
    }
}
