using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Exception;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using static BetterGenshinImpact.GameTask.Common.TaskControl;
namespace BetterGenshinImpact.GameTask.AutoOpenChest;

/// <summary>
/// Identify the treasure chest icon, walk to the treasure chest and open it.
/// </summary>
public class AutoOpenChestTask : ISoloTask<NoParam, NoData>
{
    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Create a treasure chest task
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    public AutoOpenChestTask(GameRuntime runtime)
    {
        _runtime = runtime;
    }

    /// <summary>
    /// Identify the treasure chest icon and walk over to open it. If there is no treasure chest interaction prompt on the screen, skip it; if there is no confirmation whether to open it after the interaction, it will return unconfirmed. Throws exception when canceling
    /// </summary>
    /// <param name="param">Empty parameter</param>
    /// <param name="ct">Cancel token</param>
    /// <returns>Task Result</returns>
    public async Task<SoloTaskResult<NoData>> RunAsync(NoParam param, CancellationToken ct)
    {
        using var initialCapture = _runtime.CaptureToRectArea();

        // There is no treasure box interaction prompt at the beginning and it is not executed.
        if (!initialCapture.Find(RecognitionAssets.Get("AutoOpenChest", "ChestFIcon", initialCapture)).IsExist())
        {
            return SoloTaskResult.Skipped("chest_not_found", "Treasure chest not recognized");
        }

        using CancellationTokenSource _ct = new();
        using var cancellationRegistration = ct.Register(_ct.Cancel);
        bool isFlower = false; // Is it a leyline flower?
        bool interacted = false; // Whether the interaction key has been pressed
        // Limit the time spent searching for treasure chests
        var timeLimit = 60;
        var timeoutTask = Task.Delay(TimeSpan.FromSeconds(timeLimit), _ct.Token)
            .ContinueWith(_ => _ct.Cancel(), TaskContinuationOptions.OnlyOnRanToCompletion);
        try
        {
            while (!_ct.IsCancellationRequested)
            {
                using var ra = _runtime.CaptureToRectArea();
                Region chestIcon = ra.Find(RecognitionAssets.Get("AutoOpenChest", "ChestIcon", ra));
                int limit = chestIcon.Width;
                if (!chestIcon.IsExist())
                {
                    Logger.LogInformation("Treasure chest icon not found");
                    return SoloTaskResult.Failed("chest_not_found", "Treasure chest icon not found");
                }

                if (ra.Find(RecognitionAssets.Get("AutoOpenChest", "ChestFIcon", ra)).IsExist()
                    || ra.Find(RecognitionAssets.Get("AutoOpenChest", "FlowerFIcon", ra)).IsExist())
                {
                    // Find the treasure chest/Leyline Flower
                    isFlower = ra.Find(RecognitionAssets.Get("AutoOpenChest", "FlowerFIcon", ra)).IsExist();
                    InputHub.Foreground.SimulateAction(GIActions.PickUpOrInteract, KeyType.KeyPress);
                    InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
                    interacted = true;
                    break;
                }

                if (Math.Abs(chestIcon.Width / 2 - chestIcon.X) < limit)
                {
                    InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyDown);
                }

                if (chestIcon.Y > 600)
                {
                    // If the treasure chest icon is at the bottom, it means the treasure chest is at the back.
                    InputHub.Foreground.SimulateAction(GIActions.MoveBackward);
                    await _runtime.Delay(30, _ct.Token);
                    InputHub.Foreground.Mouse.MiddleButtonClick();
                }
                else
                {
                    var gap = ra.Width / 2 - chestIcon.X;
                    int rate = 2;
                    InputHub.Foreground.Mouse.MoveMouseBy(gap / rate, 0);
                }

                await _runtime.Delay(500, _ct.Token);
            }
        }
        catch (NormalEndException) when (!ct.IsCancellationRequested && !_runtime.IsStopping)
        {
            // When the internal timer expires and the waiting is canceled, it is treated as a timeout; external cancellation and the running environment stop are still thrown upward.
        }
        finally
        {
            // If the loop exits early, cancel the timing task
            InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
            _ct.Cancel();
            try
            {
                await timeoutTask; // Wait for the timeout task to end
            }
            catch (OperationCanceledException)
            {
                // When the timing is canceled early, the continuation task will also be canceled and ignored.
            }
        }

        // Thrown upward when externally cancelled, not treated as a timeout
        ct.ThrowIfCancellationRequested();
        if (!interacted)
        {
            return SoloTaskResult.Failed(SoloTaskReasons.LimitReached, $"Did not reach the treasure chest within {timeLimit} seconds");
        }

        // TODO: Whether to consider compatibility with Leyline Flower and the acquisition strategy of Leyline Flower

        if (isFlower) {
            // Leyline Flower Strategy
            flowerHandle();
        }

        // I only pressed the interaction button and did not confirm whether the treasure chest was opened.
        return SoloTaskResult.Unverified(isFlower ? "Interacted with Leyline Flower" : "Interacted with the treasure chest");
    }

    private async void flowerHandle()
    {
        InputHub.Foreground.SimulateAction(GIActions.OpenPaimonMenu);
    }


}
