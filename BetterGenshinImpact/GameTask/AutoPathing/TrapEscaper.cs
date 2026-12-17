using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.GameTask.AutoPathing.Model;
using BetterGenshinImpact.GameTask.AutoPathing.Model.Enum;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Vanara.PInvoke;
using static BetterGenshinImpact.GameTask.Common.TaskControl;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Runtime;

namespace BetterGenshinImpact.GameTask.AutoPathing;

/// <summary>
/// Get out of trouble
/// </summary>
/// <param name="runtime">The operating environment used for this operation</param>
/// <param name="ct">Cancel token</param>
public class TrapEscaper(GameRuntime runtime, CancellationToken ct)
{
    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime = runtime;

    private readonly CameraRotateTask _rotateTask = new(runtime, ct);
    private static readonly Random _random = new Random();
    private int _lastActionIndex = 0;
    public static DateTime LastActionTime = DateTime.UtcNow;
    private static int _randomAngle = 0;

    private void IncreaseRandomAngle()
    {
        _randomAngle += _random.Next(30, 45);
    }

    private void ReduceRandomAngle()
    {
        _randomAngle += _random.Next(-45, -30);
    }

    public async Task MoveTo(WaypointForTrack waypoint)
    {
        var startTime = DateTime.UtcNow;
        bool left = false;
        OpenCvSharp.Point2f position;
        using (var initialScreen = _runtime.CaptureToRectArea())
        {
            position = Navigation.GetPosition(initialScreen, waypoint.MapName, waypoint.MapMatchMethod);
        }
        LastActionTime = DateTime.UtcNow;
        var targetOrientation = Navigation.GetTargetOrientation(waypoint, position);
        await _rotateTask.WaitUntilRotatedTo(targetOrientation, 5);

        // Press w and keep going
        InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyDown);
        while (!ct.IsCancellationRequested)
        {
            var now = DateTime.UtcNow;
            if ((now - LastActionTime).TotalSeconds > 5)
            {
                break;
            }
            if ((now - startTime).TotalSeconds > 25)
            {
                Logger.LogError("Stuck and timed out!");
                break;
            }

            using var screen = _runtime.CaptureToRectArea();
            position = Navigation.GetPosition(screen, waypoint.MapName, waypoint.MapMatchMethod);

            // Rotate view
            /* The angle here adds a randomAngle angle, which is used to modify the angle to adapt to complex environments when the original angle is not applicable.
               randomAngle will be reset to zero periodically and will not affect the results of map tracking to any extent (referring to reaching the preset point)
               randomAngle is a class variable that will be changed when the angle needs to be modified. When changing, the code to reset the timer _lastActionTime will be attached.
               The overall automatic obstacle avoidance logic is:
               0. Detect whether it is stuck on an obstacle, and if so, perform a big escape
               1. Check whether there is an obstacle in front, and if so, perform a small escape
               2. Repeat 0 and 1, and the angle will continue to increase, achieving a 360-degree escape effect of "turning in one circle". If the escape is successful, randomAngle will be reset to zero.
               */
            targetOrientation = Navigation.GetTargetOrientation(waypoint, position) + _randomAngle;

            //perform rotation
            await _rotateTask.WaitUntilRotatedTo(targetOrientation, 5);
            InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyDown);
            //
            //Here is the zeroing logic of the random angle. Set randomAngle to 0 one second after the escape is executed to reset the actual angle to the angle facing the point.
            //In fact, it means modifying the angle within a period of time to achieve automatic obstacle avoidance.
            if (_randomAngle != 0)
            {
                _randomAngle %= 360; //It will also return to zero when the angle increases to 360 degrees
                if ((DateTime.UtcNow - LastActionTime).TotalSeconds > 1.5)
                {
                    _randomAngle = 0;
                }
            }
            // If it is set to non-climbing and accidentally enters climbing, it will automatically escape (minor escape)
            // Small escape logic, when entering the climb, it will automatically escape in the next frame, so there is no need to execute the escape code
            // Entering climbing means that there is a taller object (obstacle) in front of you, so you must "rotate the angle" to help bypass the obstacle! ! !

            // Rule out climbing and flying first
            if (waypoint.MoveMode != MoveModeEnum.Climb.Code &&
                waypoint.MoveMode != MoveModeEnum.Fly.Code)
                if (Bv.GetMotionStatus(screen) == MotionStatus.Climb)
                {
                    InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
                    InputHub.Foreground.SimulateAction(GIActions.Drop);
                    _runtime.Sleep(75);
                    InputHub.Foreground.SimulateAction(GIActions.MoveBackward, KeyType.KeyDown);
                    _runtime.Sleep(700);
                    InputHub.Foreground.SimulateAction(GIActions.MoveBackward, KeyType.KeyUp);

                    LastActionTime = DateTime.UtcNow;

                    //! ! ! ! ! ! ! ! The value of randomAngle is modified here, which is used to randomly rotate the angle after getting out of trouble! ! ! ! ! ! ! !
                    if (!left)
                    {
                        IncreaseRandomAngle();
                    }
                    else
                    {
                        ReduceRandomAngle();
                    }

                    continue;
                }

            await _runtime.Delay(100, ct);
        }

        // lift w key
        InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
    }

    public async Task RotateAndMove()
    {
        IncreaseRandomAngle();
        // Get out of climbing state
        InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
        InputHub.Foreground.SimulateAction(GIActions.Drop);
        await _runtime.Delay(75, ct);
        InputHub.Foreground.SimulateAction(GIActions.NormalAttack);
        await _runtime.Delay(500, ct);

        TimeSpan timeSinceLastAction = DateTime.UtcNow - LastActionTime;

        if (timeSinceLastAction.TotalSeconds >= 10)
        {
            _lastActionIndex = 0;
        }
        else
        {
            _lastActionIndex++;
        }

        var difference = _lastActionIndex * 1000;

        switch (_lastActionIndex % 3)
        {
            case 0:
                // Move Backward
                MoveBackward(1000 + difference);
                break;

            case 1:
                // Move Left
                MoveLeft(700 + difference);
                break;

            case 2:
                // Move Right
                MoveRight(700 + difference);
                break;
        }

        LastActionTime = DateTime.UtcNow;
    }

    private void MoveBackward(int delay)
    {
        InputHub.Foreground.SimulateAction(GIActions.MoveBackward, KeyType.KeyDown);
        _runtime.Sleep(500);
        InputHub.Foreground.SimulateAction(GIActions.Jump);
        _runtime.Sleep(delay);
        InputHub.Foreground.SimulateAction(GIActions.MoveBackward, KeyType.KeyUp);
    }

    private void MoveLeft(int delay)
    {
        InputHub.Foreground.SimulateAction(GIActions.MoveLeft, KeyType.KeyDown);
        _runtime.Sleep(300);
        InputHub.Foreground.SimulateAction(GIActions.Jump);
        _runtime.Sleep(delay);
        InputHub.Foreground.SimulateAction(GIActions.MoveLeft, KeyType.KeyUp);
        InputHub.Foreground.SimulateAction(GIActions.Drop);
    }

    private void MoveRight(int delay)
    {
        InputHub.Foreground.SimulateAction(GIActions.MoveRight, KeyType.KeyDown);
        _runtime.Sleep(300);
        InputHub.Foreground.SimulateAction(GIActions.Jump);
        _runtime.Sleep(delay);
        InputHub.Foreground.SimulateAction(GIActions.MoveRight, KeyType.KeyUp);
        InputHub.Foreground.SimulateAction(GIActions.Drop);
    }
}
