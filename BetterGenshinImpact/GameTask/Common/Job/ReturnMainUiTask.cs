using BetterGenshinImpact.Core.Input;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.BgiVision;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;
using Vanara.PInvoke;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.Common.Job;

/// <summary>
/// Return to main interface
/// </summary>
/// <param name="runtime">The operating environment used for this operation</param>
[SoloTaskInfo(TaskId, "Return to main interface", Group = "tool", Order = 430, Scopes = SoloTaskScopes.Plan)]
public class ReturnMainUiTask(GameRuntime runtime) : ISoloTask<NoParam, NoData>
{
    /// <summary>
    /// Task ID.
    /// </summary>
    public const string TaskId = "return_main_ui";

    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime = runtime;

    /// <summary>
    /// Run as a standalone task: report success after returning to the main interface.
    /// </summary>
    /// <param name="param">Empty parameter</param>
    /// <param name="ct">Cancel token</param>
    /// <returns> Return to the main interface and return to Success</returns> after the process is completed.
    public async Task<SoloTaskResult<NoData>> RunAsync(NoParam param, CancellationToken ct)
    {
        await Start(ct);
        return SoloTaskResult.Success("Returned to the main interface.");
    }

    /// <summary>
    /// Press ESC repeatedly (clicking on the exit door if necessary) until you return to the main screen. Called by other tasks for internal combination.
    /// </summary>
    /// <param name="ct">Cancel token</param>
    public async Task Start(CancellationToken ct)
    {
        using var initialCapture = _runtime.CaptureToRectArea();
        if (Bv.IsInMainUi(initialCapture))
        {
            return;
        }

        for (var i = 0; i < 8; i++)
        {
            InputHub.Foreground.Keyboard.KeyPress(User32.VK.VK_ESCAPE);
            await _runtime.Delay(900, ct);

            var region = _runtime.CaptureToRectArea();

            try
            {
                var exitDoor = region.Find(ElementRecognition.Get("BtnExitDoor", region));
                if (exitDoor.IsExist())
                {
                    exitDoor.Click();
                    await _runtime.Delay(5000, ct);
                    region.Dispose();
                    region = _runtime.CaptureToRectArea();
                }

                if (Bv.IsInMainUi(region))
                {
                    return;
                }
            }
            finally
            {
                region.Dispose();
            }
        }
        await _runtime.Delay(500, ct);
        InputHub.Foreground.Keyboard.KeyPress(User32.VK.VK_RETURN);
        await _runtime.Delay(500, ct);
        InputHub.Foreground.Keyboard.KeyPress(User32.VK.VK_ESCAPE);
    }
}
