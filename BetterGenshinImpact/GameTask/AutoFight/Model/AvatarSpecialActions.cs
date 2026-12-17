using BetterGenshinImpact.Core.Mask;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask.AutoFight.Assets;
using BetterGenshinImpact.GameTask.AutoFight.Config;
using BetterGenshinImpact.GameTask.AutoFight.Script;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Helpers;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Vanara.PInvoke;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.AutoFight.Model;

/// <summary>
/// Role specialization action dispatch (determine whether to use specialization logic based on action name + role name)
/// </summary>
public static class AvatarSpecialAction
{
    /// <summary>
    /// Marionette (Sandogne) red temperature status score threshold (fixed at 0.5).
    /// </summary>
    private const double OverheatThreshold = 0.5;

    /// <summary>
    /// Sandonetized overlay target box shared brush (avoids GDI+ handle jitter caused by new Pen every frame)
    /// </summary>
    private static readonly System.Drawing.Pen _targetPen = new(System.Drawing.Color.LimeGreen, 2);

    /// <summary>
    /// Puppet (Sandogne) red temperature state feature model (hard-coded JSON exported from the training tool).
    /// </summary>
    private static readonly FeatureScorerExportData _overheatModel = new()
    {
        Features =
        {
            new FeatureScorerItem
            {
                Type = "F1", Channel = "H", X = 1095, Y = 519, W = 1, H = 1,
                IsCircular = true, Range = 360, RefVal = 301.808, Weight = 0.7914,
                ProbTable = [0, 0, 0, 0, 0, 0.0001, 0.0003, 0.0007, 0.0019, 0.0051, 0.0138, 0.0366, 0.0937, 0.2193, 0.433, 0.6749, 0.8494, 0.9388, 0.9766, 0.9913, 0.9968]
            },
            new FeatureScorerItem
            {
                Type = "F1", Channel = "H", X = 1095, Y = 518, W = 1, H = 1,
                IsCircular = true, Range = 360, RefVal = 300.5802, Weight = 0.789,
                ProbTable = [0, 0, 0, 0, 0, 0.0001, 0.0003, 0.0008, 0.0023, 0.0062, 0.0166, 0.0439, 0.1109, 0.2532, 0.4796, 0.7147, 0.872, 0.9487, 0.9805, 0.9927, 0.9973]
            },
            new FeatureScorerItem
            {
                Type = "F1", Channel = "H", X = 1095, Y = 517, W = 1, H = 1,
                IsCircular = true, Range = 360, RefVal = 297.9216, Weight = 0.7738,
                ProbTable = [0, 0, 0, 0, 0, 0.0001, 0.0001, 0.0004, 0.0011, 0.0029, 0.0079, 0.0213, 0.0558, 0.1384, 0.3038, 0.5426, 0.7633, 0.8976, 0.9597, 0.9848, 0.9944]
            },
            new FeatureScorerItem
            {
                Type = "F2", Channel = "V", X = 1096, Y = 513, W = 1, H = 4,
                IsCircular = false, Range = 1, Weight = 0.5461,
                RefHist = [0.0705, 0.0023, 0, 0, 0, 0.0018, 0.0739, 0.8516],
                ProbTable = [0, 0, 0.0001, 0.0002, 0.0005, 0.0015, 0.004, 0.0108, 0.0289, 0.0747, 0.18, 0.3737, 0.6186, 0.8151, 0.923, 0.9702, 0.9888, 0.9959, 0.9985, 0.9994, 0.9998]
            },
            new FeatureScorerItem
            {
                Type = "F2", Channel = "V", X = 1097, Y = 516, W = 1, H = 4,
                IsCircular = false, Range = 1, Weight = 0.5088,
                RefHist = [0.1062, 0.0046, 0, 0, 0, 0, 0.0201, 0.8691],
                ProbTable = [0, 0, 0.0001, 0.0004, 0.001, 0.0026, 0.0071, 0.0192, 0.0504, 0.1262, 0.2819, 0.5162, 0.7436, 0.8874, 0.9554, 0.9831, 0.9937, 0.9977, 0.9991, 0.9997, 0.9999]
            },
            new FeatureScorerItem
            {
                Type = "F2", Channel = "H", X = 1090, Y = 552, W = 4, H = 1,
                IsCircular = false, Range = 1, Weight = 0.4793,
                RefHist = [0, 0, 0.0191, 0.9213, 0.0576, 0.002, 0, 0],
                ProbTable = [0, 0, 0, 0, 0, 0.0001, 0.0003, 0.0008, 0.0021, 0.0058, 0.0156, 0.0414, 0.1051, 0.2419, 0.4645, 0.7022, 0.865, 0.9457, 0.9793, 0.9923, 0.9972]
            },
            new FeatureScorerItem
            {
                Type = "F1", Channel = "H", X = 1105, Y = 564, W = 2, H = 3,
                IsCircular = true, Range = 360, RefVal = 349.1209, Weight = 0.7477,
                ProbTable = [0, 0, 0, 0, 0, 0, 0, 0.0001, 0.0002, 0.0007, 0.0018, 0.0049, 0.0133, 0.0353, 0.0905, 0.2129, 0.4237, 0.6665, 0.8446, 0.9366, 0.9757]
            },
            new FeatureScorerItem
            {
                Type = "F2", Channel = "V", X = 1095, Y = 572, W = 1, H = 4,
                IsCircular = false, Range = 1, Weight = 0.5165,
                RefHist = [0.9278, 0.0164, 0, 0, 0.0052, 0, 0.0121, 0.0384],
                ProbTable = [0, 0.0001, 0.0002, 0.0004, 0.0011, 0.003, 0.0082, 0.0221, 0.0578, 0.143, 0.3121, 0.5522, 0.7702, 0.9011, 0.9612, 0.9854, 0.9946, 0.998, 0.9993, 0.9997, 0.9999]
            },
            new FeatureScorerItem
            {
                Type = "F1", Channel = "H", X = 1105, Y = 572, W = 5, H = 4,
                IsCircular = true, Range = 360, RefVal = 351.1534, Weight = 0.7542,
                ProbTable = [0, 0, 0, 0, 0, 0, 0.0001, 0.0001, 0.0004, 0.0011, 0.0029, 0.0079, 0.0212, 0.0556, 0.138, 0.3032, 0.5419, 0.7628, 0.8973, 0.9596, 0.9848]
            },
        }
    };

    /// <summary>
    /// Determine whether the current puppet is in the red temperature state (feature score ≥ threshold).
    /// If the score is abnormal, the downgrade will return false and the battle will not be interrupted.
    /// </summary>
    private static bool IsOverheated(ImageRegion capture)
    {
        try
        {
            return ImageFeatureScorer.Score(_overheatModel, capture.SrcMat) >= OverheatThreshold;
        }
        catch (Exception e)
        {
            Logger.LogWarning("Abnormal red temperature status score: {Message}", e.Message);
            return false;
        }
    }

    /// <summary>
    /// Specialization rule: (action, role) → parameter condition (null=unconditional, only checking action + role will take effect)
    /// Combinations that are not in this dictionary are skipped directly and general logic is followed.
    /// </summary>
    private static readonly Dictionary<(string Action, string Character), Func<object, bool>?> SpecializedRules = new()
    {
        [("UseSkill", "Nasida")]   = args => args is ActionArgs { Hold: true },
        [("UseSkill", "Candice")]   = args => args is ActionArgs { Hold: true },
        [("Charge",   "Navelle")] = null,
        [("Charge",   "Chaska")]   = null,
        [("Charge",   "sandonie")]   = null,
    };

    /// <summary>
    /// Assign specialized logic based on actions and character names.
    /// If the current role has a corresponding specialized implementation, execute the specialized logic and return true (the caller should skip the general logic);
    /// Otherwise, false is returned and the caller performs common logic.
    /// </summary>
    /// <param name="runtime">The running environment used to perform specialized actions</param>
    /// <param name="avatar">The character who performed the action</param>
    /// <param name="action">Action name (such as "UseSkill", "Charge") </param>
    /// <param name="character">Character name (such as "Nasida")</param>
    /// <param name="args">Action parameter objects (such as UseSkillArgs, ChargeArgs) </param>
    /// <returns>true means it has been processed by specialization logic, false means no specialization logic </returns>
    public static bool ExecuteSpecializedAction(GameRuntime runtime, Avatar avatar, string action, string character, object args)
    {
        // Not in specialization rules → early exit
        if (!SpecializedRules.TryGetValue((action, character), out var condition)) return false;

        // Parameter conditions exist and are not met → exit early
        if (condition != null && !condition(args)) return false;

        switch (action)
        {
            case "UseSkill":
                return ExecuteUseSkillSpecialized(runtime, avatar, character);
            case "Charge":
                return ExecuteChargeSpecialized(runtime, avatar, character, ((ActionArgs)args).Ms);
            default:
                return false;
        }
    }

    /// <summary>
    /// UseSkill specialization dispatch
    /// </summary>
    private static bool ExecuteUseSkillSpecialized(GameRuntime runtime, Avatar avatar, string character)
    {
        switch (character)
        {
            // Nacida long press E: press and move the mouse to the right
            case "Nasida":
            {
                using (AvatarRecognition.BeginExclusiveOperation())
                {
                    InputHub.Foreground.SimulateAction(GIActions.ElementalSkill, KeyType.KeyDown);
                    runtime.Sleep(300, avatar.Ct);
                    for (int j = 0; j < 10; j++)
                    {
                        InputHub.Foreground.Mouse.MoveMouseBy(1000, 0);
                        runtime.Sleep(50);
                    }

                    runtime.Sleep(300);
                    InputHub.Foreground.SimulateAction(GIActions.ElementalSkill, KeyType.KeyUp);
                    return true;
                }
            }
            // Candice long press E: Fixed wait for 3 seconds
            case "Candice":
            {
                InputHub.Foreground.SimulateAction(GIActions.ElementalSkill, KeyType.KeyDown);
                Thread.Sleep(3000);
                InputHub.Foreground.SimulateAction(GIActions.ElementalSkill, KeyType.KeyUp);
                return true;
            }
            default:
                return false;
        }
    }

    /// <summary>
    /// Charge heavy hit specialization assignment
    /// </summary>
    private static bool ExecuteChargeSpecialized(GameRuntime runtime, Avatar avatar, string character, int ms)
    {
        switch (character)
        {
            // Navilet: Hold down the basic attack and rotate to the right
            case "Navelle":
            {
                using (AvatarRecognition.BeginExclusiveOperation())
                {
                    var dpi = runtime.SystemInfo.DpiScale;
                    InputHub.Foreground.SimulateAction(GIActions.NormalAttack, KeyType.KeyDown);
                    try
                    {
                        while (ms >= 0)
                        {
                            if (avatar.Ct is { IsCancellationRequested: true })
                            {
                                return true;
                            }

                            InputHub.Foreground.Mouse.MoveMouseBy((int)(1000 * dpi), 0);
                            ms -= 50;
                            runtime.Sleep(50);
                        }
                    }
                    finally
                    {
                        InputHub.Foreground.SimulateAction(GIActions.NormalAttack, KeyType.KeyUp);
                    }
                }
                return true;
            }
            // Chaska: Press and hold the basic attack to rotate in stages
            case "Chaska":
            {
                using (AvatarRecognition.BeginExclusiveOperation())
                {
                    var dpi = runtime.SystemInfo.DpiScale;
                    InputHub.Foreground.SimulateAction(GIActions.NormalAttack, KeyType.KeyDown);
                    try
                    {
                        int tick = -4;
                        while (ms >= 0)
                        {
                            if (avatar.Ct is { IsCancellationRequested: true })
                            {
                                return true;
                            }

                            const double lowspeed = 0.7, highspeed = 50;
                            double rateX, rateY;
                            if (tick < 3)
                            {
                                rateX = highspeed;
                                rateY = highspeed * 0.23;
                            }
                            else if (tick < 40)
                            {
                                rateX = lowspeed * 0.7;
                                rateY = 0;
                            }
                            else if (tick < 43)
                            {
                                rateX = highspeed;
                                rateY = highspeed * 0.4;
                            }
                            else if (tick < 70)
                            {
                                rateX = lowspeed * 0.9;
                                rateY = 0;
                            }
                            else if (tick < 73)
                            {
                                rateX = highspeed;
                                rateY = highspeed;
                            }
                            else
                            {
                                rateX = lowspeed;
                                rateY = 0;
                            }

                            InputHub.Foreground.Mouse.MoveMouseBy((int)(rateX * 50 * dpi), (int)(rateY * 50 * dpi));
                            tick = (tick + 1) % 100;
                            runtime.Sleep(25);
                            ms -= 25;
                        }

                        return true;
                    }
                    finally
                    {
                        InputHub.Foreground.SimulateAction(GIActions.NormalAttack, KeyType.KeyUp);
                    }
                }
            }
            // Sandonne: Press and hold basic attack + health bar/damage digital tracking via screenshot
            case "sandonie":
            {
                using (AvatarRecognition.BeginExclusiveOperation())
                {
                    var dpi = runtime.SystemInfo.DpiScale;
                    // Resource scaling
                    var assetScale = runtime.SystemInfo.AssetScale;
                    var visConfig = AvatarRecognition.GetVisualRecognitionConfig();
                    var frameIntervalMs = visConfig.TargetingDetectionInterval;
                    var drawResults = visConfig.DrawRecognitionResults;
                    var lockLostWaitTime = visConfig.LockLostWaitTime;

                    InputHub.Foreground.SimulateAction(GIActions.NormalAttack, KeyType.KeyDown);

                    DateTime? lastSeenTargetTime = null;
                    var startTime = DateTime.UtcNow;
                    var maxDurationMs = ms;
                    int overheatCount = 0;  // Red temperature continuous hit count
                    // Taken from the screenshot area, the screenshot has been released during the final cleanup, so it is saved separately.
                    IMaskWindowDrawingBoard drawingBoard = NullMaskWindowDrawingBoard.Instance;

                    try
                    {
                        while (!avatar.Ct.IsCancellationRequested && (DateTime.UtcNow - startTime).TotalMilliseconds < maxDurationMs)
                        {
                            using (var capture = runtime.CaptureToRectArea())
                            {
                                drawingBoard = capture.DrawingBoard;
                                // The red temperature will be detected after more than 3 seconds from the start of the heavy hit, and it will exit early after hitting 3 times in a row (1/3 → 2/3 → 3/3).
                                if ((DateTime.UtcNow - startTime).TotalSeconds >= 3)
                                {
                                    if (IsOverheated(capture))
                                    {
                                        overheatCount++;
                                        if (overheatCount >= 3)
                                        {
                                            Logger.LogInformation("Sandonne's heavy attack specialization: detect red temperature status 3 times in a row, exit early");
                                            break;
                                        }

                                        Logger.LogInformation("桑多涅重击特化：检测到红温状态 {OverheatCount}/3", overheatCount);
                                    }
                                    else
                                    {
                                        overheatCount = 0;
                                    }
                                }

                                int preAimX = (int)(capture.Width * 0.5);
                                int preAimY = (int)(capture.Height * (480.0 / 1080.0));

                                var bars = AvatarRecognition.FindBloodBars(runtime, capture);
                                var valid = bars.Where(b => b.x > (int)(200 * assetScale)).ToList();

                                var drawList = new System.Collections.Generic.List<MaskWindowDrawingShape>();

                                bool hasLegendaryBar = valid.Any(b => AvatarRecognition.IsLegendaryBar(b.x, b.y, assetScale));

                                if (valid.Count > 0 && !hasLegendaryBar)
                                {
                                    lastSeenTargetTime = DateTime.UtcNow;
                                    var nearest = valid.OrderBy(b => Math.Abs((b.x + b.width / 2) - preAimX) + Math.Abs((b.y + b.height / 2) - preAimY)).First();
                                    //Logger.LogInformation("Tracking health bar: clipping coordinates ({X},{Y}) size ({W}×{H})", nearest.x, nearest.y, nearest.width, nearest.height);
                                    var offsetX = (nearest.x + nearest.width / 2) - preAimX;
                                    var offsetY = (nearest.y + nearest.height / 2) - preAimY;
                                    InputHub.Foreground.Mouse.MoveMouseBy((int)(offsetX * 0.35 * dpi), (int)(offsetY * 0.25 * dpi));

                                    if (drawResults)
                                    {
                                        foreach (var b in valid)
                                        {
                                            var rect = new OpenCvSharp.Rect(b.x, b.y, b.width, b.height);
                                            if (b.x == nearest.x && b.y == nearest.y && b.width == nearest.width && b.height == nearest.height)
                                                drawList.Add(capture.ToMaskWindowDrawingRect(rect, _targetPen));
                                            else
                                                drawList.Add(capture.ToMaskWindowDrawingRect(rect));
                                        }
                                    }
                                }
                                else
                                {
                                    var damageResult = AvatarRecognition.FindDamageNumber(runtime, capture);
                                    if (damageResult.HasValue)
                                    {
                                        var (dcx, dcy, _, dx, dy, dw, dh) = damageResult.Value;
                                        lastSeenTargetTime = DateTime.UtcNow;
                                        var offsetX = dcx - preAimX;
                                        var offsetY = dcy - preAimY;
                                        InputHub.Foreground.Mouse.MoveMouseBy((int)(offsetX * 0.35 * dpi), (int)(offsetY * 0.25 * dpi));
                                        if (drawResults)
                                        {
                                            drawList.Add(capture.ToMaskWindowDrawingRect(
                                                new OpenCvSharp.Rect(dx, dy, dw, dh),
                                                _targetPen));
                                        }
                                    }

                                    if (!damageResult.HasValue)
                                    {

                                        if (!hasLegendaryBar && (DateTime.UtcNow - (lastSeenTargetTime ?? startTime)).TotalSeconds >= 1.5)
                                        {
                                            Logger.LogInformation("Sandonne's heavy attack specialization: If the target is not found for more than 1.5 seconds, exit early.");
                                            drawingBoard.Set("SandroneBloodBars", drawList);
                                            break;
                                        }

                                        if (!lastSeenTargetTime.HasValue || (DateTime.UtcNow - lastSeenTargetTime.Value).TotalSeconds >= lockLostWaitTime)
                                        {
                                            InputHub.Foreground.Mouse.MoveMouseBy((int)(1000 * dpi), 0);
                                        }
                                    }
                                }

                                drawingBoard.Set("SandroneBloodBars", drawList);
                            }

                            runtime.Sleep(frameIntervalMs);
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    finally
                    {
                        drawingBoard.Clear("SandroneBloodBars");
                        InputHub.Foreground.SimulateAction(GIActions.NormalAttack, KeyType.KeyUp);
                    }
                }

                return true;
            }
            default:
                return false;
        }
    }
}

/// <summary>
/// Specialized action parameters (which fields take effect are determined by the action type)
/// </summary>
/// <param name="Hold">UseSkill Whether to long press </param>
/// <param name="Ms">Charge Duration (ms) </param>
public sealed record ActionArgs(bool Hold = false, int Ms = 0);
