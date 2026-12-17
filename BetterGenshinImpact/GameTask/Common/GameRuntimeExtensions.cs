using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Exception;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Service;
using Microsoft.Extensions.Logging;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Vanara.PInvoke;
using Size = OpenCvSharp.Size;

namespace BetterGenshinImpact.GameTask.Common;

/// <summary>
/// Task operations bound to a certain running environment: screenshot, wait (including pause and focus recovery), click according to 1080P coordinates.
/// Only recognize the passed running environment, do not query "current": after the running environment is stopped, it will be processed as a normal interrupt, and the newly bound environment will not be mistakenly operated.
/// </summary>
public static class GameRuntimeExtensions
{
    /// <summary>
    /// Task public log
    /// </summary>
    private static ILogger Logger => TaskControl.Logger;

    /// <summary>
    /// Configure root. The extension method has no creator and can pass parameters and temporarily read the static entry (see section 5 of task-context-removal.md)
    /// </summary>
    private static AllConfig Config => ConfigService.Config!;

    #region 截图

    /// <summary>
    /// Capture a frame and derive it as a 1080P region tree (scaled above 1080P). When the running environment has stopped, handle it as a normal interrupt.
    /// </summary>
    /// <exception cref="NormalEndException">The operating environment has stopped</exception>
    public static ImageRegion CaptureToRectArea(this GameRuntime runtime)
    {
        ThrowIfStopping(runtime);
        OpenCvSharp.Mat image;
        try
        {
            image = TaskControl.CaptureGameImage(runtime.Capture);
        }
        catch (Exception) when (runtime.IsStopping)
        {
            // The running environment was stopped and released during the screenshot: consistent with the check before stopping, and handled as a normal interruption
            throw new NormalEndException("The game running environment has stopped");
        }

        return new CaptureContent(image, 0, 0, runtime.SystemInfo).CaptureRectArea;
    }

    #endregion

    #region 等待

    /// <summary>
    /// Wait after checking pause and game focus. Interrupt when running environment stops
    /// </summary>
    public static void CheckAndSleep(this GameRuntime runtime, int millisecondsTimeout)
    {
        var wait = CreateWait(runtime, CancellationToken.None);
        TrySuspend(wait);
        CheckAndActivateGameWindow(runtime, wait);

        wait.Sleep(millisecondsTimeout);
    }

    /// <summary>
    /// Wait after retrying the focus check, and while waiting check whether the running environment has stopped
    /// </summary>
    public static void Sleep(this GameRuntime runtime, int millisecondsTimeout)
    {
        var wait = CreateWait(runtime, CancellationToken.None);
        NewRetry.Do(() =>
        {
            TrySuspend(wait);
            CheckAndActivateGameWindow(runtime, wait);
        }, TimeSpan.FromSeconds(1), 100);
        wait.Sleep(millisecondsTimeout);
    }

    /// <summary>
    /// Wait synchronously and pass the cancellation token into the pause, focus restoration and delay internals
    /// </summary>
    public static void Sleep(this GameRuntime runtime, int millisecondsTimeout, CancellationToken ct)
    {
        if (ct.IsCancellationRequested)
        {
            throw new NormalEndException("Cancel automatic tasks");
        }

        if (millisecondsTimeout <= 0)
        {
            return;
        }

        var wait = CreateWait(runtime, ct);
        NewRetry.Do(() =>
        {
            if (ct.IsCancellationRequested)
            {
                throw new NormalEndException("Cancel automatic tasks");
            }

            TrySuspend(wait);
            CheckAndActivateGameWindow(runtime, wait);
        }, TimeSpan.FromSeconds(1), 100);
        wait.Sleep(millisecondsTimeout);
        if (ct.IsCancellationRequested)
        {
            throw new NormalEndException("Cancel automatic tasks");
        }
    }

    /// <summary>
    /// Async await. The pause before waiting and focus recovery also use the cancellation token, and the task ending is no longer blocked after stopping.
    /// </summary>
    public static async Task Delay(this GameRuntime runtime, int millisecondsTimeout, CancellationToken ct)
    {
        if (ct.IsCancellationRequested)
        {
            throw new NormalEndException("Cancel automatic tasks");
        }

        if (millisecondsTimeout <= 0)
        {
            return;
        }

        var wait = CreateWait(runtime, ct);
        NewRetry.Do(() =>
        {
            if (ct.IsCancellationRequested)
            {
                throw new NormalEndException("Cancel automatic tasks");
            }

            TrySuspend(wait);
            CheckAndActivateGameWindow(runtime, wait);
        }, TimeSpan.FromSeconds(1), 100);

        // When the operating environment stops, the wait must be terminated immediately.
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, runtime.Stopping);
        try
        {
            await Task.Delay(millisecondsTimeout, linked.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && runtime.IsStopping)
        {
            throw new NormalEndException("The game running environment has stopped");
        }

        wait.ThrowIfStopped();
        if (ct.IsCancellationRequested)
        {
            throw new NormalEndException("Cancel automatic tasks");
        }
    }

    /// <summary>
    /// Wait for the shortcut key to release the pause, and do not continue to wait after the running environment stops.
    /// </summary>
    public static void TrySuspend(this GameRuntime runtime) => TrySuspend(CreateWait(runtime, CancellationToken.None));

    /// <summary>
    /// Waiting boundary: Interrupt when the running environment has stopped or the game has exited
    /// </summary>
    private static GameTaskWait CreateWait(GameRuntime runtime, CancellationToken ct) =>
        new(() => !runtime.IsStopping && runtime.Window.IsAlive, ct);

    /// <summary>
    /// Check the stop signal before each round of pause waiting and resumption of subtasks. When canceling, only the current pause count will be returned.
    /// </summary>
    private static void TrySuspend(GameTaskWait wait)
    {
        wait.ThrowIfStopped();
        var first = true;
        var autoPickStopped = false;
        // Record the initial pause state
        var isSuspend = RunnerContext.Instance.IsSuspend;
        try
        {
            while (RunnerContext.Instance.IsSuspend)
            {
                wait.ThrowIfStopped();
                if (first)
                {
                    RunnerContext.Instance.StopAutoPick();
                    autoPickStopped = true;
                    // Make the shortcut key itself release
                    wait.Sleep(300);
                    foreach (User32.VK key in Enum.GetValues(typeof(User32.VK)))
                    {
                        wait.ThrowIfStopped();
                        // Check if key is pressed
                        if (IsKeyPressed(key))
                        {
                            Logger.LogWarning($"Release the pressed state of {key}.");
                            InputHub.Foreground.Keyboard.KeyUp(key);
                        }
                    }

                    Logger.LogWarning("Shortcut key triggers pause, wait for release");
                    foreach (var item in RunnerContext.Instance.SuspendableDictionary)
                    {
                        wait.ThrowIfStopped();
                        item.Value.Suspend();
                    }

                    first = false;
                }

                wait.Sleep(1000);
            }

            wait.ThrowIfStopped();
            // Remove from suspension
            if (isSuspend)
            {
                Logger.LogWarning("The suspension has been lifted");
                foreach (var item in RunnerContext.Instance.SuspendableDictionary)
                {
                    wait.ThrowIfStopped();
                    item.Value.Resume();
                }
            }
        }
        finally
        {
            // Even if cancellation occurs inside a pause, the current pick pause count is balanced; stopped subtasks will not be resumed.
            if (autoPickStopped)
            {
                RunnerContext.Instance.ResumeAutoPick();
            }
        }
    }

    /// <summary>
    /// Wait and restore game focus; terminate the loop when canceling, unbinding, or the game exits, and no longer attempts to activate the old window
    /// </summary>
    private static void CheckAndActivateGameWindow(GameRuntime runtime, GameTaskWait wait)
    {
        wait.ThrowIfStopped();
        var window = runtime.Window;
        if (!window.RequiresForeground)
        {
            // Enter a running environment (web version) that does not rely on the foreground. It does not check focus or grab the foreground.
            // Just make sure the window is not minimized: the screenshot maker cannot get new frames after minimizing it.
            if (window.IsMinimized)
            {
                Logger.LogInformation("The game window has been minimized, try to restore it");
                window.Activate();
            }

            return;
        }

        if (!Config.OtherConfig.RestoreFocusOnLostEnabled)
        {
            if (!runtime.IsOperable())
            {
                var name = SystemControl.GetActiveByProcess();
                Logger.LogWarning($"The currently focused window is: {name}, not Genshin Impact, paused");
                throw new RetryException("The currently focused window is not Genshin Impact");
            }
        }

        var count = 0;
        // If not activated, try to restore the window
        while (!runtime.IsOperable())
        {
            wait.ThrowIfStopped();
            if (count >= 10 && count % 10 == 0)
            {
                Logger.LogInformation("It failed to recover after several attempts. Try to activate the window after minimizing it!");
                SystemControl.MinimizeAndActivateWindow(window.Handle);
            }
            else
            {
                var name = SystemControl.GetActiveByProcess();
                Logger.LogInformation("The currently focused window is: {Name}, which is not Genshin Impact. Try to restore the window.", name);
                SystemControl.FocusWindow(window.Handle);
            }

            count++;
            wait.Sleep(1000);
        }

        wait.ThrowIfStopped();
    }

    /// <summary>
    /// When the operating environment has begun to unbind, handle it as a normal interrupt.
    /// </summary>
    /// <exception cref="NormalEndException">The operating environment has stopped</exception>
    public static void ThrowIfStopping(this GameRuntime runtime)
    {
        if (runtime.IsStopping)
        {
            throw new NormalEndException("The game running environment has stopped");
        }
    }

    /// <summary>
    /// Query whether the button is pressed
    /// </summary>
    private static bool IsKeyPressed(User32.VK key)
    {
        // Check whether the high bit is 1 (indicating that the button is pressed)
        return (User32.GetAsyncKeyState((int)key) & 0x8000) != 0;
    }

    #endregion

    #region 窗口状态

    /// <summary>
    /// Can the game be operated now? The input of the running environment (web version) that does not depend on the foreground is always true, otherwise it is judged whether the foreground window belongs to the game process.
    /// </summary>
    public static bool IsOperable(this GameRuntime runtime)
    {
        var window = runtime.Window;
        if (!window.RequiresForeground)
        {
            return true;
        }

        var name = SystemControl.GetActiveProcessName();
        if (string.IsNullOrEmpty(name))
        {
            return false;
        }

        return SystemControl.GetGenshinGameProcessNameList(window)
            .Any(p => string.Equals(p, name, StringComparison.OrdinalIgnoreCase));
    }

    #endregion

    #region 模拟操作

    /// <summary>
    /// Simulate the specified action of long pressing. Use try/finally to ensure that the key can be released when the task is canceled or an exception occurs to prevent key jamming
    /// </summary>
    /// <param name="runtime">Operating environment</param>
    /// <param name="action">Game actions that need to be simulated (such as elemental combat skills, normal attacks, etc.) </param>
    /// <param name="holdMs">Long press duration (milliseconds) </param>
    /// <param name="ct">Cancel token</param>
    public static async Task SimulateHoldActionAsync(this GameRuntime runtime, GIActions action, int holdMs, CancellationToken ct)
    {
        try
        {
            InputHub.Foreground.SimulateAction(action, KeyType.KeyDown);
            await runtime.Delay(holdMs, ct);
        }
        finally
        {
            InputHub.Foreground.SimulateAction(action, KeyType.KeyUp);
        }
    }

    /// <summary>
    /// Simulate long-press elemental combat skills (such as Manyo E). Includes pre-release shake, long press and buffer delay after release
    /// </summary>
    /// <param name="runtime">Operating environment</param>
    /// <param name="holdMs">Time to hold down elemental combat skills (milliseconds)</param>
    /// <param name="ct">Cancel token</param>
    /// <param name="releaseLeftMouseBefore">Whether to release the left mouse button before pressing the elemental combat skill to avoid input conflicts</param>
    /// <param name="releaseLeftMouseDelayMs">Buffering time after releasing the left mouse button (milliseconds) </param>
    /// <param name="postKeyUpDelayMs">Buffer time after elemental combat skills are released (milliseconds) </param>
    public static async Task SimulateHoldElementalSkillAsync(
        this GameRuntime runtime,
        int holdMs,
        CancellationToken ct,
        bool releaseLeftMouseBefore = true,
        int releaseLeftMouseDelayMs = 10,
        int postKeyUpDelayMs = 50)
    {
        if (releaseLeftMouseBefore)
        {
            InputHub.Foreground.Mouse.LeftButtonUp();
            await runtime.Delay(releaseLeftMouseDelayMs, ct);
        }

        await runtime.SimulateHoldActionAsync(GIActions.ElementalSkill, holdMs, ct);
        await runtime.Delay(postKeyUpDelayMs, ct);
    }

    /// <summary>
    /// Simulates a continuous click cycle of the left mouse button (such as the falling attack after Manyo's E). Double-layer try/finally ensures that the left button will be released when any stage is canceled or abnormal.
    /// </summary>
    /// <param name="runtime">Operating environment</param>
    /// <param name="repeatCount">Number of loop clicks</param>
    /// <param name="ct">Cancel token</param>
    /// <param name="preUpDelayMs">The buffering delay after lifting the left button before each click (milliseconds) </param>
    /// <param name="downHoldMs">Hold time of left mouse button press (milliseconds) </param>
    /// <param name="postUpDelayMs">Waiting time after each click is completed (milliseconds) </param>
    public static async Task SimulateMouseLeftClickLoopAsync(
        this GameRuntime runtime,
        int repeatCount,
        CancellationToken ct,
        int preUpDelayMs = 10,
        int downHoldMs = 35,
        int postUpDelayMs = 50)
    {
        try
        {
            for (var i = 0; i < repeatCount; i++)
            {
                InputHub.Foreground.Mouse.LeftButtonUp();
                await runtime.Delay(preUpDelayMs, ct);
                InputHub.Foreground.Mouse.LeftButtonDown();
                try
                {
                    await runtime.Delay(downHoldMs, ct);
                }
                finally
                {
                    InputHub.Foreground.Mouse.LeftButtonUp();
                }

                await runtime.Delay(postUpDelayMs, ct);
            }
        }
        finally
        {
            InputHub.Foreground.Mouse.LeftButtonUp();
        }
    }

    #endregion

    #region 按游戏捕获区域坐标点击

    /// <summary>
    /// Click on the game capture area dimension
    /// </summary>
    /// <param name="runtime">Operating environment</param>
    /// <param name="posFunc">
    /// Output the coordinates to be clicked (relative to the game capture area). The parameters are the size of the current game capture area and the scaling ratio of the capture area to 1080P.
    /// The magic number in the method must be a number under 1080P
    /// </param>
    public static void GameRegionClick(this GameRuntime runtime, Func<Size, double, (double, double)> posFunc)
    {
        var (x, y) = ToDesktop(runtime, posFunc);
        DesktopRegion.DesktopRegionClick(x, y);
    }

    /// <summary>
    /// Move the mouse in the game capture area dimension, the parameter meaning is the same as <see cref="GameRegionClick"/>
    /// </summary>
    public static void GameRegionMove(this GameRuntime runtime, Func<Size, double, (double, double)> posFunc)
    {
        var (x, y) = ToDesktop(runtime, posFunc);
        DesktopRegion.DesktopRegionMove(x, y);
    }

    /// <summary>
    /// Move the mouse relatively according to the displacement of the game capture area dimension. The parameter meaning is the same as <see cref="GameRegionClick"/>
    /// </summary>
    public static void GameRegionMoveBy(this GameRuntime runtime, Func<Size, double, (double, double)> deltaFunc)
    {
        var systemInfo = runtime.SystemInfo;
        var captureAreaRect = systemInfo.CaptureAreaRect;
        var (dx, dy) = deltaFunc(new Size(captureAreaRect.Width, captureAreaRect.Height), systemInfo.ScaleTo1080PRatio);
        DesktopRegion.DesktopRegionMoveBy(dx, dy);
    }

    /// <summary>
    /// Enter the coordinates under 1080P, it will automatically convert to the coordinates under the current game capture area size and click
    /// </summary>
    public static void GameRegion1080PPosClick(this GameRuntime runtime, double cx, double cy)
    {
        runtime.GameRegionClick((_, scale) => (cx * scale, cy * scale));
    }

    /// <summary>
    /// Enter the coordinates under 1080P, automatically convert to the coordinates under the current game capture area size and move the mouse
    /// </summary>
    public static void GameRegion1080PPosMove(this GameRuntime runtime, double cx, double cy)
    {
        runtime.GameRegionMove((_, scale) => (cx * scale, cy * scale));
    }

    /// <summary>
    /// Convert coordinates within the game capture area to desktop coordinates
    /// </summary>
    private static (double X, double Y) ToDesktop(GameRuntime runtime, Func<Size, double, (double, double)> posFunc)
    {
        var systemInfo = runtime.SystemInfo;
        var captureAreaRect = systemInfo.CaptureAreaRect;
        var (cx, cy) = posFunc(new Size(captureAreaRect.Width, captureAreaRect.Height), systemInfo.ScaleTo1080PRatio);
        return (captureAreaRect.X + cx, captureAreaRect.Y + cy);
    }

    #endregion
}
