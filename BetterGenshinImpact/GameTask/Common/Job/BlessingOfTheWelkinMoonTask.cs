using BetterGenshinImpact.GameTask.Common.BgiVision;
using System;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.Helpers;
using Microsoft.Extensions.Logging;
using BetterGenshinImpact.GameTask.Runtime;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.Common.Job;

/// <summary>
/// Skip monthly pass
/// </summary>
/// <param name="runtime">The operating environment used for this operation</param>
public class BlessingOfTheWelkinMoonTask(GameRuntime runtime)
{
    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime = runtime;

    public string Name => "Automatically click on the empty moon blessing";

    public async Task Start(CancellationToken ct)
    {
        try
        {
            var t = ServerTimeHelper.GetServerTimeNow().AddMinutes(5);
            if (t.Hour == 4 && t.Minute < 10)
            {
                using var ra = _runtime.CaptureToRectArea();
                if (Bv.IsInBlessingOfTheWelkinMoon(ra) || ra.Find(ElementRecognition.Get("Primogem", ra)).IsExist())
                {
                    Logger.LogInformation("The empty moon blessing interface is detected and clicked automatically.");
                    _runtime.GameRegion1080PPosMove(100, 100);
                    for (int i = 0, j = 0; i < 20 && j < 3; ++i)
                    {
                        if (j == 0)
                        {
                            // Double click to skip quickly
                            _runtime.GameRegion1080PPosClick(100, 100);
                            await Task.Delay(100, ct);
                            _runtime.GameRegion1080PPosClick(100, 100);
                        }
                        await _runtime.Delay(500, ct);
                        using var ra2 = _runtime.CaptureToRectArea();
                        if (Bv.IsInBlessingOfTheWelkinMoon(ra2))
                        {
                            // Still in the Kongyue Blessing interface
                            j = 0;
                        }
                        else if (ra2.Find(ElementRecognition.Get("Primogem", ra2)).IsExist())
                        {
                            // Still in the original stone interface
                            j = 0;
                        }
                        else
                        {
                            // Processing is considered complete only if it is not detected for 3 consecutive times to avoid the influence of fade-out/fade-in special effects.
                            ++j;
                        }
                    }
                    Logger.LogInformation("The blessing of the empty moon has been processed");
                }
            }
        }
        catch (Exception e)
        {
            Logger.LogError("Abnormal monthly card judgment:" + e.Message);
        }
    }
}
