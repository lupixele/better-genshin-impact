using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Input;
using System;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.AutoPick.Assets;
using BetterGenshinImpact.GameTask.Runtime;
using Microsoft.Extensions.Logging;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.Common.Job;

public class WalkToFTask
{
    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Configure root
    /// </summary>
    private readonly AllConfig _config;

    /// <summary>
    /// Create a task that walks until the interact key appears
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    /// <param name="config">Configure root </param>
    public WalkToFTask(GameRuntime runtime, AllConfig config)
    {
        _runtime = runtime;
        _config = config;
    }

    /// <summary>
    /// Walk until F appears
    /// </summary>
    /// <param name="ct"></param>
    /// <param name="timeoutMilliseconds">Timeout time</param>
    /// <param name="runToF"> Whether to sprint </param>
    /// <returns></returns>
    public async Task<bool> Start(CancellationToken ct, bool needPress = true, bool runToF = false, int timeoutMilliseconds = 30000)
    {
        InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyDown);
        await _runtime.Delay(30, ct);
        // It seems that the key combination cannot be used directly with postmessage
        if (runToF)
        {
            InputHub.Foreground.SimulateAction(GIActions.SprintKeyboard, KeyType.KeyDown);
        }

        try
        {
            AutoPickAssets pickAssets;
            using (var gameCaptureRegion = _runtime.CaptureToRectArea())
            {
                pickAssets = AutoPickAssets.Get(gameCaptureRegion, _config.AutoPickConfig.PickKey);
            }
            bool res = await NewRetry.WaitForElementAppear(_runtime, pickAssets.PickRo, null, ct, timeoutMilliseconds / 100 + 1, 100);
            if (res)
            {
                if (needPress)
                {
                    InputHub.Foreground.Keyboard.KeyPress(pickAssets.PickVk);
                }

                Logger.LogInformation("Interaction key detected");
            }
            else
            {
                Logger.LogWarning("前往目标[F]超时！");
            }

            return res;
        }
        finally
        {
            InputHub.Foreground.SimulateAction(GIActions.MoveForward, KeyType.KeyUp);
            _runtime.Sleep(50);
            if (runToF)
            {
                InputHub.Foreground.SimulateAction(GIActions.SprintKeyboard, KeyType.KeyUp);
            }
        }
    }
}
