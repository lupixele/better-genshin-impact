using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Mask;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.View;
using Fischless.GameCapture;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using BetterGenshinImpact.GameTask.AutoEat;
using BetterGenshinImpact.GameTask.AutoPick;
using BetterGenshinImpact.GameTask.AutoSkip;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Runtime;
using Fischless.GameCapture.Graphics;
using BetterGenshinImpact.Service;
using BetterGenshinImpact.Service.Model;
using BetterGenshinImpact.Service.Model.OverlayMetric;
using Vanara.PInvoke;
using Rect = OpenCvSharp.Rect;

namespace BetterGenshinImpact.GameTask
{
    public class TaskTriggerDispatcher : IDisposable
    {
        private readonly ILogger<TaskTriggerDispatcher> _logger;
        private readonly OverlayMetricsService _metricsService;
        private readonly IMaskWindowHost _maskWindowHost;

        /// <summary>
        /// Configuration root, passed in when the trigger is created
        /// </summary>
        private readonly AllConfig _config;

        private readonly System.Timers.Timer _timer = new();
        private int _inferencePauseCount;

        public IDisposable PauseForInference()
        {
            // Tick ​​holds this lock to perform identification. After acquiring the lock, it ensures that the previous frame has ended.
            lock (_locker) _inferencePauseCount++;
            return new InferencePauseLease(this);
        }

        private sealed class InferencePauseLease(TaskTriggerDispatcher owner) : IDisposable
        {
            private int _disposed;
            public void Dispose()
            {
                if (Interlocked.Exchange(ref _disposed, 1) == 0)
                    lock (_locker) owner._inferencePauseCount--;
            }
        }

        /// <summary>
        /// Triggers that scripts can enable via AddTrigger
        /// </summary>
        private static readonly Dictionary<string, Type> ScriptTriggerTypes = new()
        {
            ["AutoPick"] = typeof(AutoPickTrigger),
            ["AutoSkip"] = typeof(AutoSkipTrigger),
            ["AutoEat"] = typeof(AutoEatTrigger),
        };

        /// <summary>
        /// The triggers for this screenshot session are arranged in order of priority from high to low. Replace the whole when Start and no longer modify it; the start and stop status is only read and written in Tick.
        /// </summary>
        private volatile List<TriggerSlot> _slots = [];

        /// <summary>
        /// Protect _inTask and _leases. Any thread modifies, Tick makes a copy in the lock and uses it, and no other things are done in the lock.
        /// </summary>
        private readonly object _leaseLock = new();

        /// <summary>
        /// Whether an independent task is being performed. The task does not look at the user configuration and only runs the triggers in the enabled list.
        /// </summary>
        private bool _inTask;

        /// <summary>
        /// Activation list during the mission, in order of joining
        /// </summary>
        private readonly List<TriggerLease> _leases = [];

        /// <summary>
        /// Triggers left over from the last screenshot session, on which OnDisabled is still enabled for the next frame. Protected by _leaseLock
        /// </summary>
        private readonly List<TriggerSlot> _retiredSlots = [];

        /// <summary>
        /// The currently bound running environment is set by GameRuntimeService through Start/Stop. Tick ​​thread read-only
        /// </summary>
        private volatile GameRuntime? _runtime;

        private static readonly object _locker = new();
        private int _frameIndex = 0;

        private RECT _gameRect = RECT.Empty;
        private bool _prevGameActive;

        private DateTime _prevManualGc = DateTime.MinValue;

        /// <summary>
        /// The screenshotter has stopped or the game has quit. Subscribed and stopped by GameRuntimeService
        /// </summary>
        public event EventHandler? UiTaskStopTickEvent;

        /// <summary>
        /// The host has a read-only bypass notification for the frame. Frames are only valid during the callback; subscribers must copy themselves and must not block recognition dispatch.
        /// No changes to trigger priority, screenshot frequency, or input behavior.
        /// </summary>
        public event Action<Mat>? FrameCaptured;

        /// <summary>Isolate bypass subscriber exceptions to avoid affecting existing real-time triggers. </summary>
        private void NotifyFrameCaptured(Mat frame)
        {
            if (FrameCaptured is not { } handlers) return;
            foreach (Action<Mat> handler in handlers.GetInvocationList())
            {
                try { handler(frame); }
                catch (Exception exception) { _logger.LogWarning(exception, "Screenshot bypass subscriber processing failed"); }
            }
        }

        private GameUiCategory PrevGameUiCategory = GameUiCategory.Unknown; // Previous UI category
        private DateTime PrevGameUiChangeTime = DateTime.Now; // Last UI change time
        

        public TaskTriggerDispatcher(
            ILogger<TaskTriggerDispatcher> logger,
            OverlayMetricsService metricsService,
            IMaskWindowHost maskWindowHost,
            AllConfig config)
        {
            _logger = logger;
            _metricsService = metricsService;
            _maskWindowHost = maskWindowHost;
            _config = config;
            _timer.Elapsed += Tick;
            //_timer.Tick += Tick;
        }

        public static TaskTriggerDispatcher Instance()
        {
            return App.GetService<TaskTriggerDispatcher>()
                   ?? throw new InvalidOperationException("Scheduler not registered");
        }

        /// <summary>
        /// Compatible with old callers, get the scheduler from the DI container; whether the screenshotter has been started should check the current GameRuntime
        /// </summary>
        public static TaskTriggerDispatcher? InstanceNullable() => App.GetService<TaskTriggerDispatcher>();

        /// <summary>
        /// Mission starts: Enter mission mode and clear the enabled list. Triggers opened by the user are deactivated on the next frame
        /// </summary>
        public void BeginTask()
        {
            bool changed;
            lock (_leaseLock)
            {
                changed = !_inTask;
                _inTask = true;
                _leases.Clear();
            }

            if (changed)
            {
                RaiseTaskModeChanged(true);
            }
        }

        /// <summary>
        /// Mission end: Exit mission mode and clear the enabled list, and resume according to user configuration in the next frame. Repeated calls have no side effects
        /// </summary>
        public void EndTask()
        {
            bool changed;
            lock (_leaseLock)
            {
                changed = _inTask;
                _inTask = false;
                _leases.Clear();
            }

            if (changed)
            {
                RaiseTaskModeChanged(false);
            }
        }

        /// <summary>
        /// Triggered when entering or exiting task mode, the parameter is whether it is in the task.
        /// On the thread calling <see cref="BeginTask"/> / <see cref="EndTask"/>, it is triggered outside the lock, and the subscriber switches threads by itself
        /// </summary>
        public event EventHandler<bool>? TaskModeChanged;

        /// <summary>
        /// Is it in mission mode?
        /// </summary>
        public bool IsInTask
        {
            get
            {
                lock (_leaseLock)
                {
                    return _inTask;
                }
            }
        }

        /// <summary>
        /// Notify task mode changes; subscriber exceptions are only logged and do not affect the entry and completion of the task.
        /// </summary>
        private void RaiseTaskModeChanged(bool inTask)
        {
            try
            {
                TaskModeChanged?.Invoke(this, inTask);
            }
            catch (Exception e)
            {
                _logger.LogWarning(e, "An error occurred while processing task mode change notifications");
            }
        }

        /// <summary>
        /// Enable a trigger during the mission (add to enable list). Only "AutoPick", "AutoSkip", "AutoEat" are accepted.
        /// When there are multiple entries for the same trigger in the list, the parameters of the one added last will be used. The list does not take effect when not in the task
        /// </summary>
        /// <param name="name">Trigger name</param>
        /// <param name="options">The parameters passed in by the script, AutoPick is AutoPickExternalConfig, AutoSkip is AutoSkipConfig</param>
        /// <returns>Lease, this will be revoked when Dispose is executed; null will be returned if the name is not supported. Callers that do not need to cancel midway can ignore the return value </returns>
        public IDisposable? AddTrigger(string name, object? options = null)
        {
            if (!ScriptTriggerTypes.TryGetValue(name, out var triggerType))
            {
                return null;
            }

            var lease = new TriggerLease(this, triggerType, options);
            lock (_leaseLock)
            {
                _leases.Add(lease);
            }

            return lease;
        }

        /// <summary>
        /// Clear the enabled list without destroying any trigger instances
        /// </summary>
        public void ClearTriggers()
        {
            lock (_leaseLock)
            {
                _leases.Clear();
            }
        }

        /// <summary>
        /// Get the trigger instance in the current screenshot session for use in read-only scenarios such as diagnosis. Returns null if the screenshotter is not started
        /// </summary>
        public T? GetTrigger<T>() where T : class, ITaskTrigger
        {
            foreach (var slot in _slots)
            {
                if (slot.Trigger is T trigger)
                {
                    return trigger;
                }
            }

            return null;
        }

        private void RemoveLease(TriggerLease lease)
        {
            lock (_leaseLock)
            {
                _leases.Remove(lease);
            }
        }

        /// <summary>
        /// Start scheduling. The screenshot and input of the runtime environment are prepared by GameRuntimeService
        /// </summary>
        public void Start(GameRuntime runtime, int interval = 50)
        {
            ArgumentNullException.ThrowIfNull(runtime);
            ChatUiHotkeyGuard.Reset();
            _runtime = runtime;

            // Create triggers for this screenshot session that use only this runtime environment throughout the session. Initially all are disabled, and the first frame is enabled according to rules.
            // Triggers that were still enabled from the previous session are handed over to the next frame to call OnDisabled, cleaning up what they left on the mask
            // (The retired trigger holds the old running environment, and OnDisabled can only clean up the borrowed mask singleton)
            var previousSlots = _slots;
            _slots = GameTaskManager.CreateTriggers(runtime, _config).Select(t => new TriggerSlot(t)).ToList();
            lock (_leaseLock)
            {
                _retiredSlots.AddRange(previousSlots);
            }

            // Synchronize mask position when window moves and zooms (also polled in Tick)
            runtime.Window.ViewportChanged += OnViewportChanged;

            // Mask indicators are sampled according to the game process and reported to the window by the scheduler (OverlayMetricsService cannot rely on GameRuntimeService in reverse)
            _metricsService.SetGameWindow(runtime.Window);

            // Start timer
            _frameIndex = 0;
            _timer.Interval = interval;
            if (!_timer.Enabled)
            {
                _timer.Start();
            }
        }

        /// <summary>
        /// Stop scheduling. The screenshotter and window monitor are released by GameRuntimeService along with the running environment.
        /// </summary>
        public void Stop()
        {
            _timer.Stop();
            ChatUiHotkeyGuard.Reset();
            var runtime = _runtime;
            if (runtime != null)
            {
                runtime.Window.ViewportChanged -= OnViewportChanged;
                _runtime = null;
            }

            _metricsService.SetGameWindow(null);

            _gameRect = RECT.Empty;
            _prevGameActive = false;
            PictureInPictureService.Hide(resetManual: true);
            HtmlMaskWindow.CloseAll();
        }

        public void StartTimer()
        {
            if (!_timer.Enabled)
            {
                _timer.Start();
            }
        }

        public void StopTimer()
        {
            if (_timer.Enabled)
            {
                _timer.Stop();
            }

            ChatUiHotkeyGuard.Reset();
        }

        public void Dispose()
        {
            Stop();
        }

        public void Tick(object? sender, EventArgs e)
        {
            var hasLock = false;
            var tickMetrics = new DispatcherTickMetrics();
            try
            {
                // When the previous frame has not been processed, only the number of skips is recorded without waiting for the lock; the waiting time should not be mixed with the processing time of this round.
                Monitor.TryEnter(_locker, ref hasLock);
                if (!hasLock)
                {
                    _metricsService?.RecordSkippedTick();
                    // Skip while executing
                    return;
                }
                if (_inferencePauseCount > 0) return;

                var runtime = _runtime;
                if (runtime == null)
                {
                    // The remaining schedule after Stop
                    return;
                }

                // First synchronize the start and stop status of the trigger, and then make judgments such as minimization and foreground: when the game is in the background, deactivation can also end it in time.
                var runnableTriggers = SyncTriggerStates();

                var window = runtime.Window;
                var gameCapture = runtime.Capture;

                // Check whether the screenshot maker is running and the game has exited
                var alive = window.IsAlive;
                if (!gameCapture.IsCapturing || !alive)
                {
                    if (!ReferenceEquals(_runtime, runtime))
                    {
                        // During this round of scheduling, the running environment has been actively stopped and released, and the game has not exited.
                        return;
                    }

                    ChatUiHotkeyGuard.Reset();
                    if (alive)
                    {
                        _logger.LogError("Screenshotter is not initialized!");
                    }
                    else
                    {
                        _logger.LogInformation("The game has exited and BetterGI automatically stopped the screenshot");
                    }

                    PictureInPictureService.Hide(resetManual: true);
                    _maskWindowHost.ReportGameWindow(new GameWindowState(false, false, false, false, default));
                    UiTaskStopTickEvent?.Invoke(sender, e);
                    return;
                }
                
                // If it is minimized, no screenshot will be taken.
                if (window.IsMinimized)
                {
                    ChatUiHotkeyGuard.Reset();
                    PictureInPictureService.Hide();
                    _maskWindowHost.ReportGameWindow(new GameWindowState(true, false, true, false, default));
                    return;
                }

                // Check if the game is in the foreground
                var hasBackgroundTriggerToRun = false;
                var autoSkipConfig = _config.AutoSkipConfig;
                // WebView2 Cloud Genshin instances always disable picture-in-picture, regardless of the switch and image source configuration.
                var shouldShowPictureInPicture = runtime.Kind != GameRuntimeKind.WebPage
                                                 && autoSkipConfig.Enabled
                                                 && autoSkipConfig.PictureInPictureEnabled
                                                 && !PictureInPictureService.IsManuallyClosed
                                                 && TaskControl.TaskSemaphore.CurrentCount == 1; // No task holds the lock (that is, no task is running)
                var active = window.IsForeground;
                if (!active)
                {
                    ChatUiHotkeyGuard.Reset();

                    if (_prevGameActive)
                    {
                        Debug.WriteLine("The game window is not in the foreground and screenshots will no longer be taken.");
                    }

                    // Only the facts are reported. When other processes are in the foreground, whether to hide the mask is determined by the mask host.
                    _maskWindowHost.ReportGameWindow(new GameWindowState(true, false, false,
                        IsForegroundOwnedByBetterGiOrGame(window), default));

                    _prevGameActive = active;

                    // When the input depends on the foreground, only the background trigger will be executed after defocusing;
                    // Enter a running environment (web version) that does not rely on the foreground and execute all triggers as usual after defocusing.
                    if (window.RequiresForeground)
                    {
                        var exclusive = runnableTriggers.FirstOrDefault(t => t.IsExclusive);
                        if (exclusive != null)
                        {
                            hasBackgroundTriggerToRun = exclusive.IsBackgroundRunning;
                        }
                        else
                        {
                            hasBackgroundTriggerToRun = runnableTriggers.Any(t => t.IsBackgroundRunning);
                        }

                        if (!hasBackgroundTriggerToRun && shouldShowPictureInPicture)
                        {
                            hasBackgroundTriggerToRun = true;
                        }

                        if (!hasBackgroundTriggerToRun)
                        {
                            // There is no trigger running in the background, so no screenshots will be taken this time.
                            PictureInPictureService.Hide();
                            return;
                        }
                    }
                }
                else
                {
                    PictureInPictureService.Hide(resetManual: true);
                    // Only the facts are reported. The display, top, and follow positions are determined by the mask host after deduplication. The UI thread will not be cut every frame.
                    _maskWindowHost.ReportGameWindow(new GameWindowState(true, true, false, true,
                        window.Viewport.ScreenRect));

                    _prevGameActive = active;
                    // //Synchronize the position of the mask window when moving the game window, and no capture is performed at this time
                    if (SyncMaskWindowPosition())
                    {
                        return;
                    }
                }

                var hasEnabledTriggers = runnableTriggers.Count > 0;
                if (!hasEnabledTriggers && !active)
                {
                    // Debug.WriteLine("There is no available trigger and it is not in the screenshot-only state, no more screenshots will be taken");
                    return;
                }

                // The frame number increases automatically and returns to zero after 1 minute (MaxFrameIndexSecond)
                _frameIndex = (_frameIndex + 1) % (int)(CaptureContent.MaxFrameIndexSecond * 1000d / _timer.Interval);

                var speedTimer = new SpeedTimer();
                // The timing starts from the point where the screenshot is actually started, and the previous window status check is not included in the processing time of this round of BetterGI.
                // Sampling is only started when the mask indicator is turned on: when Begin is not started, EndCapture/EndProcessing/Publish all run idling as designed.
                if (_metricsService is { IsEnabled: true })
                {
                    tickMetrics.Begin();
                }
                // Capture game footage
                var captureFrame = gameCapture.Capture();
                var bitmap = captureFrame?.Frame;
                tickMetrics.EndCapture();
                speedTimer.Record("screenshot");

                if (bitmap == null)
                {
                    _logger.LogWarning("Screenshot failed!");
                    return;
                }

                if (shouldShowPictureInPicture && !active)
                {
                    PictureInPictureService.Update(bitmap);
                }
                else
                {
                    PictureInPictureService.Hide();
                }

                NotifyFrameCaptured(bitmap);

                // Executes all triggers in a loop. When there is a trigger in an exclusive state, only the exclusive trigger is executed.
                using var content = new CaptureContent(bitmap, _frameIndex, _timer.Interval, runtime.SystemInfo);
                ChatUiHotkeyGuard.UpdateVisualState(Bv.DetectChatUi(content.CaptureRectArea));

                if (!hasEnabledTriggers)
                {
                    return;
                }

                var needRunTriggers = new List<ITaskTrigger>(); // List of triggers to be executed eventually
                var exclusiveTrigger = runnableTriggers.FirstOrDefault(t => t.IsExclusive);
                if (exclusiveTrigger != null)
                {
                    needRunTriggers.Add(exclusiveTrigger);
                }
                else
                {
                    IEnumerable<ITaskTrigger> runningTriggers = runnableTriggers;
                    if (hasBackgroundTriggerToRun)
                    {
                        runningTriggers = runningTriggers.Where(t => t.IsBackgroundRunning);
                    }

                    needRunTriggers.AddRange(runningTriggers);
                }

                if (needRunTriggers.Count > 0)
                {
                    // Determine the current UI
                    content.CurrentGameUiCategory = Bv.WhichGameUiForTriggers(content.CaptureRectArea);
                    
                    if (content.CurrentGameUiCategory != PrevGameUiCategory)
                    {
                        PrevGameUiChangeTime = DateTime.Now;
                    }

                    foreach (var trigger in needRunTriggers)
                    {
                        if ((PrevGameUiCategory != content.CurrentGameUiCategory || (DateTime.Now - PrevGameUiChangeTime).TotalSeconds <= 30) // All triggers will be executed within 30 seconds after the UI changes.
                            || trigger.SupportsGameUiCategory(content.CurrentGameUiCategory))
                        {
                            trigger.OnCapture(content);
                            speedTimer.Record(trigger.Name);
                        }
                    }

                    PrevGameUiCategory = content.CurrentGameUiCategory;
                }

                speedTimer.DebugPrint();
            }
            finally
            {
                tickMetrics.EndProcessing();

                if ((DateTime.Now - _prevManualGc).TotalSeconds > 2)
                {
                    GC.Collect();
                    _prevManualGc = DateTime.Now;
                }

                if (hasLock)
                {
                    Monitor.Exit(_locker);
                }

                if (tickMetrics.IsEnabled)
                {
                    // Release the scheduling lock before publishing the indicator to avoid UI subscription callbacks from participating in real-time trigger lock competition.
                    tickMetrics.Publish(_metricsService);
                }
            }
        }

        /// <summary>
        /// Calculate the status of each trigger in this frame, and call OnEnabled / OnDisabled at the same time as the previous frame. Only called in Tick (holding _locker).
        /// <para>Rule: Only the enabled list is viewed in the task, and the parameters of the last added item for the same trigger are taken; only the user configuration is viewed in the task. </para>
        /// </summary>
        /// <returns>This frame can call OnCapture triggers, arranged in order of priority. Empty</returns> when pause count is greater than 0
        private List<ITaskTrigger> SyncTriggerStates()
        {
            bool inTask;
            TriggerLease[] leases;
            TriggerSlot[] retiredSlots;
            lock (_leaseLock)
            {
                inTask = _inTask;
                leases = [.. _leases];
                retiredSlots = [.. _retiredSlots];
                _retiredSlots.Clear();
            }

            // Triggers left from the last screenshot session: only finishing, no longer running
            foreach (var slot in retiredSlots)
            {
                if (slot.IsActive)
                {
                    slot.IsActive = false;
                    slot.Options = null;
                    InvokeSafely(slot.Trigger, nameof(ITaskTrigger.OnDisabled), static t => t.OnDisabled());
                }
            }

            var slots = _slots;
            var disabledByUser = false;
            var activeTriggers = new List<ITaskTrigger>(slots.Count);
            foreach (var slot in slots)
            {
                var trigger = slot.Trigger;
                bool shouldBeActive;
                object? options = null;
                if (inTask)
                {
                    var lease = FindLastLease(leases, trigger.GetType());
                    shouldBeActive = lease != null;
                    options = lease?.Options;
                }
                else
                {
                    shouldBeActive = trigger.IsEnabledByConfig;
                }

                // Parameters are compared by reference; parameter changes are equivalent to re-enabling, and the running status is reset accordingly.
                if (shouldBeActive != slot.IsActive || !ReferenceEquals(options, slot.Options))
                {
                    if (slot.IsActive)
                    {
                        InvokeSafely(trigger, nameof(ITaskTrigger.OnDisabled), static t => t.OnDisabled());
                        disabledByUser |= !shouldBeActive && !inTask;
                    }

                    slot.IsActive = shouldBeActive;
                    slot.Options = options;
                    if (shouldBeActive)
                    {
                        InvokeSafely(trigger, nameof(ITaskTrigger.OnEnabled), t => t.OnEnabled(options));
                    }

                    _logger.LogDebug("Real-time trigger {Name} {State}", trigger.Name, shouldBeActive ? "enable" : "deactivate");
                }

                if (slot.IsActive)
                {
                    activeTriggers.Add(trigger);
                }
            }

            if (disabledByUser)
            {
                // The user closed the trigger: erasing the recognition results left on the mask. TaskRunner is responsible for cleanup at the beginning and end of the task
                _runtime?.MaskWindowDrawingBoard.ClearAll();
            }

            // Pause (hotkey, combat, teleport, select F option, etc.): No OnCapture is called in this frame, and the trigger state is retained
            if (RunnerContext.Instance.AutoPickTriggerStopCount > 0)
            {
                return [];
            }

            return activeTriggers;
        }

        private static TriggerLease? FindLastLease(TriggerLease[] leases, Type triggerType)
        {
            for (var i = leases.Length - 1; i >= 0; i--)
            {
                if (leases[i].TriggerType == triggerType)
                {
                    return leases[i];
                }
            }

            return null;
        }

        /// <summary>
        /// Exceptions thrown by callbacks are only logged and do not affect other triggers or state migration.
        /// </summary>
        private void InvokeSafely(ITaskTrigger trigger, string callbackName, Action<ITaskTrigger> callback)
        {
            try
            {
                callback(trigger);
            }
            catch (Exception e)
            {
                _logger.LogError(e, "Real-time trigger {Name} execution {Callback} failed", trigger.Name, callbackName);
            }
        }

        /// <summary>
        /// A trigger instance, as well as its start and stop status and parameters of the previous frame. Read and write only in Tick
        /// </summary>
        private sealed class TriggerSlot(ITaskTrigger trigger)
        {
            public ITaskTrigger Trigger { get; } = trigger;

            public bool IsActive { get; set; }

            public object? Options { get; set; }
        }

        /// <summary>
        /// Enable one of the items on the list. Remove from the list when Dispose, repeated calls have no side effects
        /// </summary>
        private sealed class TriggerLease(TaskTriggerDispatcher owner, Type triggerType, object? options) : IDisposable
        {
            public Type TriggerType { get; } = triggerType;

            public object? Options { get; } = options;

            public void Dispose() => owner.RemoveLease(this);
        }

        /// <summary>
        /// / Synchronize the position of the mask window when moving the game window
        /// </summary>
        /// <returns></returns>
        private bool SyncMaskWindowPosition()
        {
            var runtime = _runtime;
            if (runtime == null)
            {
                return false;
            }

            var currentRect = runtime.Window.Viewport.ScreenRect;
            if (_gameRect == RECT.Empty)
            {
                _gameRect = new RECT(currentRect);
                runtime.SystemInfo.CaptureAreaRect = currentRect;
            }
            else if (_gameRect != currentRect)
            {
                // // This judgment can probably be canceled later, and the window can be moved and changed at will - it can be canceled now, but some Assets need to be reloaded
                // if ((_gameRect.Width != currentRect.Width || _gameRect.Height != currentRect.Height)
                //     && !SizeIsZero(_gameRect) && !SizeIsZero(currentRect))
                // {
                //     _logger.LogError("► The size of the game window has changed {W}x{H}->{CW}x{CH}, the screenshot is automatically restarted...", _gameRect.Width, _gameRect.Height, currentRect.Width, currentRect.Height);
                //     UiTaskStopTickEvent?.Invoke(null, EventArgs.Empty);
                //     UiTaskStartTickEvent?.Invoke(null, EventArgs.Empty);
                //     _logger.LogInformation("► The size of the game window has changed, and the screenshotter has been restarted!");
                // }

                if ((_gameRect.Width != currentRect.Width || _gameRect.Height != currentRect.Height) && !SizeIsZero(_gameRect) && !SizeIsZero(currentRect))
                {
                    _logger.LogError("► The game window size changes {W}x{H}->{CW}x{CH}, without restarting the screenshotter.", _gameRect.Width, _gameRect.Height, currentRect.Width, currentRect.Height);
                }

                _gameRect = new RECT(currentRect);
                runtime.SystemInfo.CaptureAreaRect = currentRect;
                // The positions of masks and HTML masks are uniformly followed by the mask host
                var window = runtime.Window;
                var active = window.IsForeground;
                _maskWindowHost.ReportGameWindow(new GameWindowState(
                    runtime.Capture.IsCapturing,
                    active,
                    window.IsMinimized,
                    active || IsForegroundOwnedByBetterGiOrGame(window),
                    currentRect));
                return true;
            }

            return false;
        }

        private bool SizeIsZero(RECT rect)
        {
            return rect.Width == 0 || rect.Height == 0;
        }

        /// <summary>
        /// Game window moves or scales (notified by IGameWindow on the UI thread)
        /// </summary>
        private void OnViewportChanged(object? sender, EventArgs e)
        {
            SyncMaskWindowPosition();
        }

        /// <summary>
        /// When the game is not in the foreground, the mask is retained if the foreground window belongs to BetterGI itself or the game process (or there is no foreground window).
        /// Judging by the process ID, when another BetterGI instance is in the foreground, the mask of this instance will be hidden to prevent multiple top masks from stacking together.
        /// </summary>
        private static bool IsForegroundOwnedByBetterGiOrGame(IGameWindow window)
        {
            var foreground = User32.GetForegroundWindow();
            if (foreground.IsNull)
            {
                return true;
            }

            _ = User32.GetWindowThreadProcessId(foreground, out var pid);
            return pid == 0 || pid == (uint)Environment.ProcessId || pid == (uint)window.ProcessId;
        }
    }
}
