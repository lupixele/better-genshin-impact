using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.QuestVoice;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Diagnostics;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Tts;
using BetterGenshinImpact.GameTask.Runtime;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using LogLevel = Microsoft.Extensions.Logging.LogLevel;

namespace BetterGenshinImpact.Service;

/// <summary>
/// Native host adaptation: Borrow the existing running environment and screenshots without taking over input or other tasks.
/// The start and stop cycles are consistent with real-time triggers: start when the switch is turned on and the Snippet is running; stop while an independent task, script, or settings window is open; stop when the Snippet is stopped.
/// </summary>
public sealed partial class QuestVoiceService : IDisposable
{
    /// <summary>Host and business dependencies are unifiedly owned by DI. </summary>
    private readonly GameRuntimeService _runtime;
    /// <summary>Only subscribes to existing frames and reads task patterns. </summary>
    private readonly TaskTriggerDispatcher _dispatcher;
    /// <summary>Persistence settings root. </summary>
    private readonly AllConfig _config;
    /// <summary>One-wheel resource factory. </summary>
    private readonly QuestVoiceSessionFactory _factory;
    /// <summary>Asynchronous resource owner. </summary>
    private readonly QuestVoiceSessionController _controller;
    /// <summary>Access to host log. </summary>
    private readonly ILogger<QuestVoiceService> _logger;
    /// <summary>Only projects real business events as floating summaries, without changing page snapshots or audio scheduling. </summary>
    private readonly QuestVoiceOverlayPresenter _overlay = new(QuestVoiceLog.WriteSummary);
    /// <summary>Serial start, stop and audition, not used for synchronous blocking UI. </summary>
    private readonly SemaphoreSlim _operations = new(1, 1);
    /// <summary>Protect subscriptions, encoding tasks, and monotonic sampling moments. </summary>
    private readonly object _captureGate = new();
    /// <summary>This round starts and observes the cancellation source. </summary>
    private CancellationTokenSource? _startCancellation;
    /// <summary>The only coding task that belongs to the host. </summary>
    private Task _encoding = Task.CompletedTask;
    /// <summary>Sampling switch and parameter snapshot of this round. </summary>
    private bool _sampling;
    /// <summary>Freeze sampling configuration on startup. </summary>
    private int _sampleInterval;
    /// <summary>Freeze streaming dubbing and character routing switches on startup. </summary>
    private bool _activeStreamingEnabled, _activeRoutingEnabled;
    /// <summary>The current engine display name is frozen at startup. </summary>
    private string _activeProviderName = "GPT-SoVITS";
    /// <summary>Freeze the actual default voice; the default engine displays its voice ID and does not borrow the old GPT default name. </summary>
    private string _activeVoiceName = "Default NPC";
    /// <summary>The starting point of the monotonic clock and the last received frame. </summary>
    private long _startedAt, _lastCapture;
    /// <summary>Frequency limit count summary, the monotonic moment of the next output; only encoding tasks are written. </summary>
    private long _nextMetricsAt;
    /// <summary>The number of setting windows being opened; when it is greater than 0, dubbing will be paused. </summary>
    private int _settingsEditors;
    /// <summary>A new session will no longer be started after the application exits. </summary>
    private volatile bool _exiting;

    /// <summary>A single instance subscribes to the running environment, switches and task modes, and the page does not have a dubbing life cycle. </summary>
    public QuestVoiceService(GameRuntimeService runtime, TaskTriggerDispatcher dispatcher, AllConfig config,
        QuestVoiceSessionFactory factory, QuestVoiceSessionController controller, ILogger<QuestVoiceService> logger)
    {
        _runtime = runtime; _dispatcher = dispatcher; _config = config;
        _factory = factory; _controller = controller; _logger = logger;
        _controller.FrameEvent += OnFrameEvent;
        _controller.VoiceEvent += OnVoiceEvent;
        _controller.ObservationFailed += OnObservationFailed;
        _runtime.Started += OnRuntimeStarted;
        _runtime.Stopped += OnRuntimeStopped;
        _dispatcher.TaskModeChanged += OnTaskModeChanged;
        _config.QuestVoiceConfig.PropertyChanged += OnConfigChanged;
        RefreshGame();
        RequestApply();
    }

    /// <summary>
    /// Should it run: The switch is on, the screenshot maker is running, not in a standalone task, the settings window is not open and the app does not exit.
    /// </summary>
    private bool ShouldRun => !_exiting && _config.QuestVoiceConfig.Enabled
        && _runtime.Current is { IsStopping: false } && !_dispatcher.IsInTask && Volatile.Read(ref _settingsEditors) == 0;

    /// <summary> Called when opening the setting window; restore according to new settings after releasing the return value. Stop dubbing while the window is open for easy listening and modification. </summary>
    public IDisposable BeginSettingsEdit()
    {
        Interlocked.Increment(ref _settingsEditors);
        RequestApply();
        return new SettingsEditLease(this);
    }

    /// <summary> Called when the application exits: Immediately terminate sampling and backend requests, and wait for local resources to be released. </summary>
    public async Task StopAsync(bool applicationExit = false)
    {
        if (applicationExit) _exiting = true;
        var stopping = BeginStop(applicationExit);
        await _operations.WaitAsync().ConfigureAwait(false);
        try { await FinishStopAsync(stopping).ConfigureAwait(false); }
        finally { _operations.Release(); }
    }

    /// <summary>Start and stop according to the desired state after the status changes; cancel the ongoing startup immediately when running is not required. </summary>
    private void RequestApply()
    {
        if (!ShouldRun)
        {
            lock (_captureGate) _startCancellation?.Cancel();
        }
        _ = ApplyDesiredStateAsync();
    }

    /// <summary>Start and stop the session serially according to the desired status; continue processing when the status changes again during the waiting period. </summary>
    private async Task ApplyDesiredStateAsync()
    {
        try
        {
            await _operations.WaitAsync().ConfigureAwait(false);
            try
            {
                while (ShouldRun != _controller.IsRunning)
                {
                    if (_controller.IsRunning)
                    {
                        await FinishStopAsync(BeginStop(applicationExit: false)).ConfigureAwait(false);
                    }
                    else if (!await TryStartCoreAsync().ConfigureAwait(false))
                    {
                        // If the startup fails, only an error will be displayed. Wait for the next event and try again to avoid repeated retries.
                        break;
                    }
                }
                UpdateIdleStatus();
            }
            finally { _operations.Release(); }
        }
        catch (Exception exception) { _logger.LogError(exception, "QuestVoice start and stop processing failed"); }
    }

    /// <summary>Create a session and start sampling while holding _operations; if it fails, it only updates the status and does not throw it out. </summary>
    private async Task<bool> TryStartCoreAsync()
    {
        var runtime = _runtime.Current;
        if (runtime is null || runtime.IsStopping || !runtime.Window.IsAlive) return false;
        if (Status.BackendUnknown)
        {
            Update(s => s with { Session = "Backend status is unknown, waiting for confirmation", Error = "Backend status is unknown. Please restart GPT-SoVITS manually first, and then click 'Confirm that the backend has been restarted'." });
            return false;
        }
        try
        {
            var ttsSettings = _factory.CreateTtsSettings();
            lock (_captureGate) _startCancellation = CancellationTokenSource.CreateLinkedTokenSource(runtime.Stopping);
            ResetProjection();
            var info = TtsProviderRegistry.GetInfo(_config.QuestVoiceConfig.ProviderId);
            lock (_statusGate)
            {
                _activeStreamingEnabled = info.Capabilities.Streaming && _config.QuestVoiceConfig.StreamingEnabled;
                _activeRoutingEnabled = info.Capabilities.VoiceAssets && _config.QuestVoiceConfig.RoutingEnabled;
                _activeProviderName = info.DisplayName;
                _activeVoiceName = info.Capabilities.PresetVoices ? ttsSettings.Provider!.VoiceId : ttsSettings.Voice.Name;
            }
            Update(s => ResetStages(s) with
            {
                IsBusy = true,
                Session = "Verifying and starting",
                OverallStatus = "waiting for dialogue",
                OverallStatusState = QuestVoiceStageState.InProgress,
                DialogueState = "Starting",
                StageSummary = "Current stage: Verifying configuration and starting automatic dubbing",
                Error = ""
            });
            _overlay.BeginSession();
            await _controller.StartAsync(_startCancellation.Token).ConfigureAwait(false);
            lock (_captureGate)
            {
                _startCancellation.Token.ThrowIfCancellationRequested();
                _sampleInterval = _config.QuestVoiceConfig.SampleIntervalMilliseconds;
                _startedAt = Stopwatch.GetTimestamp();
                _lastCapture = 0;
                _nextMetricsAt = _startedAt + 10 * Stopwatch.Frequency;
                _dispatcher.FrameCaptured += OnCaptured;
                _sampling = true;
            }
            Update(s => ResetStages(s) with
            {
                IsRunning = true,
                IsBusy = false,
                Session = "Running",
                OverallStatus = "waiting for dialogue",
                OverallStatusState = QuestVoiceStageState.InProgress,
                DialogueState = "waiting for dialogue",
                StageSummary = "Current stage: Waiting for Genshin Impact dialogue interface to be detected",
                Ocr = "Waiting for stable dialogue",
                Tts = "Waiting for first synthesis",
                Playback = "idle",
                Character = "—",
                Voice = "—",
                Dialogue = "Stable dialogue not recognized yet",
                Capture = _config.CaptureMode + "· Reuse existing frames; wait for Genshin Impact foreground screen"
            });
            Diagnose("Automatic dubbing is started");
            return true;
        }
        catch (Exception exception)
        {
            var cancelled = exception is OperationCanceledException;
            if (cancelled) _overlay.Stopped();
            else
            {
                _overlay.StartupFailed();
                _logger.LogWarning(exception, "QuestVoice failed to start");
            }
            await _controller.StopAsync().ConfigureAwait(false);
            lock (_captureGate) { _startCancellation?.Dispose(); _startCancellation = null; }
            Update(s => ResetStages(s) with
            {
                IsBusy = false,
                IsRunning = false,
                Session = cancelled ? "Stopped" : "Startup not completed",
                OverallStatus = cancelled ? "Stopped" : "abnormal",
                OverallStatusState = cancelled ? QuestVoiceStageState.Pending : QuestVoiceStageState.Failed,
                DialogueState = "Not running",
                StageSummary = cancelled ? "Current stage: Stopped" : "Current stage: Startup not completed",
                Error = cancelled ? "" : exception.Message
            });
            return false;
        }
    }

    /// <summary>Immediately reject new frames, cancel startup and audition, and request the controller to stop; return to the finishing task that needs to be waited for. </summary>
    private Task BeginStop(bool applicationExit)
    {
        _overlay.StopRequested();
        Task encoding;
        lock (_captureGate)
        {
            _sampling = false;
            _dispatcher.FrameCaptured -= OnCaptured;
            _startCancellation?.Cancel();
            _testCancellation?.Cancel();
            if (applicationExit) _testProvider?.Shutdown();
            encoding = _encoding;
        }
        return Task.WhenAll(_controller.StopAsync(abortBackend: applicationExit), encoding);
    }

    /// <summary>Waiting for draining and updating status while holding _operations; issued HTTP retains serial draining policy. </summary>
    private async Task FinishStopAsync(Task stopping)
    {
        try
        {
            Update(s => s with
            {
                IsRunning = false,
                IsBusy = true,
                Session = "Stopping; waiting for the completion of the backend request that has been sent",
                StageSummary = "Current stage: Stopping and draining issued requests"
            });
            await stopping.ConfigureAwait(false);
            if (_logger.IsEnabled(LogLevel.Debug)) _logger.LogDebug("QuestVoice final metrics {@Metrics}", _factory.Metrics.Snapshot());
            lock (_captureGate) { _startCancellation?.Dispose(); _startCancellation = null; }
            lock (_statusGate)
            {
                _inDialogue = false;
                _isPlayingAudio = false;
                _acceptedCandidate = null;
                _playingCandidate = null;
            }
            Update(s => ResetStages(s) with
            {
                IsBusy = false,
                IsRunning = false,
                Session = "Stopped",
                OverallStatus = s.BackendUnknown || !string.IsNullOrEmpty(s.Error) ? "abnormal" : "Stopped",
                OverallStatusState = s.BackendUnknown || !string.IsNullOrEmpty(s.Error) ? QuestVoiceStageState.Failed : QuestVoiceStageState.Pending,
                DialogueState = "Not running",
                StageSummary = "Current stage: Stopped",
                Ocr = "Stopped",
                Playback = "Stopped",
                Capture = "Sampling stopped"
            });
            Diagnose("Automatic dubbing has stopped");
            _overlay.Stopped();
        }
        catch (Exception exception)
        {
            Update(s => s with
            {
                IsRunning = false,
                IsBusy = false,
                Session = "An error occurred while stopping",
                OverallStatus = "abnormal",
                OverallStatusState = QuestVoiceStageState.Failed,
                StageSummary = "Current stage: An error occurred while stopping",
                Error = exception.Message
            });
            _overlay.StopFailed();
            _logger.LogError(exception, "An error occurred while QuestVoice stopped");
        }
    }

    /// <summary>Explain the reason when it is not running, and let the card distinguish between "closed", "waiting for screenshot taker", "paused in task" and "paused in settings". </summary>
    private void UpdateIdleStatus()
    {
        if (_controller.IsRunning) return;
        var reason = !_config.QuestVoiceConfig.Enabled ? "Closed"
            : _runtime.Current is not { IsStopping: false } ? "Waiting for the screenshot capturer to start"
            : _dispatcher.IsInTask ? "The independent task is running and has been suspended."
            : Volatile.Read(ref _settingsEditors) > 0 ? "The settings window is open and has been paused."
            : null;
        // In case of startup failure and other situations, the existing error description is retained.
        if (reason is not null) Update(s => s.IsBusy ? s : s with { Session = reason });
    }

    /// <summary> Only necessary frames are copied; no thread encoding, OCR, wait tasks, or UI calls are scheduled. </summary>
    private void OnCaptured(Mat frame)
    {
        lock (_captureGate)
        {
            // Old callbacks that have been obtained by the host before unsubscribing may be late; after stopping, the final count of this round will not be changed.
            if (!_sampling) return;
            var metrics = _factory.Metrics;
            metrics.Record(QuestVoiceMetric.ReceivedFrame);
            var now = Stopwatch.GetTimestamp();
            // Consistent with real-time triggers: frames are not processed during paused pickup (pause hotkey, combat, teleport, F option) and the session is preserved.
            if (RunnerContext.Instance.AutoPickTriggerStopCount > 0 || !_encoding.IsCompleted || _controller.IsObserving
                || (_lastCapture != 0 && Stopwatch.GetElapsedTime(_lastCapture, now).TotalMilliseconds < _sampleInterval))
            { metrics.Record(QuestVoiceMetric.FilteredFrame); return; }
            var cloneStart = Stopwatch.GetTimestamp();
            var copy = frame.Clone();
            metrics.Record(QuestVoiceMetric.Clone, Stopwatch.GetTimestamp() - cloneStart);
            _lastCapture = now;
            var at = Stopwatch.GetElapsedTime(_startedAt, now);
            _encoding = Task.Run(() =>
            {
                using (copy)
                {
                    try
                    {
                        var encodeStart = Stopwatch.GetTimestamp();
                        var bytes = copy.ImEncode(".bmp");
                        metrics.Record(QuestVoiceMetric.Encode, Stopwatch.GetTimestamp() - encodeStart);
                        var exitStart = Stopwatch.GetTimestamp();
                        var exit = DialogueExitDetector.HasConfirmedExit(copy);
                        metrics.Record(QuestVoiceMetric.ExitEvidence, Stopwatch.GetTimestamp() - exitStart);
                        // The encoding results are handed over directly to the controller without additional copying.
                        if (_controller.TryObserve(bytes, at, exit)) Update(s => s with { Capture = $"Sampled {copy.Width}×{copy.Height} · {_sampleInterval} ms" });
                        var completedAt = Stopwatch.GetTimestamp();
                        if (completedAt >= _nextMetricsAt)
                        {
                            _nextMetricsAt = completedAt + 10 * Stopwatch.Frequency;
                            if (_logger.IsEnabled(LogLevel.Debug)) _logger.LogDebug("QuestVoice metrics {@Metrics}", metrics.Snapshot());
                        }
                    }
                    catch (Exception exception) { OnObservationFailed(exception); }
                }
            });
        }
    }

    /// <summary>Static resource and route verification run in the working thread and do not block the window. </summary>
    public async Task ValidateAsync(CancellationToken token = default)
    {
        var result = await Task.Run(() => _factory.ValidateAsync(token), token).ConfigureAwait(false);
        Update(s => s with { Validation = result.Detail, Routing = result.RoutingSummary });
    }

    /// <summary>User explicitly confirms after manual recovery; does not disguise successful detection as the remote end is idle. After confirmation, press the switch to restart. </summary>
    public void ConfirmBackendRestarted()
    {
        if (Status.IsRunning || Status.IsBusy) throw new InvalidOperationException("Please stop automatic dubbing first.");
        Update(s => s with
        {
            BackendUnknown = false,
            Tts = "Backend restart confirmed; synthesis pending verification",
            Error = "",
            OverallStatus = "Stopped",
            OverallStatusState = QuestVoiceStageState.Pending
        });
        RequestApply();
    }

    /// <summary>Only responds to switch changes, other settings will take effect the next time you start. </summary>
    private void OnConfigChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(QuestVoiceConfig.Enabled)) RequestApply();
    }

    /// <summary>Stop when an independent task or script starts, and press the switch to resume after it ends. </summary>
    private void OnTaskModeChanged(object? sender, bool inTask) => RequestApply();

    /// <summary>The binding status comes from the host and does not guess the game process. </summary>
    private void RefreshGame() => Update(s => s with { Game = _runtime.Current is { } runtime && !runtime.IsStopping
        ? $"Bound · PID {runtime.Window.ProcessId}" : "The game is not bound; please enable screenshots on the startup page first" });

    /// <summary>Press the switch to start automatically after the screenshot maker is started. </summary>
    private void OnRuntimeStarted(object? sender, EventArgs e)
    {
        RefreshGame();
        RequestApply();
    }

    /// <summary>Automatically drains when the screenshot maker stops or the window fails. Background failures must be observed. </summary>
    private void OnRuntimeStopped(object? sender, EventArgs e)
    {
        if (_controller.IsRunning) _overlay.Disconnected();
        RefreshGame();
        RequestApply();
    }

    /// <summary>App.OnExit has been drained asynchronously; only process-level events are removed here. </summary>
    public void Dispose()
    {
        _dispatcher.FrameCaptured -= OnCaptured;
        _dispatcher.TaskModeChanged -= OnTaskModeChanged;
        _config.QuestVoiceConfig.PropertyChanged -= OnConfigChanged;
        _runtime.Started -= OnRuntimeStarted;
        _runtime.Stopped -= OnRuntimeStopped;
        _controller.FrameEvent -= OnFrameEvent;
        _controller.VoiceEvent -= OnVoiceEvent;
        _controller.ObservationFailed -= OnObservationFailed;
    }

    /// <summary>Set the window's suspended lease; resume after release, and repeated releases have no side effects. </summary>
    private sealed class SettingsEditLease(QuestVoiceService owner) : IDisposable
    {
        /// Whether <summary> has been released. </summary>
        private int _disposed;

        /// <summary>Return the pause count and resume as expected. </summary>
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            Interlocked.Decrement(ref owner._settingsEditors);
            owner.RequestApply();
        }
    }
}
