using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recognition.OpenCv;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Exception;
using BetterGenshinImpact.GameTask.AutoTrackPath.Model;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.Helpers.Extensions;
using BetterGenshinImpact.Model;
using BetterGenshinImpact.Service;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.Common.Map.Maps;
using BetterGenshinImpact.GameTask.Common.Map.Maps.Base;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Runtime;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.AutoTrackPath;

[Obsolete]
public class PathPointRecorder : Singleton<PathPointRecorder>
{
    /// <summary>
    /// Configure root. Singletons without a creator can pass parameters and temporarily read the configuration root (see section 5 of task-context-removal.md)
    /// </summary>
    private static AllConfig Config => ConfigService.Config!;

    private Task? _recordTask;
    private CancellationTokenSource? _recordTaskCts;

    /// <summary>
    /// Start or end route recording
    /// </summary>
    /// <param name="runtime">The running environment used for recording. When the running environment stops, the recording will end</param>
    public void Switch(GameRuntime runtime)
    {
        try
        {
            if (_recordTask == null)
            {
                // Associated with the stop signal of the running environment, the screenshot will not continue to record after it is stopped.
                _recordTaskCts = CancellationTokenSource.CreateLinkedTokenSource(runtime.Stopping);
                _recordTask = RecordTask(runtime, _recordTaskCts.Token);
                _recordTask.Start();
            }
            else
            {
                _recordTaskCts?.Cancel();
                _recordTask = null;
            }
        }
        catch (NormalEndException)
        {
            Logger.LogInformation("Turn off route recording");
        }
        catch (Exception e)
        {
            Console.WriteLine(e);
        }
    }

    /// <summary>
    /// Create a route recording task (not started)
    /// </summary>
    /// <param name="runtime">The operating environment used for recording</param>
    /// <param name="ct">Cancel token</param>
    public Task RecordTask(GameRuntime runtime, CancellationToken ct)
    {
        var matchingMethod = Config.PathingConditionConfig.MapMatchingMethod;

        return new Task(() =>
        {
            GiPath way = new();

            while (!ct.IsCancellationRequested)
            {
                try
                {
                    runtime.Sleep(10, ct);
                    var ra = runtime.CaptureToRectArea();

                    // Minimap matching
                    var tar = ElementRecognition.Get("PaimonMenu", ra).TemplateImageGreyMat!;
                    var p = MatchTemplateHelper.MatchTemplate(ra.CacheGreyMat, tar, TemplateMatchModes.CCoeffNormed, null, 0.9);
                    if (p.X == 0 || p.Y == 0)
                    {
                        runtime.Sleep(50, ct);
                        continue;
                    }

                    var p2 = MapManager.GetMap(MapTypes.Teyvat, matchingMethod).GetMiniMapPosition(new Mat(ra.SrcMat, new Rect(p.X + 24, p.Y - 15, 210, 210)));
                    if (!p2.IsEmpty())
                    {
                        way.AddPoint(p2);
                        Debug.WriteLine($"AddPoint: {p2}");
                    }
                    else
                    {
                        runtime.Sleep(50, ct);
                    }
                }
                catch (Exception e)
                {
                    Console.WriteLine(e);
                }
            }
#if DEBUG
            File.WriteAllText(Global.Absolute($@"log\way\{DateTime.Now:yyyy-MM-dd HH：mm：ss：ffff}.json"), JsonSerializer.Serialize(way, ConfigService.JsonOptions));
#endif
            Logger.LogInformation("Route recording ends");
        }, ct);
    }
}
