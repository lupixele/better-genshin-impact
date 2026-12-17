using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Platform.Wine;
using BetterGenshinImpact.Service.Interface;
using LibreHardwareMonitor.Hardware;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using BetterGenshinImpact.Service.Model;
using BetterGenshinImpact.Service.Model.OverlayMetric;

namespace BetterGenshinImpact.Service;

public sealed class OverlayMetricsService : IDisposable
{
    // The scheduler may report once every tens of milliseconds, and the mask text and hardware sensors are throttled separately to avoid high-frequency refreshes of the UI and LibreHardwareMonitor.
    private static readonly TimeSpan PublishInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan HardwareRefreshInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan GpuQueryResetInterval = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Statistics window for the number of skips: The mask shows the number of skips in the recent period.
    /// The window count is fixed instead of converting the rate according to the interval between two releases to avoid forcing the refresh interval to be too short and amplifying occasional skips into large values.
    /// </summary>
    private static readonly TimeSpan SkippedTickWindow = TimeSpan.FromSeconds(1);

    private readonly ILogger<OverlayMetricsService> _logger = App.GetLogger<OverlayMetricsService>();
    private readonly IConfigService? _configService = App.GetService<IConfigService>();
    private readonly object _locker = new();
    private readonly object _hardwareLocker = new();
    private readonly MaskWindowConfig? _maskWindowConfig;

    private Computer? _computer;
    private bool _hardwareInitialized;
    private bool _hardwareWarningLogged;
    private GameGpuUsageProvider? _gameGpuUsageProvider;
    private bool _gpuMetricsUnavailable;
    private bool _gpuWarningLogged;

    private double? _gameFps;
    private double? _processingCostMs;
    private double? _captureCostMs;
    private double? _cpuUsage;
    private double? _gpuUsage;
    private double? _memoryUsage;
    private double? _bgiCpuPercent;
    private TimeSpan _lastBgiCpuTime;
    private DateTime _lastBgiCpuSampleTime = DateTime.MinValue;

    /// <summary>
    /// The game window of the current running environment, reported by the scheduler; null when the screenshotter is not started
    /// </summary>
    private IGameWindow? _gameWindow;

    /// <summary>
    /// The time of each skipped schedule within the statistics window, and the quantity is taken after clearing expired items when publishing.
    /// </summary>
    private readonly Queue<DateTime> _skippedTickTimes = new();
    private DateTime _lastPublishTime = DateTime.MinValue;
    private DateTime _lastHardwareRefreshTime = DateTime.MinValue;

    // The numerical space (U+2007) used to occupy the numerical value has the same width as a number. After filling, the numerical width of each indicator remains the same.
    private const char FigureSpace = '\u2007';

    /// <summary>
    /// The maximum number of characters that each indicator value appears in. The numerical text is padded left according to this, so that the indicator bar will no longer shrink as the numerical value becomes shorter after being widened;
    /// Clear and recalculate when switching indicator bars or checking options.
    /// </summary>
    private readonly Dictionary<OverlayMetricItem, int> _maxValueLengths = new();

    public event EventHandler<OverlayMetricsSnapshot>? MetricsUpdated;

    public OverlayMetricsSnapshot CurrentSnapshot { get; private set; } = OverlayMetricsSnapshot.Empty;

    /// <summary>
    /// Cache of performance indicator mask switch, unified gating of all sampling entrances:
    /// When unchecked, no locking, no configuration reading, and no publishing are performed; switch changes are synchronized to this property via PropertyChanged.
    /// </summary>
    public bool IsEnabled { get; private set; }

    public OverlayMetricsService()
    {
        _maskWindowConfig = _configService?.Get().MaskWindowConfig;
        _maskWindowConfig?.EnsureOverlayMetricItems();
        IsEnabled = _maskWindowConfig?.ShowOverlayMetrics == true;
        if (_maskWindowConfig != null)
        {
            _maskWindowConfig.PropertyChanged += MaskWindowConfigOnPropertyChanged;
        }
    }

    public void UpdateGameFps(double fps)
    {
        if (!IsEnabled)
        {
            return;
        }

        lock (_locker)
        {
            _gameFps = fps;
        }

        TryPublish();
    }

    public void RecordSkippedTick()
    {
        if (!IsEnabled)
        {
            return;
        }

        lock (_locker)
        {
            _skippedTickTimes.Enqueue(DateTime.UtcNow);
        }

        TryPublish();
    }

    public void RecordDispatcherTick(double processingCostMs, double captureCostMs)
    {
        if (!IsEnabled)
        {
            return;
        }

        lock (_locker)
        {
            _processingCostMs = Smooth(_processingCostMs, processingCostMs);
            _captureCostMs = Smooth(_captureCostMs, captureCostMs);
        }

        TryPublish();
    }

    public void Refresh()
    {
        TryPublish(force: true);
    }

    private void MaskWindowConfigOnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MaskWindowConfig.ShowOverlayMetrics)
            or nameof(MaskWindowConfig.OverlayMetricItems))
        {
            SyncEnabledState();
            lock (_locker)
            {
                _maxValueLengths.Clear();
            }

            TryPublish(force: true, refreshHardware: false);
        }
    }

    private void SyncEnabledState()
    {
        var enabled = _maskWindowConfig?.ShowOverlayMetrics == true;
        if (IsEnabled == enabled)
        {
            return;
        }

        IsEnabled = enabled;
        if (!enabled)
        {
            // Clear the transient sampling value when closing, and naturally backfill it with new samples after reopening to avoid temporarily displaying old data before closing.
            lock (_locker)
            {
                _gameFps = null;
                _processingCostMs = null;
                _captureCostMs = null;
                _skippedTickTimes.Clear();
            }
        }
    }

    private void TryPublish(bool force = false, bool refreshHardware = true)
    {
        var allConfig = _configService?.Get();
        var config = allConfig?.MaskWindowConfig;
        if (allConfig == null || config == null)
        {
            return;
        }

        config.EnsureOverlayMetricItems();
        MaintainGpuMetricsLifecycle(config);
        var now = DateTime.UtcNow;
        // Even if real-time triggers run frequently, masks only need half a second to update; manual refreshes and configuration changes are synchronized immediately using force.
        if (!force && now - _lastPublishTime < PublishInterval)
        {
            return;
        }

        // Hardware sampling is relatively heavier and is refreshed on a second-by-second basis only when the user turns on the corresponding indicator.
        if (refreshHardware && ShouldRefreshHardware(config, now))
        {
            RefreshHardwareMetrics(config, now);
        }

        OverlayMetricsSnapshot snapshot;
        lock (_locker)
        {
            snapshot = BuildSnapshot(config, CountRecentSkippedTicks(now));
            CurrentSnapshot = snapshot;
            _lastPublishTime = now;
        }

        MetricsUpdated?.Invoke(this, snapshot);
    }

    private bool ShouldRefreshHardware(MaskWindowConfig config, DateTime now)
    {
        if (!config.ShowOverlayMetrics || !HardwareMetricsEnabled(config))
        {
            return false;
        }

        return now - _lastHardwareRefreshTime >= HardwareRefreshInterval;
    }

    private static bool HardwareMetricsEnabled(MaskWindowConfig config)
    {
        return config.IsOverlayMetricEnabled(OverlayMetricItem.CpuUsage)
               || config.IsOverlayMetricEnabled(OverlayMetricItem.GpuUsage)
               || config.IsOverlayMetricEnabled(OverlayMetricItem.MemoryUsage);
    }

    private void MaintainGpuMetricsLifecycle(MaskWindowConfig config)
    {
        if (config.ShowOverlayMetrics && config.IsOverlayMetricEnabled(OverlayMetricItem.GpuUsage))
        {
            return;
        }

        if (_gameGpuUsageProvider == null && !_gpuMetricsUnavailable)
        {
            return;
        }

        lock (_hardwareLocker)
        {
            ReleaseGpuUsageProvider(resetAvailability: true);
        }
    }

    private OverlayMetricsSnapshot BuildSnapshot(MaskWindowConfig config, int skippedTicks)
    {
        if (!config.ShowOverlayMetrics)
        {
            return OverlayMetricsSnapshot.Empty;
        }

        var triggerIntervalMs = _configService?.Get().TriggerInterval ?? 0;
        var items = new List<(OverlayMetricItem Item, OverlayMetricDisplayItem Display)>();
        AddMetric(items, config, triggerIntervalMs, OverlayMetricItem.GameFps, _gameFps, value => $"{value:0}");
        AddMetric(items, config, triggerIntervalMs, OverlayMetricItem.ProcessingCost, _processingCostMs, value => $"{value:0}ms");
        AddMetric(items, config, triggerIntervalMs, OverlayMetricItem.CaptureCost, _captureCostMs, value => $"{value:0}ms");
        // The units only use ASCII: the numerical font is a fixed-width English font, the Chinese unit will fall back to MiSans, and the width is inconsistent with other indicators.
        AddMetric(items, config, triggerIntervalMs, OverlayMetricItem.SkippedTicks, skippedTicks, value => $"{value:0}/s");
        AddMetric(items, config, triggerIntervalMs, OverlayMetricItem.GpuUsage, _gpuUsage, value => $"{value:0}%");
        AddMetric(items, config, triggerIntervalMs, OverlayMetricItem.CpuUsage, _cpuUsage, value => $"{value:0}%");
        AddMetric(items, config, triggerIntervalMs, OverlayMetricItem.MemoryUsage, _memoryUsage, value => $"{value:0}%");
        AddMetric(items, config, triggerIntervalMs, OverlayMetricItem.BgiMemoryUsage, GetBgiMemoryMb(), value => FormatMemory(value));
        AddMetric(items, config, triggerIntervalMs, OverlayMetricItem.BgiCpuUsage, GetBgiCpuPercent(), value => $"{value:F1}%");

        if (items.Count == 0)
        {
            return OverlayMetricsSnapshot.Empty;
        }

        // Aggregating by group (GroupBy preserves the order of first occurrence), with a separator in front of each group after the first.
        var groups = items
            .GroupBy(entry => OverlayMetricItemDefaults.GetGroup(entry.Item))
            .Select((group, index) => new OverlayMetricDisplayGroup(
                OverlayMetricItemDefaults.GetGroupName(group.Key),
                group.Select(entry => entry.Display).ToList(),
                index > 0))
            .ToList();
        return new OverlayMetricsSnapshot(groups);
    }

    private void AddMetric(List<(OverlayMetricItem Item, OverlayMetricDisplayItem Display)> items, MaskWindowConfig config,
        int triggerIntervalMs, OverlayMetricItem item, double? value, Func<double, string> formatter)
    {
        // If the sensor is unavailable or the value is not generated, skip it directly. The mask should not display N/A or empty space.
        if (!config.IsOverlayMetricEnabled(item) || value == null || double.IsNaN(value.Value) || double.IsInfinity(value.Value))
        {
            return;
        }

        // There is no way to predict the upper limit of the value. We can only remember the longest text that has ever appeared and fill it to the left: the indicator bar will only be expanded, not retracted, and the value will remain right-aligned.
        var text = formatter(value.Value);
        var maxLength = Math.Max(text.Length, _maxValueLengths.GetValueOrDefault(item));
        _maxValueLengths[item] = maxLength;

        var display = new OverlayMetricDisplayItem(OverlayMetricItemDefaults.GetOverlayName(item), text.PadLeft(maxLength, FigureSpace),
            GetLevel(item, value.Value, triggerIntervalMs));
        items.Add((item, display));
    }

    /// <summary>
    /// Calculate the alarm level of the indicator. Only indicators with clear judgment criteria are colored. The frame rate and BGI usage vary greatly due to user settings and are always considered normal.
    /// </summary>
    private static OverlayMetricLevel GetLevel(OverlayMetricItem item, double value, int triggerIntervalMs)
    {
        switch (item)
        {
            // The time-consuming indicator is based on the trigger interval: exceeding one interval will cause the next round to be skipped, and exceeding two intervals will be considered an exception.
            case OverlayMetricItem.ProcessingCost:
            case OverlayMetricItem.CaptureCost:
                if (triggerIntervalMs <= 0)
                {
                    return OverlayMetricLevel.Normal;
                }

                return value >= triggerIntervalMs * 2 ? OverlayMetricLevel.Critical
                    : value >= triggerIntervalMs ? OverlayMetricLevel.Warning
                    : OverlayMetricLevel.Normal;

            // If a skip occurs, it is a prompt. Skipping 5 times per second or more is considered abnormal.
            case OverlayMetricItem.SkippedTicks:
                return value >= 5 ? OverlayMetricLevel.Critical
                    : value >= 1 ? OverlayMetricLevel.Warning
                    : OverlayMetricLevel.Normal;

            // Prompt when the system hardware usage is close to full capacity.
            case OverlayMetricItem.CpuUsage:
            case OverlayMetricItem.GpuUsage:
            case OverlayMetricItem.MemoryUsage:
                return value >= 95 ? OverlayMetricLevel.Critical
                    : value >= 85 ? OverlayMetricLevel.Warning
                    : OverlayMetricLevel.Normal;

            default:
                return OverlayMetricLevel.Normal;
        }
    }

    /// <summary>
    /// Clear skip records outside the statistics window and return the number of skips in the latest window. The caller needs to hold _locker.
    /// </summary>
    private int CountRecentSkippedTicks(DateTime now)
    {
        var cutoff = now - SkippedTickWindow;
        while (_skippedTickTimes.Count > 0 && _skippedTickTimes.Peek() < cutoff)
        {
            _skippedTickTimes.Dequeue();
        }

        return _skippedTickTimes.Count;
    }

    private void RefreshHardwareMetrics(MaskWindowConfig config, DateTime now)
    {
        // Multiple TP Workers will enter this method concurrently (Timer trigger thread + script thread).
        // LibreHardwareMonitor sensor sampling is slow, use TryEnter to avoid queuing for locks;
        // If you can't grab it, it means that the previous round of sampling has not ended yet, so you can skip this round directly (second-level throttling, skipping has no impact).
        if (!Monitor.TryEnter(_hardwareLocker, 0))
        {
            return;
        }

        try
        {
            var previousRefreshTime = _lastHardwareRefreshTime;
            _lastHardwareRefreshTime = now;
            if (previousRefreshTime != DateTime.MinValue && now - previousRefreshTime > GpuQueryResetInterval)
            {
                // Re-establish the PDH baseline after hibernation or long pauses to avoid showing averages across long windows.
                ReleaseGpuUsageProvider(resetAvailability: true);
            }

            var cpuEnabled = config.IsOverlayMetricEnabled(OverlayMetricItem.CpuUsage);
            var gpuEnabled = config.IsOverlayMetricEnabled(OverlayMetricItem.GpuUsage);
            var memoryEnabled = config.IsOverlayMetricEnabled(OverlayMetricItem.MemoryUsage);

            double? cpuUsage = null;
            double? memoryUsage = null;
            if (cpuEnabled || memoryEnabled)
            {
                (cpuUsage, memoryUsage) = ReadSystemHardwareMetrics(cpuEnabled, memoryEnabled);
            }

            var gpuUsage = gpuEnabled ? ReadGameGpuUsage() : null;

            lock (_locker)
            {
                _cpuUsage = cpuEnabled ? cpuUsage : null;
                _gpuUsage = gpuEnabled ? gpuUsage : null;
                _memoryUsage = memoryEnabled ? memoryUsage : null;
            }
        }
        finally
        {
            Monitor.Exit(_hardwareLocker);
        }
    }

    private (double? CpuUsage, double? MemoryUsage) ReadSystemHardwareMetrics(bool cpuEnabled, bool memoryEnabled)
    {
        // LibreHardwareMonitor only keeps system CPU/memory samples; GPU is provided by PDH data attributed by game process.
        if (!EnsureHardwareInitialized())
        {
            return (null, null);
        }

        try
        {
            double? cpuUsage = null;
            double? memoryUsage = null;
            foreach (var hardware in _computer!.Hardware)
            {
                hardware.Update();
                foreach (var subHardware in hardware.SubHardware)
                {
                    subHardware.Update();
                }

                if (cpuEnabled && hardware.HardwareType == HardwareType.Cpu)
                {
                    cpuUsage = TryGetLoad(hardware, "CPU Total") ?? TryGetFirstSensorValue(hardware, SensorType.Load);
                }
                else if (memoryEnabled && hardware.HardwareType == HardwareType.Memory)
                {
                    memoryUsage = TryGetLoad(hardware, "Memory") ?? TryGetFirstSensorValue(hardware, SensorType.Load);
                }
            }

            return (cpuUsage, memoryUsage);
        }
        catch (Exception ex)
        {
            LogHardwareWarning(ex);
            return (null, null);
        }
    }

    private double? ReadGameGpuUsage()
    {
        if (WinePlatformAddon.IsRunningOnWine || _gpuMetricsUnavailable)
        {
            return null;
        }

        var gameProcessId = TryGetGameProcessId();
        if (gameProcessId == null)
        {
            ReleaseGpuUsageProvider(resetAvailability: true);
            return null;
        }

        try
        {
            _gameGpuUsageProvider ??= new GameGpuUsageProvider();
            return _gameGpuUsageProvider.Sample(gameProcessId.Value);
        }
        catch (Exception ex)
        {
            ReleaseGpuUsageProvider(resetAvailability: false);
            _gpuMetricsUnavailable = true;
            LogGpuWarning(ex);
            return null;
        }
    }

    /// <summary>
    /// Report the game window of the current running environment, which is called by the scheduler when starting and stopping scheduling; null is passed when the screenshotter stops.
    /// This service cannot be injected into GameRuntimeService: it is a construction parameter of the scheduler, and reverse dependency will form a DI loop.
    /// </summary>
    /// <param name="window">Game window, null when screenshotter is stopped</param>
    public void SetGameWindow(IGameWindow? window)
    {
        Volatile.Write(ref _gameWindow, window);
    }

    private int? TryGetGameProcessId()
    {
        try
        {
            var window = Volatile.Read(ref _gameWindow);
            if (window is not { IsAlive: true })
            {
                return null;
            }

            return window.ProcessId;
        }
        catch
        {
            return null;
        }
    }

    private bool EnsureHardwareInitialized()
    {
        // Hardware indicators are optional capabilities. Failure in initialization only hides the hardware items and records a warning, and does not affect BetterGI's own indicators.
        if (_hardwareInitialized)
        {
            return _computer != null;
        }

        _hardwareInitialized = true;
        try
        {
            _computer = new Computer
            {
                IsCpuEnabled = true,
                IsGpuEnabled = false,
                IsMemoryEnabled = true
            };
            _computer.Open();
            return true;
        }
        catch (Exception ex)
        {
            _computer?.Close();
            _computer = null;
            LogHardwareWarning(ex);
            return false;
        }
    }

    private void LogHardwareWarning(Exception ex)
    {
        if (_hardwareWarningLogged)
        {
            return;
        }

        _hardwareWarningLogged = true;
        _logger.LogWarning(ex, "遮罩 CPU/内存指标初始化或读取失败，将自动隐藏不可用指标");
    }

    private void LogGpuWarning(Exception ex)
    {
        if (_gpuWarningLogged)
        {
            return;
        }

        _gpuWarningLogged = true;
        _logger.LogWarning(ex, "Masking Genshin Impact graphics card usage fails to initialize or read, and the indicator will be automatically hidden.");
    }

    private void ReleaseGpuUsageProvider(bool resetAvailability)
    {
        _gameGpuUsageProvider?.Dispose();
        _gameGpuUsageProvider = null;
        if (resetAvailability)
        {
            _gpuMetricsUnavailable = false;
        }

        lock (_locker)
        {
            _gpuUsage = null;
        }
    }

    private static double? TryGetLoad(IHardware hardware, string preferredName)
    {
        return hardware.Sensors
            .Where(sensor => sensor.SensorType == SensorType.Load && sensor.Value != null)
            .OrderByDescending(sensor => sensor.Name.Contains(preferredName, StringComparison.OrdinalIgnoreCase))
            .Select(sensor => (double?)sensor.Value!.Value)
            .FirstOrDefault();
    }

    private static double? TryGetFirstSensorValue(IHardware hardware, SensorType sensorType)
    {
        return hardware.Sensors
            .Where(sensor => sensor.SensorType == sensorType && sensor.Value != null)
            .Select(sensor => (double?)sensor.Value!.Value)
            .FirstOrDefault();
    }

    private static double Smooth(double? currentValue, double newValue)
    {
        // Simple Smoothing reduces mask value jitters caused by single-frame screenshots or trigger spikes.
        return currentValue == null ? newValue : currentValue.Value * 0.7 + newValue * 0.3;
    }

    private static double? GetBgiMemoryMb()
    {
        try
        {
            // Use a dedicated working set, consistent with the Task Manager's default "Memory" column diameter.
            // PrivateMemorySize64 (commit size) is no longer used, it contains committed unused and swapped out pages and is significantly larger than the value shown in Task Manager.
            return ProcessPrivateWorkingSetReader.GetCurrentProcessBytes() / 1024.0 / 1024.0;
        }
        catch
        {
            return null;
        }
    }

    private static string FormatMemory(double mb)
    {
        return $"{mb:F0}MB";
    }

    private double? GetBgiCpuPercent()
    {
        try
        {
            var now = DateTime.UtcNow;
            using var process = Process.GetCurrentProcess();
            var currentCpuTime = process.TotalProcessorTime;

            if (_lastBgiCpuSampleTime == DateTime.MinValue)
            {
                _lastBgiCpuTime = currentCpuTime;
                _lastBgiCpuSampleTime = now;
                return null;
            }

            var cpuDelta = (currentCpuTime - _lastBgiCpuTime).TotalSeconds;
            var timeDelta = (now - _lastBgiCpuSampleTime).TotalSeconds;

            _lastBgiCpuTime = currentCpuTime;
            _lastBgiCpuSampleTime = now;

            if (timeDelta <= 0) return null;

            // TotalProcessorTime is the accumulated time of all cores, divided by the number of cores to get the actual usage.
            var raw = cpuDelta / timeDelta / Environment.ProcessorCount * 100;
            _bgiCpuPercent = Smooth(_bgiCpuPercent, raw);
            return Math.Round(_bgiCpuPercent.Value, 1);
        }
        catch
        {
            return null;
        }
    }

    public void Dispose()
    {
        if (_maskWindowConfig != null)
        {
            _maskWindowConfig.PropertyChanged -= MaskWindowConfigOnPropertyChanged;
        }

        lock (_hardwareLocker)
        {
            _gameGpuUsageProvider?.Dispose();
            _gameGpuUsageProvider = null;
            _computer?.Close();
            _computer = null;
        }
    }
}
