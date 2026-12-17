using System;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Recognition.OpenCv;
using BetterGenshinImpact.GameTask.AutoPathing;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.GameTask.Common.Map.Maps;
using BetterGenshinImpact.GameTask.Common.Map.Maps.Base;
using BetterGenshinImpact.GameTask.Common.Map.Maps.Layer;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Mask;
using BetterGenshinImpact.Core.Recognition.OpenCv.TemplateMatch;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Helpers;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using Rect = System.Windows.Rect;

namespace BetterGenshinImpact.GameTask.MapMask;

/// <summary>
/// map mask trigger
/// </summary>
public class MapMaskTrigger : ITaskTrigger
{
    private readonly ILogger<MapMaskTrigger> _logger = App.GetLogger<MapMaskTrigger>();

    public string Name => "Map Overlay";
    public bool IsEnabledByConfig => _maskConfig.Enabled;
    public int Priority => 1; // low priority
    public bool IsExclusive => false;

    public bool SupportsGameUiCategory(GameUiCategory category) =>
        category is GameUiCategory.BigMap or GameUiCategory.Unknown;

    /// <summary>
    /// The running environment to which this trigger belongs. Only borrow the mask singleton (MaskWindowMapState), and use IsStopping to determine whether the background result is invalid.
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Configure root
    /// </summary>
    private readonly AllConfig _config;

    /// <summary>
    /// Map mask configuration
    /// </summary>
    private readonly MapMaskConfig _maskConfig;

    private readonly string _mapMatchingMethod;

    private readonly TemplateMatchStabilityDetector _detector = new();

    private DateTime _prevExecute = DateTime.MinValue;

    // Number of consecutive image stabilization times
    private int _stableCount = 0;

    private ISceneMap _teyvatMap => MapManager.GetMap(MapTypes.Teyvat, _mapMatchingMethod);
    private OpenCvSharp.Rect _prevRect = default;
    private readonly object _prevRectLock = new();

    private const int RectDebounceThreshold = 3;

    private readonly NavigationInstance _navigationInstance = new();

    /// <summary>
    /// Create a map mask trigger
    /// </summary>
    /// <param name="runtime">The running environment to which this trigger belongs</param>
    /// <param name="config">Configure root </param>
    public MapMaskTrigger(GameRuntime runtime, AllConfig config)
    {
        _runtime = runtime;
        _config = config;
        _maskConfig = config.MapMaskConfig;
        _mapMatchingMethod = config.PathingConditionConfig.MapMatchingMethod;
    }


    private sealed class ComputeWorkItem : IDisposable
    {
        public required string MapMatchingMethod { get; init; }
        public Mat? Mat { get; set; }

        public void Dispose()
        {
            Mat?.Dispose();
            Mat = null;
        }
    }

    private ComputeWorkItem? _pendingBigMapCompute;
    private int _bigMapWorkerRunning;
    private ComputeWorkItem? _pendingMiniMapCompute;
    private int _miniMapWorkerRunning;

    /// <summary>
    /// Is it enabled? The background computation thread and UI thread accordingly discard results that arrived after they were deactivated.
    /// </summary>
    private volatile bool _active;

    public void OnEnabled(object? options)
    {
        _active = true;
    }

    /// <summary>
    /// When disabled, frames to be calculated are discarded and points on the mask are hidden.
    /// </summary>
    public void OnDisabled()
    {
        _active = false;

        var pendingBigMapCompute = Interlocked.Exchange(ref _pendingBigMapCompute, null);
        pendingBigMapCompute?.Dispose();
        var pendingMiniMapCompute = Interlocked.Exchange(ref _pendingMiniMapCompute, null);
        pendingMiniMapCompute?.Dispose();

        // The retired trigger may not receive the deactivation callback until the first frame of the next session. Here, only the borrowed map state singleton is cleared.
        // No screenshot, input or window is used; GameRuntimeService is also reset when unbinding
        _runtime.MaskWindowMapState.Reset();
    }

    /// <summary>
    /// Receive the screenshot content of each frame and drive the asynchronous positioning and UI update of the big map/small map
    /// </summary>
    /// <param name="content">Captured screen content</param>
    public void OnCapture(CaptureContent content)
    {
        if ((DateTime.Now - _prevExecute).TotalMilliseconds <= 50)
        {
            return;
        }

        _prevExecute = DateTime.Now;

        try
        {
            var region = content.CaptureRectArea;
            var inBigMapUi = content.CurrentGameUiCategory == GameUiCategory.BigMap || Bv.IsInBigMapUi(region);
            var mapMatchingMethod = _config.PathingConditionConfig.MapMatchingMethod;
            Rect? miniMapViewport = null;

            if (inBigMapUi)
            {
                if (_detector.IsStable(region.CacheGreyMat))
                {
                    _stableCount++;
                    if (_stableCount >= 20)
                    {
                        _stableCount = 0;
                    }
                }
                else
                {
                    _stableCount = 0;
                }

                if (_stableCount == 0)
                {
                    var greyMat = region.CacheGreyMat.Clone();
                    EnqueueBigMapCompute(new ComputeWorkItem
                    {
                        MapMatchingMethod = mapMatchingMethod,
                        Mat = greyMat
                    });
                }
            }
            else
            {
                // Display mini map on main interface
                if (_maskConfig.MiniMapMaskEnabled)
                {
                    if (Bv.IsInMainUi(region))
                    {
                        var srcMat = region.SrcMat.Clone();
                        EnqueueMiniMapCompute(new ComputeWorkItem
                        {
                            MapMatchingMethod = mapMatchingMethod,
                            Mat = srcMat
                        });

                        // Automatically record paths
                        if (_maskConfig.PathAutoRecordEnabled)
                        {
                            // ...
                        }
                    }
                    else
                    {
                        miniMapViewport = new Rect(0, 0, 0, 0);
                    }
                }

                lock (_prevRectLock)
                {
                    _prevRect = default;
                }
            }

            PublishMapState(isInBigMap: inBigMapUi, miniMapViewport: miniMapViewport);
        }
        catch (Exception e)
        {
            _logger.LogDebug(e, "An exception occurred during real-time map positioning");
        }
    }

    /// <summary>
    /// Join the team for large map positioning calculation, and only retain the currently executing and latest tasks
    /// </summary>
    /// <param name="workItem">Computing task</param>
    private void EnqueueBigMapCompute(ComputeWorkItem workItem)
    {
        var previous = Interlocked.Exchange(ref _pendingBigMapCompute, workItem);
        previous?.Dispose();

        if (Interlocked.Exchange(ref _bigMapWorkerRunning, 1) == 0)
        {
            _ = Task.Run(BigMapWorkerLoop);
        }
    }

    /// <summary>
    /// Calculate the positioning of the small map when joining the team, and only retain the currently executing and latest tasks
    /// </summary>
    /// <param name="workItem">Computing task</param>
    private void EnqueueMiniMapCompute(ComputeWorkItem workItem)
    {
        var previous = Interlocked.Exchange(ref _pendingMiniMapCompute, workItem);
        previous?.Dispose();

        if (Interlocked.Exchange(ref _miniMapWorkerRunning, 1) == 0)
        {
            _ = Task.Run(MiniMapWorkerLoop);
        }
    }

    /// <summary>
    /// Large map calculation worker thread loop
    /// </summary>
    private void BigMapWorkerLoop()
    {
        while (true)
        {
            var workItem = Interlocked.Exchange(ref _pendingBigMapCompute, null);
            if (workItem == null)
            {
                Interlocked.Exchange(ref _bigMapWorkerRunning, 0);
                if (Volatile.Read(ref _pendingBigMapCompute) != null && Interlocked.Exchange(ref _bigMapWorkerRunning, 1) == 0)
                {
                    continue;
                }

                return;
            }

            try
            {
                ProcessBigMapCompute(workItem);
            }
            catch (Exception e)
            {
                _logger.LogDebug(e, "Exception occurred during asynchronous calculation of map mask");
            }
            finally
            {
                workItem.Dispose();
            }
        }
    }

    /// <summary>
    /// Minimap calculation worker thread loop
    /// </summary>
    private void MiniMapWorkerLoop()
    {
        while (true)
        {
            var workItem = Interlocked.Exchange(ref _pendingMiniMapCompute, null);
            if (workItem == null)
            {
                Interlocked.Exchange(ref _miniMapWorkerRunning, 0);
                if (Volatile.Read(ref _pendingMiniMapCompute) != null && Interlocked.Exchange(ref _miniMapWorkerRunning, 1) == 0)
                {
                    continue;
                }

                return;
            }

            try
            {
                ProcessMiniMapCompute(workItem);
            }
            catch (Exception e)
            {
                _logger.LogDebug(e, "Exception occurred during asynchronous calculation of map mask");
            }
            finally
            {
                workItem.Dispose();
            }
        }
    }

    /// <summary>
    /// Perform large map positioning calculations and produce UI updates
    /// </summary>
    /// <param name="workItem">Computing task</param>
    private void ProcessBigMapCompute(ComputeWorkItem workItem)
    {
        if (workItem.Mat == null)
        {
            return;
        }

        OpenCvSharp.Rect prevRect;
        lock (_prevRectLock)
        {
            prevRect = _prevRect;
        }

        var sceneMap = (SceneBaseMap)MapManager.GetMap(MapTypes.Teyvat, workItem.MapMatchingMethod);
        var rect256 = BigMapTeyvat256Layer.GetInstance(sceneMap).GetBigMapRect(workItem.Mat, prevRect);
        if (rect256 != default)
        {
            if (rect256 is { Width: < 50, Height: < 40 } || rect256 is { Width: > 3000, Height: > 1800 })
            {
                lock (_prevRectLock)
                {
                    _prevRect = default;
                }
                return;
            }

            lock (_prevRectLock)
            {
                _prevRect = rect256;
            }
        }

        const int s = TeyvatMap.BigMap256ScaleTo2048;
        var rect2048 = new Rect(rect256.X * s, rect256.Y * s, rect256.Width * s, rect256.Height * s);
        PublishMapState(bigMapViewport: rect2048);
    }

    /// <summary>
    /// Perform minimap positioning calculations and produce UI updates
    /// </summary>
    /// <param name="workItem">Computing task</param>
    private void ProcessMiniMapCompute(ComputeWorkItem workItem)
    {
        if (workItem.Mat == null)
        {
            return;
        }

        using var imageRegion = new ImageRegion(workItem.Mat, 0, 0);
        workItem.Mat = null;

        // The mask will continue to receive new frames. If all classified partitions fail to match, wait for the next frame and do not perform full-image matching that takes several seconds.
        _navigationInstance.GetPositionStable(imageRegion, nameof(MapTypes.Teyvat), workItem.MapMatchingMethod, out var result, allowFullSearch: false);
        if (result != null)
        {
            var sceneMap = MapManager.GetMap(MapTypes.Teyvat, workItem.MapMatchingMethod);
            PublishMapState(miniMapViewport: CreateMiniMapViewport(result, sceneMap));
        }
        else
        {
            PublishMapState(miniMapViewport: new Rect(0, 0, 0, 0));
        }
    }

    /// <summary>Convert the minimap positioning center and display range to the scene's native image viewport. </summary>
    internal static Rect CreateMiniMapViewport(MiniMapMatchResult result, ISceneMap map)
    {
        // Convert preprocessed enlarged minimap pixels to game units based on the success layer's ratio.
        var layerScale = result.LayerScale ?? 1;
        var worldUnitsPerScreenPixel = (double)MiniMapMatchConfig.ExactSize / MiniMapMatchConfig.OriginalSize / layerScale;

        // Reuse map coordinate transformation to obtain the native base image pixels corresponding to each game unit.
        var origin = map.ConvertGenshinMapCoordinatesToImageCoordinates(new Point2f(0, 0));
        var unit = map.ConvertGenshinMapCoordinatesToImageCoordinates(new Point2f(1, 0));
        var size = MapAssets.MimiMapRect1080P.Width * worldUnitsPerScreenPixel * Math.Abs(unit.X - origin.X);
        var center = result.ImagePosition;
        return new Rect(center.X - size / 2, center.Y - size / 2, size, size);
    }

    /// <summary>
    /// Write the map point status in the mask window. Called by any thread, return immediately; multiple writes are merged by fields by the state object,
    /// The mask window sides are merged and then refreshed in the UI thread.
    /// </summary>
    private void PublishMapState(bool? isInBigMap = null, Rect? bigMapViewport = null, Rect? miniMapViewport = null)
    {
        // The background positioning thread may not be completed until the running environment is stopped. At this time, the result has been invalidated and discarded directly (the status has been reset by GameRuntimeService when unbinding)
        if (_runtime.IsStopping)
        {
            return;
        }

        var mapState = _runtime.MaskWindowMapState;

        if (!_active)
        {
            mapState.Reset();
            return;
        }

        mapState.Update(isInBigMap, bigMapViewport, miniMapViewport);
    }
}
