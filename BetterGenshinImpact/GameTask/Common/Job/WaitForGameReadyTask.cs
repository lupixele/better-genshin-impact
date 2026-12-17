using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Runtime;
using Microsoft.Extensions.Logging;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.Common.Job;

/// <summary>
/// When the screenshot maker is first launched, wait for the game to enter the interface where tasks can be performed (main interface, closeable interface, or secret realm).
/// Entering the game itself is responsible for the "automatic door opening" trigger; here it is only responsible for waiting, restoring focus and moving the mouse back into the game if it is not ready for a long time.
/// </summary>
/// <param name="runtime">The operating environment used for this operation</param>
public class WaitForGameReadyTask(GameRuntime runtime)
{
    /// <summary>
    /// Waiting before starting recognition, giving the screenshotter time to take out the first frame
    /// </summary>
    private static readonly TimeSpan InitialDelay = TimeSpan.FromMilliseconds(200);

    /// <summary>
    /// The interval between two recognitions
    /// </summary>
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// After waiting for more than this time and it is still not ready, start to restore focus and move the mouse.
    /// </summary>
    private static readonly TimeSpan AssistAfter = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The deadline for moving the mouse, after which it will no longer interfere with the user's mouse.
    /// </summary>
    private static readonly TimeSpan MouseNudgeUntil = TimeSpan.FromSeconds(200);

    /// <summary>
    /// Total wait limit. The automatic door opening trigger will stop after 5 minutes. If the upper limit is exceeded and the game is still not entered, the current round of tasks will fail to avoid being stuck when no one is watching.
    /// </summary>
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Every time the focus is lost so many times in a row, it will be restored using "activate after minimizing", which is consistent with the focus recovery strategy of GameRuntimeExtensions.
    /// </summary>
    private const int MinimizeActivateEvery = 10;

    /// <summary>
    /// 1080P coordinates of the mouse home position, located within the game screen and away from commonly used buttons
    /// </summary>
    private const double MouseNudgeX = 300, MouseNudgeY = 300;

    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime = runtime;

    /// <summary>
    /// The number of consecutive detections of out-of-focus, which will be cleared after the focus is restored.
    /// </summary>
    private int _focusLostCount;

    /// <summary>
    /// Task name
    /// </summary>
    public string Name => "Waiting to enter the game";

    /// <summary>
    /// Loop the recognition until the game enters the interface where tasks can be performed.
    /// When the screenshot maker is stopped during the waiting period, the screenshot will end the current round of tasks according to the normal interruption (NormalEndException).
    /// </summary>
    /// <param name="ct">Cancellation token of current task</param>
    /// <exception cref="TimeoutException"> exceeds <see cref="WaitTimeout"/> and has not yet entered the game </exception>
    public async Task Start(CancellationToken ct)
    {
        await Task.Delay(InitialDelay, ct);
        var elapsed = Stopwatch.StartNew();
        var hinted = false;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (IsReady())
            {
                return;
            }

            // Prompt the user when it is not ready for the first time, and only prompt once
            if (!hinted)
            {
                hinted = true;
                LogWaitingHint();
            }

            if (elapsed.Elapsed >= WaitTimeout)
            {
                throw new TimeoutException($"Timeout waiting to enter the game ({WaitTimeout.TotalMinutes:0} minutes), this task will no longer be executed.");
            }

            await Task.Delay(PollInterval, ct);

            // Not ready for a long time: Try to rule out out-of-focus and mouse-out-of-game conditions that may cause the automatic door to get stuck.
            if (elapsed.Elapsed >= AssistAfter)
            {
                AssistEnterGame(elapsed.Elapsed);
            }
        }
    }

    /// <summary>
    /// Intercept a frame and determine whether the task-executable interface has been entered. Before taking a screenshot, it will check whether the running environment has been stopped.
    /// </summary>
    private bool IsReady()
    {
        using var region = _runtime.CaptureToRectArea();
        return Bv.IsInGameReadyUi(region);
    }

    /// <summary>
    /// Output waiting prompt
    /// </summary>
    private static void LogWaitingHint()
    {
        Logger.LogInformation("Currently not in the main interface of the game, waiting to enter the main interface to perform tasks...");
        Logger.LogInformation("If you are already in another interface in the game, please exit the current interface (ESC), or the program will automatically try to enter the main interface after 30 seconds so that the current task can continue to run!");
    }

    /// <summary>
    /// Auxiliary operation when not ready for a long time: restore focus and move the mouse back to the game before the deadline
    /// </summary>
    /// <param name="elapsed">Waited time</param>
    private void AssistEnterGame(TimeSpan elapsed)
    {
        // Prevent the game from being stuck due to defocusing for some reasons after starting the game
        RecoverFocusIfLost();

        // To automatically open the door, click the current position of the mouse. If the mouse is outside the game when starting the game, it will not be able to open the door automatically. Here, try to move to the game interface.
        if (elapsed < MouseNudgeUntil)
        {
            _runtime.GameRegion1080PPosMove(MouseNudgeX, MouseNudgeY);
        }
    }

    /// <summary>
    /// Try to restore the game when it is not in the foreground: activate the window directly at ordinary times, and activate it after minimizing it every time it is out of focus <see cref="MinimizeActivateEvery"/> times.
    /// </summary>
    private void RecoverFocusIfLost()
    {
        if (_runtime.IsOperable())
        {
            _focusLostCount = 0;
            return;
        }

        _focusLostCount++;
        if (_focusLostCount % MinimizeActivateEvery == 0)
        {
            Logger.LogInformation("It failed to recover after several attempts. Try to activate the window after minimizing it!");
            SystemControl.MinimizeAndActivateWindow(_runtime.Window.Handle);
        }
        else
        {
            _runtime.Window.Activate();
        }
    }
}
