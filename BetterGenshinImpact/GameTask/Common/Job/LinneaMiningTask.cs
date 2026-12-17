using BetterGenshinImpact.Core.Input;
using System;
using System.IO;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recognition.ONNX;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.Core.Mask;
using Compunet.YoloSharp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using OpenCvSharp;
using Vanara.PInvoke;
using static BetterGenshinImpact.Core.Simulator.Extensions.SimulateKeyHelper;
using static BetterGenshinImpact.GameTask.Common.TaskControl;

namespace BetterGenshinImpact.GameTask.Common.Job;

/// <summary>
/// Linaya Mining
/// </summary>
public class LinneaMiningTask
{
    #region 配置参数

    // Cluster distance threshold (width-based scaling)
    private const double BaseClusterDistance = 400;
    // Baseline value of clustering area (standard ore area under 1920 width)
    private const double BaseClusterArea = 1800;
    // Alignment decision: Use expanded pixels around the target mineral box (width-based scaling)
    private const double BaseAlignmentExpansion = 3;
    // Screen edges ignore area width (width-based scaling)
    private const double BaseEdgeIgnore = 200;
    // Aiming mode X-axis sensitivity compensation coefficient
    private const double AimSensitivityFactorX = 0.45;
    // Aiming mode Y-axis sensitivity compensation coefficient
    private const double AimSensitivityFactorY = 0.80;
    // Detection confidence threshold
    private const float ConfidenceThreshold = 0.70f;
    // Cluster area difference ratio
    private const double AreaRatioThreshold = 4;
    // Left turn step size
    private const int LeftTurnStep = -250;
    // Maximum number of inner layer inspections
    private const int MaxInnerRetry = 7;
    // Default number of arrows
    public const int DefaultMineCount = 1;
    // Default maximum number of cycles
    public const int DefaultScanRounds = 1;
    // Element view refresh interval
    private const int ElementSightRefreshMs = 3000;

    #endregion

    private BgiYoloPredictor _predictor = null!;

    /// <summary>
    /// The operating environment used for this run
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Snapshot of input coordinate scaling at construction time
    /// </summary>
    private readonly double _dpi;

    /// <summary>
    /// Captures a proportional snapshot of the region width relative to 1920 when constructed
    /// </summary>
    private readonly double _widthScale;

    /// <summary>
    /// Captures a proportional snapshot of the region's height relative to 1080 when constructed
    /// </summary>
    private readonly double _heightScale;
    private readonly double ClusterDistanceThreshold;
    private readonly double EdgeIgnore;
    private readonly double AlignmentExpansion;

    private readonly int _scanRounds;
    private readonly int _mineCount;
    private readonly bool _preferRight;
    private int _debugIndex;

    /// <summary>
    /// Create a Lenaya mining task
    /// </summary>
    /// <param name="runtime">The operating environment used for this operation</param>
    /// <param name="scanRounds">Maximum number of cycles</param>
    /// <param name="mineCount">Number of arrows</param>
    public LinneaMiningTask(GameRuntime runtime, int scanRounds = DefaultScanRounds, int mineCount = DefaultMineCount)
    {
        _runtime = runtime;
        _dpi = runtime.SystemInfo.DpiScale;
        _widthScale = runtime.SystemInfo.CaptureAreaRect.Width / 1920.0;
        _heightScale = runtime.SystemInfo.CaptureAreaRect.Height / 1080.0;
        _scanRounds = scanRounds;
        _mineCount = mineCount;
        _preferRight = scanRounds > 1;
        ClusterDistanceThreshold = BaseClusterDistance * _widthScale;
        EdgeIgnore = BaseEdgeIgnore * _widthScale;
        AlignmentExpansion = BaseAlignmentExpansion * _widthScale;
    }

    public async Task Start(CancellationToken ct)
    {
        using var predictor = App.ServiceProvider.GetRequiredService<BgiOnnxFactory>()
            .CreateYoloPredictor(BgiOnnxModel.BgiMine);
        _predictor = predictor;
        var aimingModeEntered = false;
        try
        {
            // Logger.LogInformation("Start prospecting");

            InputHub.Foreground.Keyboard.KeyPress(GIActions.SwitchAimingMode.ToActionKey().ToVK());
            aimingModeEntered = true;
            await _runtime.Delay(400, ct);

            var minedCount = 0;

            for (var round = 0; round < _scanRounds && !ct.IsCancellationRequested; round++)
            {
                InputHub.Foreground.Mouse.MiddleButtonDown();
                await _runtime.Delay(1500, ct);
                _lastRefreshTime = Environment.TickCount64;

                var (cluster, centerX, centerY) = FindNearestMineralCluster();

                if (cluster != null)
                {
                    var (aligned, counted, compensateDx, compensateDy) = await AlignAndMine(cluster, centerX, centerY, ct);
                    if (aligned)
                    {
                        if (counted) minedCount++;
                        if (minedCount >= _mineCount) break;
                        continue;
                    }

                    InputHub.Foreground.Mouse.MiddleButtonUp();
                    await _runtime.Delay(300, ct);

                    if (compensateDx != 0 || compensateDy != 0)
                    {
                        InputHub.Foreground.Mouse.MiddleButtonDown();
                        await _runtime.Delay(1500, ct);
                        _lastRefreshTime = Environment.TickCount64;
                        InputHub.Foreground.Mouse.MoveMouseBy(-compensateDx, -compensateDy);
                        await _runtime.Delay(800, ct);
                        InputHub.Foreground.Mouse.MiddleButtonUp();
                        await _runtime.Delay(300, ct);
                    }

                    if (round < _scanRounds - 1)
                    {
                        InputHub.Foreground.Mouse.MoveMouseBy((int)(LeftTurnStep * _dpi * _widthScale), 0);
                        await _runtime.Delay(800, ct);
                    }
                    continue;
                }

                InputHub.Foreground.Mouse.MiddleButtonUp();
                await _runtime.Delay(300, ct);

                if (round < _scanRounds - 1)
                {
                    InputHub.Foreground.Mouse.MoveMouseBy((int)(LeftTurnStep * _dpi * _widthScale), 0);
                }
                await _runtime.Delay(800, ct);
            }

            InputHub.Foreground.Keyboard.KeyPress(GIActions.SwitchAimingMode.ToActionKey().ToVK());
            aimingModeEntered = false;
        }
        catch (OperationCanceledException)
        {
            Logger.LogInformation("Cancel mining");
        }
        catch (Exception e)
        {
            Logger.LogError("Mining exception: {Msg}", e.Message);
        }
        finally
        {
            if (aimingModeEntered)
            {
                InputHub.Foreground.Keyboard.KeyPress(GIActions.SwitchAimingMode.ToActionKey().ToVK());
            }

            InputHub.Foreground.Mouse.MiddleButtonUp();
            _runtime.MaskWindowDrawingBoard.ClearAll();
        }
    }

    private long _lastRefreshTime;

    private async Task<(bool aligned, bool counted, int compensateDx, int compensateDy)> AlignAndMine(
        MineralCluster cluster, double centerX, double centerY, CancellationToken ct)
    {
        var totalDx = 0;
        var totalDy = 0;
        var hadResult = true;

        for (var retry = 0; retry < MaxInnerRetry && !ct.IsCancellationRequested; retry++)
        {
            if (Environment.TickCount64 - _lastRefreshTime >= ElementSightRefreshMs)
            {
                InputHub.Foreground.Mouse.MiddleButtonUp();
                await _runtime.Delay(100, ct);
                InputHub.Foreground.Mouse.MiddleButtonDown();
                await _runtime.Delay(1500, ct);
                _lastRefreshTime = Environment.TickCount64;
            }

            var offsetX = cluster.TargetX - centerX;
            var offsetY = cluster.TargetY - centerY;

            var isLast = retry == MaxInnerRetry - 1;
            var isAligned = Math.Abs(offsetX) <= (cluster.TargetWidth + AlignmentExpansion * 2) / 2
                         && Math.Abs(offsetY) <= (cluster.TargetHeight + AlignmentExpansion * 2) / 2;
            // When all the previous loops are successfully detected, the shot will be fired once without being included in the total number of times.
            if (isAligned || (isLast && hadResult))
            {
                InputHub.Foreground.Mouse.MiddleButtonUp();
                await _runtime.Delay(300, ct);
                Logger.LogInformation("Start mining");
                await Mine(ct, totalDy < 0);
                return (true, isAligned, 0, 0);
            }

            var mouseDx = (int)(offsetX * _dpi * AimSensitivityFactorX / _widthScale);
            var mouseDy = (int)(offsetY * _dpi * AimSensitivityFactorY / _heightScale);
            InputHub.Foreground.Mouse.MoveMouseBy(mouseDx, mouseDy);
            totalDx += mouseDx;
            totalDy += mouseDy;
            await _runtime.Delay(150, ct);

            (cluster, centerX, centerY) = FindNearestMineralCluster();
            if (cluster == null)
            {
                hadResult = false;
                return (false, false, totalDx, totalDy);
            }
        }

        return (false, false, totalDx, totalDy);
    }

    /// <summary>
    /// Perform mining operations
    /// </summary>
    private async Task Mine(CancellationToken ct, bool compensateUp)
    {
        if (compensateUp)
        {
            InputHub.Foreground.Mouse.MoveMouseBy(0, -25);
            await _runtime.Delay(10, ct);
        }
        InputHub.Foreground.Mouse.LeftButtonClick();
        await _runtime.Delay(2000, ct);
    }

    private void SaveDebugImage(Mat mat)
    {
        var debugDir = Path.Combine(Global.Absolute("log"), "DebugMine");
        if (!Directory.Exists(debugDir))
        {
            Directory.CreateDirectory(debugDir);
        }
        else
        {
            _debugIndex = Directory.GetFiles(debugDir, "detect_*.png")
                .Select(f => Path.GetFileNameWithoutExtension(f).Replace("detect_", ""))
                .Where(n => int.TryParse(n, out _))
                .Select(int.Parse)
                .DefaultIfEmpty(-1)
                .Max() + 1;
        }
        Cv2.ImWrite(Path.Combine(debugDir, $"detect_{_debugIndex++:D3}.png"), mat);
    }

    /// <summary>
    /// Detects minerals and returns the cluster closest to the center of the screen
    /// </summary>
    private (MineralCluster? cluster, double centerX, double centerY) FindNearestMineralCluster()
    {
        var systemInfo = _runtime.SystemInfo;
        var capture = _runtime.Capture;
        var image = CaptureGameImage(capture);
        var ra = systemInfo.DesktopRectArea.Derive(image, systemInfo.CaptureAreaRect.X, systemInfo.CaptureAreaRect.Y);

        // SaveDebugImage(ra.SrcMat);

        var rawResult = _predictor.Predictor.Detect(ra.CacheImage);

        var centerX = ra.CacheImage.Width / 2.0;
        var centerY = ra.CacheImage.Height / 2.0;

        var oreBoxes = rawResult
            .Where(box => box.Name.Name is "ore" && box.Confidence >= ConfidenceThreshold)
            .Select(box => new Rect(
                (int)box.Bounds.X,
                (int)box.Bounds.Y,
                (int)box.Bounds.Width,
                (int)box.Bounds.Height))
            .ToList();

        // picture frame
        var drawList = oreBoxes.Select(r => ra.ToMaskWindowDrawingRect(r)).ToList();
        ra.DrawingBoard.Set("BgiMine", drawList);

        if (oreBoxes.Count == 0)
        {
            ra.DrawingBoard.Clear("MiningCluster");
            return (null, centerX, centerY);
        }

        var clusters = ClusterMinerals(oreBoxes);

        // Draw clustering target mineral box
        var expansion = (int)AlignmentExpansion;
        var clusterDrawList = clusters.Select(c =>
        {
            var mark = new Rect((int)(c.TargetX - c.TargetWidth / 2) - expansion, (int)(c.TargetY - c.TargetHeight / 2) - expansion,
                (int)c.TargetWidth + expansion * 2, (int)c.TargetHeight + expansion * 2);
            return ra.ToMaskWindowDrawingRect(mark, new Pen(Color.DodgerBlue, 2));
        }).ToList();
        ra.DrawingBoard.Set("MiningCluster", clusterDrawList);

        // Ignore screen edge clustering and only take effect when clustering exists in the middle area
        var imgW = ra.CacheImage.Width;
        var imgH = ra.CacheImage.Height;
        var centerClusters = clusters
            .Where(c => c.CenterX >= EdgeIgnore && c.CenterX <= imgW - EdgeIgnore
                        && c.CenterY >= EdgeIgnore && c.CenterY <= imgH - EdgeIgnore)
            .ToList();
        var candidates = centerClusters.Count > 0 ? centerClusters : clusters;

        var nearest = candidates
            .OrderBy(c => Math.Pow(c.CenterX - centerX, 2) + Math.Pow(c.CenterY - centerY, 2))
            .First();
        return (nearest, centerX, centerY);
    }

    /// <summary>
    /// Greedy clustering: Detection frames whose distance is less than the threshold are classified into the same cluster, and the threshold is dynamically scaled according to the element area.
    /// </summary>
    private List<MineralCluster> ClusterMinerals(List<Rect> rects)
    {
        if (rects.Count == 0) return [];

        var refArea = BaseClusterArea * _widthScale * _widthScale;
        var clusters = new List<MineralCluster>();

        foreach (var rect in rects)
        {
            var cx = rect.X + rect.Width / 2.0;
            var cy = rect.Y + rect.Height / 2.0;

            MineralCluster? nearest = null;
            double nearestDist = double.MaxValue;

            foreach (var cluster in clusters)
            {
                var dist = Math.Sqrt(Math.Pow(cx - cluster.CenterX, 2) + Math.Pow(cy - cluster.CenterY, 2));
                if (dist < nearestDist)
                {
                    nearestDist = dist;
                    nearest = cluster;
                }
            }

            if (nearest != null)
            {
                var clusterAvgArea = nearest.Rects.Average(r => (double)r.Width * r.Height);
                var rectArea = (double)rect.Width * rect.Height;
                var combinedAvg = (clusterAvgArea * nearest.Rects.Count + rectArea) / (nearest.Rects.Count + 1);
                var effectiveThreshold = ClusterDistanceThreshold * Math.Sqrt(combinedAvg / Math.Max(1, refArea));

                if (nearestDist < effectiveThreshold && nearest.TryAddRect(rect))
                {
                    continue;
                }
            }

            clusters.Add(new MineralCluster(rect, AreaRatioThreshold, _preferRight));
        }

        return clusters;
    }
}

/// <summary>
/// Mineral clustering maintains a group of detection frames and centroids of similar minerals
/// </summary>
public class MineralCluster
{
    public List<Rect> Rects { get; } = new();
    public double CenterX { get; private set; }
    public double CenterY { get; private set; }
    public double TargetX { get; private set; }
    public double TargetY { get; private set; }
    public double TargetWidth { get; private set; }
    public double TargetHeight { get; private set; }

    public MineralCluster(Rect firstRect, double areaRatioThreshold = 5, bool preferRight = true)
    {
        AreaRatioThreshold = areaRatioThreshold;
        PreferRight = preferRight;
        Rects.Add(firstRect);
        RecalculateCenter();
    }

    private readonly double AreaRatioThreshold;
    private readonly bool PreferRight;

    public bool TryAddRect(Rect rect)
    {
        var avgArea = Rects.Average(r => (double)r.Width * r.Height);
        var newArea = (double)rect.Width * rect.Height;
        if (newArea > avgArea * AreaRatioThreshold || newArea < avgArea / AreaRatioThreshold) return false;
        Rects.Add(rect);
        RecalculateCenter();
        return true;
    }

    private void RecalculateCenter()
    {
        CenterX = Rects.Average(r => r.X + r.Width / 2.0);
        CenterY = Rects.Average(r => r.Y + r.Height / 2.0);

        var sorted = Rects
            .Select(r => (cx: r.X + r.Width / 2.0, cy: r.Y + r.Height / 2.0,
                dist: Math.Pow(r.X + r.Width / 2.0 - CenterX, 2) + Math.Pow(r.Y + r.Height / 2.0 - CenterY, 2),
                w: (double)r.Width, h: (double)r.Height))
            .OrderBy(t => t.dist)
            .ToList();

        (double cx, double cy, double dist, double w, double h) target;
        if (PreferRight && sorted.Count >= 2)
        {
            // When rotating in multiple rounds: take the right one among the two most recent ones to offset the left turn offset.
            target = sorted.Take(2).OrderByDescending(t => t.cx).First();
        }
        else
        {
            // In a single round: directly choose the nearest one
            target = sorted.First();
        }

        TargetX = target.cx;
        TargetY = target.cy;
        TargetWidth = target.w;
        TargetHeight = target.h;
    }
}
