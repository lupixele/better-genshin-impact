using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.Core.Recognition.OpenCv;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Service;
using BetterGenshinImpact.Core.Mask;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static BetterGenshinImpact.GameTask.Common.TaskControl;
using AutoFightParam = BetterGenshinImpact.GameTask.AutoFight.AutoFightParam;

namespace BetterGenshinImpact.GameTask.AutoFight.Model;

/// <summary>
/// In-fight visual recognition configuration (obtained from AutoFightParam or global configuration set)
/// </summary>
public sealed record VisualRecognitionConfig(
    int TargetingDetectionInterval = 50,
    bool DrawRecognitionResults = true,
    double LockLostWaitTime = 0.5,
    DamageNumberRecognitionMode DamageNumberRecognitionMode = DamageNumberRecognitionMode.Color);

/// <summary>
/// General tool functions related to combat recognition
/// </summary>
public static class AvatarRecognition
{
    /// <summary>
    /// the current fight's AutoFightParam (set by AutoFightTask/AutoFightJsonTask at the beginning of Start),
    /// Used to let <see cref="GetVisualRecognitionConfig"/> prioritize reading per-team configuration instead of global configuration.
    /// AsyncLocal is automatically passed along the async call chain, including background tasks created by <see cref="Task.Run"/>.
    /// </summary>
    private static readonly AsyncLocal<AutoFightParam?> _currentAutoFightParam = new();

    /// <summary>
    /// Shared brushes for enemy overlay target boxes (to avoid GDI+ handle jitters caused by creating a new Pen every frame)
    /// </summary>
    private static readonly System.Drawing.Pen _targetPen = new(System.Drawing.Color.LimeGreen, 2);

    /// <summary>
    /// Set the current combat parameters. Subsequent visual configuration reads will give priority to the values ​​in this parameter rather than the global configuration.
    /// Should be called at the beginning of Start, and <see cref="ClearCurrentAutoFightParam"/> cleanup should be called in the finally of Start.
    /// </summary>
    public static void SetCurrentAutoFightParam(AutoFightParam? param) => _currentAutoFightParam.Value = param;

    /// <summary>
    /// Clear the current combat parameters, and subsequent visual configuration will return to the global configuration.
    /// </summary>
    public static void ClearCurrentAutoFightParam() => _currentAutoFightParam.Value = null;

    /// <summary>
    /// Clear the legendary health bar tracking status. Should be called every time a new battle starts, to avoid the previous battle
    /// The accumulated threshold is misjudged as a legendary health bar on the normal health bar of a new battle.
    /// </summary>
    public static void ClearLegendaryBarTracker()
    {
        lock (_legendaryBarLock)
        {
            _legendaryBarTracker.Clear();
        }
    }

    /// <summary>
    /// Exclusive lock: Protect the mutual exclusion of "Check+MoveMouseBy" of continuous enemy search and BeginExclusiveOperation/Dispose of exclusive operations.
    /// Solve the check-then-act race condition of volatile bool.
    /// </summary>
    private static readonly object _seekLock = new();

    /// <summary>
    /// Continuous enemy search skip reference count: &gt;0 means that at least one exclusive perspective operation is in progress.
    /// The continuous enemy hunting loop should skip this frame. Support nested exclusive operations using reference counting.
    /// </summary>
    private static int _skipSeekCount;

    /// <summary>
    /// Start exclusive perspective operation (reference count +1, including lock to guarantee mutual exclusion).
    /// The returned <see cref="SkipSeekScope"/> automatically counts down when Dispose.
    /// Consumers should ensure exception safety through using statements.
    /// </summary>
    internal static SkipSeekScope BeginExclusiveOperation()
    {
        lock (_seekLock)
        {
            _skipSeekCount++;
        }
        return new SkipSeekScope();
    }

    /// <summary>
    /// Exclusive operating scope. Automatically decrement the exclusive count when Dispose (decreasing within the lock guarantees mutual exclusion).
    /// </summary>
    internal readonly struct SkipSeekScope : IDisposable
    {
        public void Dispose()
        {
            lock (_seekLock)
            {
                _skipSeekCount--;
            }
        }
    }

    /// <summary>
    /// Configure root. Static tool classes that do not have a creator can pass configuration and temporarily read the configuration root (see section 5 of task-context-removal.md)
    /// </summary>
    private static AllConfig Config => ConfigService.Config!;

    /// <summary>
    /// Legendary health bar dynamic tracking dictionary: (xBin, yBin) → Continuous occurrence count.
    /// x is binned with 5px granularity (the left coordinate of the legendary health bar is relatively stable), and y is binned with 2px granularity.
    /// Use different thresholds to determine legends layered by y:
    ///   y &lt; 100 → judge the legend for 2 consecutive frames
    ///   y 100-200 → 4 consecutive frames to determine the legend
    ///   y ≥ 200 → judge the legend for 10 consecutive frames
    /// </summary>
    private static readonly Dictionary<(int xBin, int yBin), int> _legendaryBarTracker = new();
    private static readonly object _legendaryBarLock = new();
    private const int LegendaryBarMaxCount = 10;

    /// <summary>
    /// Updated the dynamic tracking status of the legendary health bar.
    /// Continuously track the (x, y) of all health bars between frames, and mark them as legends if they appear continuously and reach the corresponding threshold.
    /// Allows 1-frame fault tolerance: when a frame does not appear, the count is decremented instead of cleared directly.
    /// </summary>
    private static void UpdateLegendaryBarTracker(IEnumerable<(int x, int y)> bars)
    {
        lock (_legendaryBarLock)
        {
            var currentBins = bars.Select(b => (xBin: b.x / 5 * 5, yBin: b.y / 2 * 2))
                                  .ToHashSet();

            // Exists: Increasingly (upper limit is the maximum threshold)
            foreach (var bin in currentBins)
            {
                if (_legendaryBarTracker.TryGetValue(bin, out var cnt))
                    _legendaryBarTracker[bin] = Math.Min(cnt + 1, LegendaryBarMaxCount);
                else
                    _legendaryBarTracker[bin] = 1;
            }

            // Does not exist: Decrement (1 frame tolerance), remove when zeroed
            foreach (var bin in _legendaryBarTracker.Keys.ToArray())
            {
                if (!currentBins.Contains(bin))
                {
                    _legendaryBarTracker[bin]--;
                    if (_legendaryBarTracker[bin] <= 0)
                        _legendaryBarTracker.Remove(bin);
                }
            }
        }
    }

    /// <summary>
    /// Determine whether the health bar at the specified (x, y) coordinate is a legendary health bar.
    /// y &lt; 100 will be judged as legendary for 2 consecutive frames; y 100-200 will be judged as legendary for 4 consecutive frames; y ≥ 200 will be judged as legendary for 10 consecutive frames.
    /// </summary>
    /// <param name="x">The left coordinate of the health bar</param>
    /// <param name="y">The top coordinate of the health bar</param>
    /// <param name="assetScale">The material scaling ratio of the screenshot where the health bar is located</param>
    public static bool IsLegendaryBar(int x, int y, double assetScale)
    {
        lock (_legendaryBarLock)
        {
            if (!_legendaryBarTracker.TryGetValue((x / 5 * 5, y / 2 * 2), out var cnt))
                return false;

            int threshold = y < (int)(100 * assetScale) ? 2
                          : y < (int)(200 * assetScale) ? 4
                          : 10;
            return cnt >= threshold;
        }
    }

    /// <summary>
    /// Detect the red blood bar in the screen (connected domain analysis)
    /// </summary>
    /// <param name="runtime">The running environment used for screenshots when no screenshots are passed in, and the material scaling ratio is also provided</param>
    /// <param name="existingCapture">Already have screenshots, the caller is responsible for releasing </param>
    public static List<(int x, int y, int width, int height)> FindBloodBars(GameRuntime runtime, ImageRegion? existingCapture = null)
    {
        var results = new List<(int x, int y, int width, int height)>();
        // Resource scaling
        var assetScale = runtime.SystemInfo.AssetScale;

        var selfCapture = existingCapture == null ? runtime.CaptureToRectArea() : null;
        using (selfCapture)
        {
            var image = existingCapture ?? selfCapture!;
            var bloodLower = new Scalar(255, 90, 90); // BGR red

            using var cropped = image.DeriveCrop(0, 0, (int)(1500 * assetScale), (int)(900 * assetScale));
            using Mat mask = OpenCvCommonHelper.Threshold(
                cropped.SrcMat, bloodLower);

            using Mat labels = new Mat();
            using Mat stats = new Mat();
            using Mat centroids = new Mat();

            int numLabels = Cv2.ConnectedComponentsWithStats(
                mask, labels, stats, centroids,
                connectivity: PixelConnectivity.Connectivity4, ltype: MatType.CV_32S);

            for (int i = 1; i < numLabels; i++)
            {
                using Mat row = stats.Row(i);
                if (row.GetArray(out int[] arr))
                {
                    int x = arr[0], y = arr[1], width = arr[2], height = arr[3];
                    results.Add((x, y, width, height));
                }
            }

            // Automatically update the dynamic tracking of legendary health bars (excluding the left UI area x<=200 to avoid red elements such as team avatars being mistakenly counted as legendary health bars)
            UpdateLegendaryBarTracker(results.Where(r => r.x > (int)(200 * assetScale)).Select(r => (r.x, r.y)));

            return results;
        }
    }

    /// <summary>
    /// Get visual recognition related configuration items.
    /// The caller obtains the configuration through this method instead of directly reading the global config, ensuring centralized management of configuration access.
    /// </summary>
    public static VisualRecognitionConfig GetVisualRecognitionConfig()
    {
        var param = _currentAutoFightParam.Value;
        if (param != null)
        {
            return new VisualRecognitionConfig(
                Math.Clamp(param.TargetingDetectionInterval, 1, 200),
                param.DrawRecognitionResults,
                param.LockLostWaitTime,
                param.DamageNumberRecognitionMode);
        }

        var config = Config.AutoFightConfig;
        return new VisualRecognitionConfig(
            Math.Clamp(config.TargetingDetectionInterval, 1, 200),
            config.DrawRecognitionResults,
            config.LockLostWaitTime,
            config.DamageNumberRecognitionMode);
    }

    /// <summary>
    /// Looks for damage numbers/reaction text based on the configured damage number recognition mode.
    ///   - Disabled: Return null directly
    ///   - Ocr: Use OCR recognition
    ///   - Color: Use color analysis to identify
    /// Configuration source:<see cref="GetVisualRecognitionConfig"/>
    /// </summary>
    /// <param name="runtime">The running environment used for screenshots when no screenshots are passed in, and the material scaling ratio is also provided</param>
    /// <param name="existingCapture">Already have screenshots, the caller is responsible for releasing </param>
    public static (int centerX, int centerY, string text, int x, int y, int width, int height)? FindDamageNumber(GameRuntime runtime, ImageRegion? existingCapture = null)
    {
        var mode = GetVisualRecognitionConfig().DamageNumberRecognitionMode;
        switch (mode)
        {
            case DamageNumberRecognitionMode.Disabled:
                return null;
            case DamageNumberRecognitionMode.Color:
                return FindDamageNumberByColor(runtime, existingCapture);
            case DamageNumberRecognitionMode.Ocr:
            default:
                return FindDamageNumberByOcr(runtime, existingCapture);
        }
    }

    /// <summary>
    /// OCR looks for damage numbers/reaction text as a tracking target (alternative enemy seeking).
    /// In the 450,240-1600,900 area OCR, filter conditions:
    ///   - Valid item 1: Exclude the first '+', remove non-digits and then pure numbers ≥4 digits
    ///   - Valid item 2: The text contains reaction keywords (immunity/evaporation/induction/crystallization/diffusion/bloom/freeze/overload/melt/burn/superconducting/intensification), skip digital filtering
    /// Weight the center coordinates by h²×number of text words, and return the valid item closest to the weighted center.
    /// </summary>
    private static (int centerX, int centerY, string text, int x, int y, int width, int height)? FindDamageNumberByOcr(GameRuntime runtime, ImageRegion? existingCapture = null)
    {
        // Resource scaling
        var assetScale = runtime.SystemInfo.AssetScale;
        var selfCapture = existingCapture == null ? runtime.CaptureToRectArea() : null;
        using (selfCapture)
        {
            var ra = existingCapture ?? selfCapture!;
            var ocrResults = ra.FindMulti(RecognitionObject.Ocr((int)(450 * assetScale), (int)(240 * assetScale), (int)(1150 * assetScale), (int)(660 * assetScale)));

            string[] reactionKeywords = ["immunity", "evaporation", "Induction", "crystallization", "diffusion", "bloom", "freeze", "overload", "melt", "combustion", "Superconducting", "intensify"];
            var validItems = new List<(int cx, int cy, int area, string text, int x, int y, int w, int h)>();

            foreach (var r in ocrResults)
            {
                var text = r.Text?.Trim();
                if (string.IsNullOrEmpty(text)) continue;

                // Valid item 2: reaction keyword (skip all filtering)
                if (reactionKeywords.Any(k => text.Contains(k)))
                {
                    validItems.Add((r.X + r.Width / 2, r.Y + r.Height / 2, r.Height * r.Height * text.Length, text, r.X, r.Y, r.Width, r.Height));
                    continue;
                }

                // Valid item 1: exclude '+' at the beginning
                if (text[0] == '+') continue;

                // Remove non-digits, pure numbers ≥4 digits
                var digits = new string(text.Where(char.IsDigit).ToArray());
                if (digits.Length >= 4)
                {
                    validItems.Add((r.X + r.Width / 2, r.Y + r.Height / 2, r.Height * r.Height * text.Length, text, r.X, r.Y, r.Width, r.Height));
                }
            }

            if (validItems.Count == 0) return null;

            int totalArea = validItems.Sum(i => i.area);
            if (totalArea == 0) return null;

            double avgX = (double)validItems.Sum(i => i.cx * i.area) / totalArea;
            double avgY = (double)validItems.Sum(i => i.cy * i.area) / totalArea;

            var closest = validItems.OrderBy(i => Math.Abs(i.cx - avgX) + Math.Abs(i.cy - avgY)).First();

            return (closest.cx, closest.cy, closest.text, closest.x, closest.y, closest.w, closest.h);
        }
    }

    /// <summary>
    /// Color analysis mode: Find pixels of fixed color in the 450,240-1600,900 area,
    /// After connected domain analysis, areas with a height less than 20 are discarded and the weighted center is returned.
    /// </summary>
    private static (int centerX, int centerY, string text, int x, int y, int width, int height)? FindDamageNumberByColor(GameRuntime runtime, ImageRegion? existingCapture = null)
    {
        // Resource scaling
        var assetScale = runtime.SystemInfo.AssetScale;
        var selfCapture = existingCapture == null ? runtime.CaptureToRectArea() : null;
        using (selfCapture)
        {
            var ra = existingCapture ?? selfCapture!;

            // Target color (RGB)
            Scalar[] targetColors =
            [
                new(225, 155, 255), // Ray #E19BFF
                new(153, 255, 255), // Ice #99FFFF
                new(51, 204, 255),  // Water #33CCFF
                new(102, 255, 204), // Wind #66FFCC
                new(255, 155, 0),   // Fire #FF9B00
                new(0, 234, 82),    // Grass #00EA52
                new(255, 204, 102), // Rock #FFCC66
            ];

            int roiX = (int)(450 * assetScale);
            int roiY = (int)(240 * assetScale);
            int roiW = (int)(1150 * assetScale);
            int roiH = (int)(660 * assetScale);

            using var cropped = ra.DeriveCrop(roiX, roiY, roiW, roiH);
            using var rgbMat = new Mat();
            Cv2.CvtColor(cropped.SrcMat, rgbMat, ColorConversionCodes.BGR2RGB);

            using var combinedMask = new Mat(cropped.SrcMat.Size(), MatType.CV_8UC1, Scalar.All(0));

            foreach (var color in targetColors)
            {
                using var mask = new Mat();
                Cv2.InRange(rgbMat, color, color, mask);
                Cv2.BitwiseOr(combinedMask, mask, combinedMask);
            }

            using var labels = new Mat();
            using var stats = new Mat();
            using var centroids = new Mat();
            var numLabels = Cv2.ConnectedComponentsWithStats(combinedMask, labels, stats, centroids,
                connectivity: PixelConnectivity.Connectivity4, ltype: MatType.CV_32S);

            if (numLabels <= 1) return null;

            var validItems = new List<(int cx, int cy, int area, int x, int y, int w, int h)>();
            for (int i = 1; i < numLabels; i++)
            {
                int x = stats.At<int>(i, (int)ConnectedComponentsTypes.Left);
                int y = stats.At<int>(i, (int)ConnectedComponentsTypes.Top);
                int width = stats.At<int>(i, (int)ConnectedComponentsTypes.Width);
                int height = stats.At<int>(i, (int)ConnectedComponentsTypes.Height);

                if (height < (int)(20 * assetScale)) continue;

                int area = stats.At<int>(i, (int)ConnectedComponentsTypes.Area);
                validItems.Add((x + width / 2 + roiX, y + height / 2 + roiY, area, x + roiX, y + roiY, width, height));
            }

            if (validItems.Count == 0) return null;

            int totalArea = validItems.Sum(i => i.area);
            if (totalArea == 0) return null;

            double avgX = (double)validItems.Sum(i => i.cx * i.area) / totalArea;
            double avgY = (double)validItems.Sum(i => i.cy * i.area) / totalArea;

            var closest = validItems.OrderBy(i => Math.Abs(i.cx - avgX) + Math.Abs(i.cy - avgY)).First();

            return (closest.cx, closest.cy, "", closest.x, closest.y, closest.w, closest.h);
        }
    }

    /// <summary>
    /// Continuous tracking loop during combat: Continuously try to face the enemy during combat.
    /// The main switch is controlled by the EnableCombatTargeting configuration item.
    /// This frame is skipped when SkipSeek is true (such as when some characters hit enemies hard).
    /// </summary>
    /// <param name="runtime">Screenshot and enter the operating environment used</param>
    /// <param name="ct">Cancel token</param>
    /// <param name="isFightEnd">Whether the battle is over (external flag, exit the loop when true) </param>
    public static async Task ContinuousTargetingLoopAsync(
        GameRuntime runtime,
        CancellationToken ct,
        Func<bool>? isFightEnd = null)
    {
        var dpi = runtime.SystemInfo.DpiScale;
        // Resource scaling
        var assetScale = runtime.SystemInfo.AssetScale;
        var visConfig = GetVisualRecognitionConfig();
        var frameIntervalMs = visConfig.TargetingDetectionInterval;
        var drawResults = visConfig.DrawRecognitionResults;
        var lockLostWaitTime = visConfig.LockLostWaitTime;
        DateTime? lastSeenTargetTime = null;  // The last time the target was found (null = never found)
        // Taken from the screenshot area, the screenshot has been released during the final cleanup, so it is saved separately.
        IMaskWindowDrawingBoard drawingBoard = NullMaskWindowDrawingBoard.Instance;

        try
        {
            while (!ct.IsCancellationRequested && !(isFightEnd?.Invoke() ?? false))
            {
                // Fast path: skip this round when exclusive count > 0 to avoid unnecessary screenshot overhead
                if (Volatile.Read(ref _skipSeekCount) > 0)
                {
                    await Task.Delay(frameIntervalMs, ct);
                    continue;
                }

                using (var capture = runtime.CaptureToRectArea())
                {
                    drawingBoard = capture.DrawingBoard;
                    int preAimX = (int)(capture.Width * 0.5);
                    int preAimY = (int)(capture.Height * (480.0 / 1080.0));

                    // Skip this round when not on the main interface (to avoid misoperations in menus/maps/dialogs, etc.; there is no Paimon icon in the upper left corner of the secret realm and it does not count as the main interface)
                    if (!Bv.IsInMainUi(capture) && !Bv.IsInDomain(capture))
                    {
                        await Task.Delay(frameIntervalMs, ct);
                        continue;
                    }

                    // 1. Health bar recognition: detect red blood bars and filter the left UI area (x > 200)
                    var bars = FindBloodBars(runtime, capture);
                    var valid = bars.Where(b => b.x > (int)(200 * assetScale)).ToList();

                    var drawList = new List<MaskWindowDrawingShape>();

                    bool hasLegendaryBar = valid.Any(b => IsLegendaryBar(b.x, b.y, assetScale));

                    // 2. Health bar tracking: When there is a valid normal health bar and no legend, move the mouse in the direction of the nearest health bar.
                    if (valid.Count > 0 && !hasLegendaryBar)
                    {
                        lastSeenTargetTime = DateTime.UtcNow;
                        var nearest = valid.OrderBy(b =>
                            Math.Abs((b.x + b.width / 2) - preAimX) +
                            Math.Abs((b.y + b.height / 2) - preAimY)).First();
                        var offsetX = (nearest.x + nearest.width / 2) - preAimX;
                        var offsetY = (nearest.y + nearest.height / 2) - preAimY;
                        lock (_seekLock)
                        {
                            if (_skipSeekCount > 0) continue;
                            InputHub.Foreground.Mouse.MoveMouseBy(
                                (int)(offsetX * 0.35 * dpi), (int)(offsetY * 0.25 * dpi));
                        }

                        // Overlay: thick green frame for the most recent health bar, thin red frames for the rest
                        if (drawResults)
                        {
                            foreach (var b in valid)
                            {
                                var rect = new OpenCvSharp.Rect(b.x, b.y, b.width, b.height);
                                bool isTarget = b.x == nearest.x && b.y == nearest.y &&
                                                b.width == nearest.width && b.height == nearest.height;
                                drawList.Add(capture.ToMaskWindowDrawingRect(rect,
                                    isTarget
                                        ? _targetPen
                                        : null));
                            }
                        }
                    }
                    else
                    {
                        // 3. Damage number tracking: When the health bar is invalid, try to locate it through the damage number/reaction text
                        var damageResult = FindDamageNumber(runtime, capture);
                        if (damageResult.HasValue)
                        {
                            var (dcx, dcy, _, dx, dy, dw, dh) = damageResult.Value;
                            lastSeenTargetTime = DateTime.UtcNow;
                            var offsetX = dcx - preAimX;
                            var offsetY = dcy - preAimY;
                            lock (_seekLock)
                            {
                                if (_skipSeekCount > 0) continue;
                                InputHub.Foreground.Mouse.MoveMouseBy(
                                    (int)(offsetX * 0.35 * dpi), (int)(offsetY * 0.25 * dpi));
                            }

                            // Overlay: Damage number area green box
                            if (drawResults)
                            {
                                drawList.Add(capture.ToMaskWindowDrawingRect(
                                    new OpenCvSharp.Rect(dx, dy, dw, dh),
                                    _targetPen));
                            }
                        }

                        // 4. Unlock rotation: When neither the health bar nor the damage number can be found, the angle of view will be rotated after unlocking and waiting.
                        if (!damageResult.HasValue)
                        {
                            // The target has never been found, or the unlocking wait time has elapsed since it was last found → Start spinning
                            if (!lastSeenTargetTime.HasValue ||
                                (DateTime.UtcNow - lastSeenTargetTime.Value).TotalSeconds >= lockLostWaitTime)
                            {
                                lock (_seekLock)
                                {
                                    if (_skipSeekCount > 0) continue;
                                    InputHub.Foreground.Mouse.MoveMouseBy((int)(250 * dpi), 0);
                                }
                            }
                        }
                    }

                    // Submit overlay
                    drawingBoard.Set("ContinuousTargeting", drawList);
                }

                // Wait according to the configured enemy detection interval
                await Task.Delay(frameIntervalMs, ct);
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            // Release all keys when exiting, click the middle button to return to the front view, and clear the overlay
            // Note: Use CancellationToken.None for the cleanup phase, because ct may have been canceled before that,
            // Using a canceled token will cause Task.Delay to throw an exception and skip the middle button reset and overlay cleanup.
            InputHub.ReleaseAll();
            await Task.Delay(50, CancellationToken.None);
            InputHub.Foreground.Mouse.MiddleButtonClick();
            drawingBoard.Clear("ContinuousTargeting");
        }
    }
}
