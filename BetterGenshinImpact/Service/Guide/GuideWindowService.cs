using System;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Mask;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Infrastructure.WebView;
using BetterGenshinImpact.Service.Instance;
using BetterGenshinImpact.Service.Interface;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Vanara.PInvoke;
using Wpf.Ui.Violeta.Controls;
using FormsScreen = System.Windows.Forms.Screen;

namespace BetterGenshinImpact.Service.Guide;

/// <summary>
/// The coordination service of the floating window: the only place that determines the display, penetration, focus and playback command of the small window (see sections 5.3 and 6.2 of the design document).
/// Summarize user preferences, hover and interaction, game frontend, task mode, and web page status. Press <see cref="GuideWindowPresentation"/> to calculate the results and submit them to the window for presentation.
/// The public method can be called in any thread, and the internal state can only be read and written in the interface thread.
/// </summary>
public sealed class GuideWindowService : IGuideWindowService, IHostedService, IDisposable
{
    /// <summary>Default Width (DIP) </summary>
    private const double DefaultWidthDip = 480;

    /// <summary>Default height (DIP) </summary>
    private const double DefaultHeightDip = 270;

    /// <summary>Minimum Width (DIP) </summary>
    public const double MinWidthDip = 320;

    /// <summary>Minimum Height (DIP) </summary>
    public const double MinHeightDip = 180;

    /// <summary>Default distance from the edge of the game screen or screen (DIP) </summary>
    private const double DefaultMarginDip = 16;

    /// <summary>Speed ​​lower limit</summary>
    private const double MinRate = 0.25;

    /// <summary>Speed ​​upper limit</summary>
    private const double MaxRate = 4;

    /// <summary>Interval to save progress during playback</summary>
    private static readonly TimeSpan ProgressSaveInterval = TimeSpan.FromSeconds(10);

    /// <summary>The time limit for pausing the automatic playback of web pages after automatically opening (milliseconds) </summary>
    private const long AutoplaySuppressMs = 10_000;

    /// <summary>The time limit for waiting for the video to load and resume after opening the webpage (milliseconds) </summary>
    private const long ResumeWindowMs = 30_000;

    /// <summary>The threshold for judging that the website has continued broadcasting by itself (seconds): no longer jumps when the position exceeds it after loading</summary>
    private const double SiteResumedThreshold = 3;

    private readonly AllConfig _allConfig;
    private readonly GuideLibraryStore _library;
    private readonly GameRuntimeService _runtimeService;
    private readonly TaskTriggerDispatcher _dispatcher;
    private readonly IMaskWindowHost _maskWindowHost;
    private readonly Func<IGuideWindowView> _windowFactory;
    private readonly Func<IGuideSubtitleView> _subtitleFactory;
    private readonly ILogger<GuideWindowService> _logger;

    /// <summary>
    /// Game window event monitoring
    /// </summary>
    private readonly GuideGameWatcher _watcher = new();

    /// <summary>
    /// Save progress regularly during playback
    /// </summary>
    private DispatcherTimer? _progressTimer;

    /// <summary>
    /// Automatically ends after mouse leaves in interactive mode
    /// </summary>
    private DispatcherTimer? _interactionExitTimer;

    /// <summary>
    /// After accidentally gaining focus, wait until the mouse is released before returning focus to the game.
    /// </summary>
    private DispatcherTimer? _focusRestoreTimer;

    /// <summary>Current small window, null when not opened</summary>
    private IGuideWindowView? _view;

    /// <summary>The web player of the current window</summary>
    private IGuidePlayer? _player;

    /// <summary>Subtitle floating window, created when it needs to be displayed for the first time</summary>
    private IGuideSubtitleView? _subtitleView;

    /// <summary>Hidden by user</summary>
    private bool _hiddenByUser;

    /// <summary> is hidden due to task running </summary>
    private bool _hiddenByTask;

    /// <summary>The user actively displays </summary> while the task is running.
    private bool _taskForceShown;

    /// <summary>Hidden because the game is minimized or switched to the background</summary>
    private bool _hiddenByGame;

    /// <summary>The user actively displays the game when the game is in the background, and clears it the next time the game changes to the foreground</summary>
    private bool _gameForceShown;

    /// <summary>Interactive Mode</summary>
    private bool _interaction;

    /// <summary>Whether the game is in the foreground before entering interactive mode, and then return the focus to the game when it ends</summary>
    private bool _returnFocusAfterInteraction;

    /// <summary>Hover the mouse over the small window</summary>
    private bool _pointerOver;

    /// <summary>When the mouse penetrates, the visible mouse pointer is located on the small window </summary>
    private bool _cursorInside;

    /// <summary>Whether temporary acceleration takes effect</summary>
    private bool _boostActive;

    /// <summary>Double speed before temporary acceleration</summary>
    private double _boostPreviousRate = 1;

    /// <summary>Top speed used for temporary acceleration</summary>
    private double _boostAppliedRate = 2;

    /// <summary>Temporary acceleration start time (TickCount64) </summary>
    private long _boostStartedAt;

    /// <summary> Pause once when the web page starts playing before this time (TickCount64) </summary>
    private long _suppressAutoplayUntil;

    /// <summary>Waiting for resumption request</summary>
    private PendingResume? _pendingResume;

    /// <summary>Current video identification</summary>
    private string? _currentVideoKey;

    /// <summary>Whether the last state was paused, used to save progress during pause</summary>
    private bool _lastPaused = true;

    /// <summary>Progress snapshot of the current video, regularly written to the viewing record</summary>
    private ProgressSnapshot? _progress;

    /// <summary>
    /// Waiting for resumption request
    /// </summary>
    /// <param name="Source">Open source</param>
    /// <param name="Until">Deadline (TickCount64) </param>
    private sealed record PendingResume(GuideOpenSource Source, long Until);

    /// <summary>
    /// progress snapshot
    /// </summary>
    private sealed record ProgressSnapshot(string VideoKey, string Title, string Url, double Position, double Duration, double Rate);

    public GuideWindowService(
        IConfigService configService,
        GuideLibraryStore library,
        GameRuntimeService runtimeService,
        TaskTriggerDispatcher dispatcher,
        IMaskWindowHost maskWindowHost,
        InstanceBootstrap instanceBootstrap,
        Func<IGuideWindowView> windowFactory,
        Func<IGuideSubtitleView> subtitleFactory,
        ILogger<GuideWindowService> logger)
    {
        _allConfig = configService.Get();
        _library = library;
        _runtimeService = runtimeService;
        _dispatcher = dispatcher;
        _maskWindowHost = maskWindowHost;
        _windowFactory = windowFactory;
        _subtitleFactory = subtitleFactory;
        _logger = logger;
        IsAvailable = instanceBootstrap.Context.IsRoot;
        State.IsTopmost = Config.Topmost;
        State.IsImmersive = Config.RememberImmersive && Config.Immersive;
    }

    /// <inheritdoc />
    public GuideWindowState State { get; } = new();

    /// <inheritdoc />
    public GuideWindowConfig Config => _allConfig.GuideWindowConfig;

    /// <inheritdoc />
    public bool IsAvailable { get; }

    /// <summary>
    /// Is the small window open?
    /// </summary>
    private bool IsOpen => _view is not null;

    #region 生命周期

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!IsAvailable)
        {
            return Task.CompletedTask;
        }

        RunOnUi(() =>
        {
            var dispatcher = Application.Current.Dispatcher;
            _progressTimer = new DispatcherTimer(ProgressSaveInterval, DispatcherPriority.Background, (_, _) => SaveProgress(), dispatcher);
            _interactionExitTimer = new DispatcherTimer(DispatcherPriority.Normal, dispatcher);
            _interactionExitTimer.Tick += (_, _) =>
            {
                _interactionExitTimer.Stop();
                EndInteractionCore(returnFocus: true);
            };
            _focusRestoreTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(80), DispatcherPriority.Normal, OnFocusRestoreTick, dispatcher);
            _focusRestoreTimer.Stop();

            Config.PropertyChanged += OnConfigChanged;
            _runtimeService.Started += OnRuntimeStarted;
            _runtimeService.Stopped += OnRuntimeStopped;
            _dispatcher.TaskModeChanged += OnTaskModeChanged;
            _maskWindowHost.StateChanged += OnMaskWindowStateChanged;
            // These two events are triggered synchronously in the callback of the system event hook. Once the exception is thrown back to the system, the entire process will crash. After Invoke, only the log will be recorded.
            _watcher.StateChanged += (s, e) => Invoke(() => OnGameStateChanged(s, e));
            _watcher.GameMoved += (s, e) => Invoke(() => OnGameMoved(s, e));

            // Screenshotter is already running at startup (e.g. via command line)
            if (_runtimeService.Current is not null)
            {
                OnRuntimeStarted(this, EventArgs.Empty);
            }
        });
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken)
    {
        SaveProgress();
        _library.Flush();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _watcher.Dispose();
    }

    #endregion

    #region 打开、显示与关闭

    /// <inheritdoc />
    public void Open(GuideOpenRequest? request = null) => RunOnUi(() => OpenCore(request));

    /// <inheritdoc />
    public void ToggleVisible() => RunOnUi(() =>
    {
        if (!IsOpen)
        {
            OpenCore(null);
            return;
        }

        if (State.IsShown)
        {
            HideCore();
            return;
        }

        ShowCore();
    });

    /// <inheritdoc />
    public void Hide() => RunOnUi(HideCore);

    /// <inheritdoc />
    public void Close() => RunOnUi(() =>
    {
        if (_view is not { } view)
        {
            return;
        }

        SaveProgress();
        _library.FlushInBackground();
        Config.WasOpen = false;
        // Disassociate first and then close the window: During window destruction, the backlog of system events (such as foreground window changes) and re-entry callbacks will be processed
        // At this time, the small window is considered closed, and the window being destroyed will no longer be positioned or displayed.
        ReleaseView();
        view.CloseWindow();
    });

    /// <inheritdoc />
    public void RestoreEmergency() => RunOnUi(() =>
    {
        if (!IsOpen)
        {
            OpenCore(null);
        }

        _hiddenByUser = false;
        _taskForceShown = _hiddenByTask;
        _gameForceShown = _hiddenByGame;
        EndBoost();
        if (_interaction)
        {
            EndInteractionCore(returnFocus: false);
        }

        if (State.IsImmersive)
        {
            SetImmersiveCore(false, showOsd: false);
        }

        if (State.IsSubtitleAdjusting)
        {
            State.IsSubtitleAdjusting = false;
        }

        Config.IsClickThrough = false;
        Config.Opacity = 1;
        Recompute();
        ApplyPosition();
        _view?.BringToTopmost();
        State.ShowOsd("Small window restored: mouse through is turned off, opacity 100%", 2500);
    });

    /// <summary>
    /// Open a small window or display an open small window; open a URL if there is one in the request
    /// </summary>
    private void OpenCore(GuideOpenRequest? request)
    {
        if (!IsAvailable)
        {
            Toast.Warning("The floating window can only be used in the main instance");
            return;
        }

        if (!WebViewRuntime.IsAvailable)
        {
            Toast.Warning("The floating window requires Microsoft Edge WebView2 to run, please install it and try again.");
            return;
        }

        var created = false;
        if (_view is null)
        {
            try
            {
                CreateView();
                created = true;
            }
            catch (Exception e)
            {
                _logger.LogError(e, "Failed to open floating window");
                Toast.Error($"Failed to open floating window: {e.Message}");
                return;
            }
        }

        // Automatically opening does not interrupt the game state; when the user actively opens it, it will be displayed even if it is currently automatically hidden.
        if (request?.Source != GuideOpenSource.AutoOpen)
        {
            _hiddenByUser = false;
            _taskForceShown = _hiddenByTask;
            _gameForceShown = _hiddenByGame;
        }

        var url = request?.Url;
        if (string.IsNullOrWhiteSpace(url) && created)
        {
            url = _library.LastUrl;
            if (string.IsNullOrWhiteSpace(url))
            {
                url = string.IsNullOrWhiteSpace(Config.HomeUrl) ? GuideWindowConfig.DefaultHomeUrl : Config.HomeUrl;
            }
        }

        if (!string.IsNullOrWhiteSpace(url))
        {
            NavigateCore(url, request?.Source ?? GuideOpenSource.User);
        }

        Recompute();
        if (created && !Config.AltHintShown)
        {
            Config.AltHintShown = true;
            State.ShowOsd("Tip: Hold down Alt and move the mouse to the small window in the game to operate", 4500);
        }
    }

    /// <summary>
    /// Create a small window and hook up web page events. The position is set before display.
    /// </summary>
    private void CreateView()
    {
        var view = _windowFactory();
        _view = view;
        _player = view.Player;
        _player.StateChanged += OnPlayerStateChanged;
        _player.SubtitleChanged += OnPlayerSubtitleChanged;
        _player.EventRaised += OnPlayerEventRaised;
        _player.SetZoom(Config.ZoomFactor);
        view.Closed += OnViewClosed;
        Config.WasOpen = true;
        State.IsOpen = true;
        State.NoticeText = string.Empty;
        ApplyPosition();
        _progressTimer?.Start();
    }

    /// <summary>
    /// User display window: Clear user hiding, and temporarily display it when automatically hidden
    /// </summary>
    private void ShowCore()
    {
        _hiddenByUser = false;
        _taskForceShown = _hiddenByTask;
        _gameForceShown = _hiddenByGame;
        Recompute();
    }

    /// <summary>
    /// The user hides the small window and retains the web page
    /// </summary>
    private void HideCore()
    {
        if (!IsOpen)
        {
            return;
        }

        _hiddenByUser = true;
        _taskForceShown = false;
        _gameForceShown = false;
        Recompute();
    }

    /// <summary>
    /// The small window does not clean up the status when the service is closed (the program exits); when the service is actively closed, it has been cleaned up and canceled the subscription before closing.
    /// </summary>
    private void OnViewClosed(object? sender, EventArgs e)
    {
        if (!ReferenceEquals(sender, _view))
        {
            return;
        }

        ReleaseView();
        _logger.LogDebug("The small floating window closes with the program");
    }

    /// <summary>
    /// Disassociate the service from the current small window and clean up the status. After that, the service considers the small window to be closed and no longer operates the window.
    /// The window reference is cleared before the window is closed, and the system event callback that re-enters during the closing process will no longer operate these two windows.
    /// </summary>
    private void ReleaseView()
    {
        if (_view is { } view)
        {
            view.Closed -= OnViewClosed;
        }

        if (_player is { } player)
        {
            player.StateChanged -= OnPlayerStateChanged;
            player.SubtitleChanged -= OnPlayerSubtitleChanged;
            player.EventRaised -= OnPlayerEventRaised;
        }

        _view = null;
        _player = null;
        _interaction = false;
        _boostActive = false;
        _pointerOver = false;
        _cursorInside = false;
        _pendingResume = null;
        _currentVideoKey = null;
        _progress = null;
        _progressTimer?.Stop();
        _interactionExitTimer?.Stop();
        _focusRestoreTimer?.Stop();
        var subtitleView = _subtitleView;
        _subtitleView = null;
        subtitleView?.CloseWindow();

        State.IsOpen = false;
        State.IsShown = false;
        State.IsInteraction = false;
        State.IsSubtitleAdjusting = false;
        State.HasVideo = false;
        State.IsPlaying = false;
        State.SubtitleText = string.Empty;
        State.NoticeText = string.Empty;
        State.Title = string.Empty;
        State.CurrentTime = 0;
        State.Duration = 0;
    }

    #endregion

    #region 播放控制

    /// <inheritdoc />
    public void TogglePlay() => RunOnUiAsync(async () =>
    {
        if (!RequirePlayer())
        {
            return;
        }

        var wasPlaying = State.IsPlaying;
        var result = await ExecuteAsync(GuidePlayerCommand.Toggle);
        if (!result.Ok)
        {
            ShowFailure(result);
            return;
        }

        State.IsPlaying = !wasPlaying;
        State.ShowOsd(wasPlaying ? "Suspended" : "play");
    });

    /// <inheritdoc />
    public void SeekBy(int direction) => RunOnUiAsync(async () =>
    {
        if (!RequirePlayer())
        {
            return;
        }

        var seconds = Math.Clamp(Config.SeekSeconds, 1, 60);
        var result = await ExecuteAsync(GuidePlayerCommand.SeekBy, seconds * Math.Sign(direction));
        if (!result.Ok)
        {
            ShowFailure(result);
            return;
        }

        var target = State.CurrentTime + seconds * Math.Sign(direction);
        State.CurrentTime = State.Duration > 0 ? Math.Clamp(target, 0, State.Duration) : Math.Max(0, target);
        State.ShowOsd($"{(direction > 0 ? "fast forward" : "Rewind")} {seconds}Second ·{State.TimeText}");
    });

    /// <inheritdoc />
    public void ChangeRate(int direction) => RunOnUiAsync(async () =>
    {
        if (!RequirePlayer())
        {
            return;
        }

        // Manually adjust the speed during temporary acceleration: use the speed before acceleration as the basis and end the temporary acceleration
        var current = _boostActive ? _boostPreviousRate : State.PlaybackRate;
        _boostActive = false;
        var step = Math.Clamp(Config.RateStep, 0.05, 1);
        var rate = Math.Round((current + step * Math.Sign(direction)) / step) * step;
        await SetRateCoreAsync(rate);
    });

    /// <inheritdoc />
    public void SetRate(double rate) => RunOnUiAsync(async () =>
    {
        if (!RequirePlayer())
        {
            return;
        }

        _boostActive = false;
        await SetRateCoreAsync(rate);
    });

    /// <summary>
    /// Set multiple speeds and show feedback
    /// </summary>
    private async Task SetRateCoreAsync(double rate)
    {
        rate = Math.Clamp(Math.Round(rate, 2), MinRate, MaxRate);
        var result = await ExecuteAsync(GuidePlayerCommand.SetRate, rate);
        if (!result.Ok)
        {
            ShowFailure(result);
            return;
        }

        State.PlaybackRate = rate;
        State.ShowOsd($"Double speed {rate:0.##}x");
    }

    /// <inheritdoc />
    public void BeginBoost() => RunOnUiAsync(async () =>
    {
        if (_boostActive || _player is null || !State.HasVideo || !State.IsShown && !State.IsPlaying)
        {
            return;
        }

        var previous = State.PlaybackRate;
        var boost = Math.Clamp(Config.BoostRate, 1.25, MaxRate);
        _boostActive = true;
        _boostPreviousRate = previous;
        _boostAppliedRate = boost;
        _boostStartedAt = Environment.TickCount64;
        var result = await ExecuteAsync(GuidePlayerCommand.SetRate, boost);
        if (!result.Ok)
        {
            _boostActive = false;
            ShowFailure(result);
            return;
        }

        State.PlaybackRate = boost;
        State.ShowOsd($"Temporary acceleration {boost:0.##}x", 800);
    });

    /// <inheritdoc />
    public void EndBoost() => RunOnUiAsync(async () =>
    {
        if (!_boostActive)
        {
            return;
        }

        _boostActive = false;
        var previous = _boostPreviousRate;
        var result = await ExecuteAsync(GuidePlayerCommand.SetRate, previous);
        if (result.Ok)
        {
            State.PlaybackRate = previous;
            State.ShowOsd($"Double speed {previous:0.##}x", 800);
        }
    });

    /// <inheritdoc />
    public void ChangeVolume(int direction) => RunOnUiAsync(async () =>
    {
        if (!RequirePlayer())
        {
            return;
        }

        var step = Math.Clamp(Config.VolumeStep, 0.01, 0.5);
        var volume = Math.Clamp(Math.Round((State.Volume + step * Math.Sign(direction)) * 100) / 100, 0, 1);
        var result = await ExecuteAsync(GuidePlayerCommand.SetVolume, volume);
        if (!result.Ok)
        {
            ShowFailure(result);
            return;
        }

        if (direction > 0 && _player!.IsMuted)
        {
            _player.IsMuted = false;
            State.IsMuted = false;
        }

        State.Volume = volume;
        State.ShowOsd($"volume{Math.Round(volume * 100)}%");
    });

    /// <inheritdoc />
    public void ToggleMute() => RunOnUi(() =>
    {
        if (!RequirePlayer())
        {
            return;
        }

        _player!.IsMuted = !_player.IsMuted;
        State.IsMuted = _player.IsMuted;
        State.ShowOsd(State.IsMuted ? "muted" : "Unmute");
    });

    /// <inheritdoc />
    public void SwitchEpisode(int offset) => RunOnUiAsync(async () =>
    {
        if (!RequirePlayer())
        {
            return;
        }

        var result = await ExecuteAsync(offset > 0 ? GuidePlayerCommand.NextEpisode : GuidePlayerCommand.PrevEpisode);
        if (!result.Ok)
        {
            ShowFailure(result);
            return;
        }

        EndBoost();
        State.ShowOsd(offset > 0 ? "next episode" : "Previous episode");
    });

    /// <inheritdoc />
    public void ToggleImmersive() => RunOnUi(() =>
    {
        if (!RequirePlayer())
        {
            return;
        }

        SetImmersiveCore(!State.IsImmersive, showOsd: true);
    });

    /// <summary>
    /// Enter or exit immersive mode; adjust the height of the small window according to the video ratio when entering
    /// </summary>
    private void SetImmersiveCore(bool immersive, bool showOsd)
    {
        State.IsImmersive = immersive;
        if (Config.RememberImmersive)
        {
            Config.Immersive = immersive;
        }

        _ = ExecuteAsync(GuidePlayerCommand.SetImmersive, immersive ? 1 : 0);
        if (immersive && Config.LockAspectInImmersive)
        {
            FitHeightToVideo();
        }

        if (showOsd)
        {
            State.ShowOsd(immersive ? "Immersion mode: on" : "Immersion Mode: Off");
        }
    }

    /// <summary>
    /// Adjust the height of the small window according to the video aspect ratio, keeping the docking angle unchanged
    /// </summary>
    private void FitHeightToVideo()
    {
        if (_view is not { } view || !view.TryGetBounds(out var bounds) || State.AspectRatio <= 0)
        {
            return;
        }

        var height = (int)Math.Round(bounds.Width / State.AspectRatio);
        var minHeight = (int)Math.Round(MinHeightDip * SystemScale);
        height = Math.Max(height, minHeight);
        if (Math.Abs(height - bounds.Height) <= 1)
        {
            return;
        }

        var keepBottom = Config.PositionMode == GuidePositionMode.FollowGame && _watcher.IsAttached
                         && Config.FollowAnchor is GuideAnchor.BottomLeft or GuideAnchor.BottomRight;
        var top = keepBottom ? bounds.Bottom - height : bounds.Top;
        view.SetBounds(new RECT(bounds.Left, top, bounds.Right, top + height));
        CommitBoundsCore();
    }

    /// <inheritdoc />
    public void ToggleDanmaku() => RunOnUiAsync(async () =>
    {
        if (!RequirePlayer())
        {
            return;
        }

        if (State.Danmaku is not { } danmaku)
        {
            State.ShowOsd("The current page does not support the barrage switch");
            return;
        }

        var result = await ExecuteAsync(GuidePlayerCommand.SetDanmaku, danmaku ? 0 : 1);
        if (!result.Ok)
        {
            ShowFailure(result);
            return;
        }

        State.Danmaku = !danmaku;
        State.ShowOsd(danmaku ? "Barrage: Off" : "Barrage: On");
    });

    #endregion

    #region 窗口与输入模式

    /// <inheritdoc />
    public void ToggleClickThrough() => RunOnUi(() =>
    {
        var enable = !Config.IsClickThrough;
        Config.IsClickThrough = enable;
        if (enable && _interaction)
        {
            EndInteractionCore(returnFocus: true);
        }

        var hotkey = HotkeyText(_allConfig.HotKeyConfig.GuideClickThroughHotkey);
        State.ShowOsd(enable
            ? $"Mouse penetration: on{(hotkey.Length > 0 ? $"（{hotkey}closure)" : "(can be restored in the tray menu)")}"
            : "Mouse Penetration: Off", enable ? 2500 : 1200);
    });

    /// <inheritdoc />
    public void ToggleInteraction() => RunOnUi(() =>
    {
        if (_interaction)
        {
            EndInteractionCore(returnFocus: true);
            return;
        }

        if (BeginInteractionCore())
        {
            State.ShowOsd("Interactive mode: You can enter text and automatically return to the game after the mouse is removed.", 2000);
        }
    });

    /// <inheritdoc />
    public void BeginInteraction() => RunOnUi(() => BeginInteractionCore());

    /// <inheritdoc />
    public void EndInteraction() => RunOnUi(() => EndInteractionCore(returnFocus: true));

    /// <summary>
    /// Enter interactive mode: display small window, cancel penetration and activate window
    /// </summary>
    /// <returns>Returns true</returns> when already in or successfully entering interactive mode
    private bool BeginInteractionCore()
    {
        if (_view is not { } view)
        {
            return false;
        }

        if (_interaction)
        {
            return true;
        }

        if (!State.IsShown)
        {
            ShowCore();
        }

        _returnFocusAfterInteraction = _watcher.IsAttached && (_watcher.IsGameForeground || _watcher.LastExternalForegroundWasGame);
        _interaction = true;
        Recompute();
        view.ActivateForInput();
        // When entering interactive mode, the mouse may not be on the small window yet. Give it some time to move it over.
        RestartInteractionExitTimer(_pointerOver ? 0 : Math.Max(5, Config.InteractionAutoExitSeconds));
        return true;
    }

    /// <summary>
    /// End the interactive mode and restore the original input state
    /// </summary>
    /// <param name="returnFocus">Whether to return focus to the game when the game is in the foreground before entering</param>
    private void EndInteractionCore(bool returnFocus)
    {
        if (!_interaction)
        {
            return;
        }

        _interaction = false;
        _interactionExitTimer?.Stop();
        Recompute();
        if (returnFocus && _returnFocusAfterInteraction)
        {
            _watcher.FocusGame();
        }
    }

    /// <summary>
    /// Restart the automatic end timing of interactive mode; stop timing when seconds is 0
    /// </summary>
    private void RestartInteractionExitTimer(int seconds)
    {
        if (_interactionExitTimer is null)
        {
            return;
        }

        _interactionExitTimer.Stop();
        if (!_interaction || seconds <= 0 || Config.InteractionAutoExitSeconds <= 0)
        {
            return;
        }

        _interactionExitTimer.Interval = TimeSpan.FromSeconds(seconds);
        _interactionExitTimer.Start();
    }

    /// <inheritdoc />
    public void ToggleSubtitle() => RunOnUi(() =>
    {
        Config.SubtitleWindowEnabled = !Config.SubtitleWindowEnabled;
        State.ShowOsd(Config.SubtitleWindowEnabled
            ? State.HasSubtitle ? "Subtitle floating window: On" : "Subtitle floating window: On (the current video has no subtitles)"
            : "Subtitle floating window: off");
    });

    /// <inheritdoc />
    public void ChangeOpacity(int direction) => RunOnUi(() =>
    {
        var opacity = Math.Clamp(Math.Round((Config.Opacity + 0.1 * Math.Sign(direction)) * 10) / 10,
            GuideWindowPresentation.MinOpacity, 1);
        Config.Opacity = opacity;
        State.ShowOsd(_pointerOver && !_interaction
            ? $"opacity{Math.Round(opacity * 100)}% (takes effect after the mouse is moved away)"
            : $"opacity{Math.Round(opacity * 100)}%");
    });

    /// <inheritdoc />
    public void ToggleTopmost() => RunOnUi(() =>
    {
        Config.Topmost = !Config.Topmost;
        State.ShowOsd(Config.Topmost ? "Always on top: On" : "Always on top: Off");
    });

    /// <inheritdoc />
    public void SetPointerOver(bool over) => RunOnUi(() =>
    {
        if (_pointerOver == over)
        {
            return;
        }

        _pointerOver = over;
        if (_interaction)
        {
            RestartInteractionExitTimer(over ? 0 : Config.InteractionAutoExitSeconds);
        }

        Recompute();
    });

    /// <inheritdoc />
    public void SetCursorInside(bool inside) => RunOnUi(() =>
    {
        if (_cursorInside == inside)
        {
            return;
        }

        _cursorInside = inside;
        Recompute();
    });

    /// <inheritdoc />
    public void OnUnexpectedActivation() => RunOnUi(() =>
    {
        if (_interaction || !_watcher.IsAttached || !_watcher.LastExternalForegroundWasGame)
        {
            return;
        }

        _focusRestoreTimer?.Start();
    });

    /// <summary>
    /// Wait for all mouse buttons to be released before returning focus to the game to avoid interrupting ongoing clicking or dragging.
    /// </summary>
    private void OnFocusRestoreTick(object? sender, EventArgs e)
    {
        if (_interaction || _view is null)
        {
            _focusRestoreTimer?.Stop();
            return;
        }

        const int vkLButton = 0x01;
        const int vkRButton = 0x02;
        if ((User32.GetAsyncKeyState(vkLButton) & 0x8000) != 0 || (User32.GetAsyncKeyState(vkRButton) & 0x8000) != 0)
        {
            return;
        }

        _focusRestoreTimer?.Stop();
        if ((nint)User32.GetForegroundWindow() == _view.Handle)
        {
            _watcher.FocusGame();
        }
    }

    #endregion

    #region 位置

    /// <inheritdoc />
    public void CommitBounds() => RunOnUi(CommitBoundsCore);

    /// <inheritdoc />
    public void SetPositionMode(GuidePositionMode mode) => RunOnUi(() =>
    {
        if (Config.PositionMode == mode)
        {
            return;
        }

        Config.PositionMode = mode;
        CommitBoundsCore();
        State.ShowOsd(mode == GuidePositionMode.FollowGame ? "Location: Follow the game window" : "Location: free placement");
    });

    /// <inheritdoc />
    public void Dock(GuideAnchor anchor) => RunOnUi(() =>
    {
        if (_view is not { } view || !view.TryGetBounds(out var bounds))
        {
            return;
        }

        var margin = (int)Math.Round(DefaultMarginDip * SystemScale);
        if (Config.PositionMode == GuidePositionMode.FollowGame && _watcher.IsAttached)
        {
            Config.FollowAnchor = anchor;
            Config.FollowOffsetX = margin;
            Config.FollowOffsetY = margin;
        }
        else
        {
            var area = FormsScreen.FromHandle(view.Handle).WorkingArea;
            var (left, top) = PlaceAtCorner(anchor, area.Left, area.Top, area.Right, area.Bottom, bounds.Width, bounds.Height, margin, margin);
            Config.FreeLeft = left;
            Config.FreeTop = top;
        }

        ApplyPosition();
        CommitBoundsCore();
        State.ShowOsd($"Docked to {AnchorName(anchor)}");
    });

    /// <inheritdoc />
    public void MoveToMonitor(int monitorIndex) => RunOnUi(() =>
    {
        var screens = FormsScreen.AllScreens;
        if (_view is not { } view || monitorIndex < 0 || monitorIndex >= screens.Length || !view.TryGetBounds(out var bounds))
        {
            return;
        }

        var area = screens[monitorIndex].WorkingArea;
        var margin = (int)Math.Round(DefaultMarginDip * SystemScale);
        var width = Math.Min(bounds.Width, area.Width);
        var height = Math.Min(bounds.Height, area.Height);
        Config.PositionMode = GuidePositionMode.Free;
        Config.FreeLeft = area.Right - margin - width;
        Config.FreeTop = area.Top + margin;
        Config.WindowWidth = width;
        Config.WindowHeight = height;
        ApplyPosition();
        State.ShowOsd($"Moved to monitor{monitorIndex + 1}");
    });

    /// <summary>
    /// Save the current position and size of the small window: follow mode records the docking angle and offset, and records the screen position for use when there is no game window
    /// </summary>
    private void CommitBoundsCore()
    {
        if (_view is not { } view || !view.TryGetBounds(out var bounds))
        {
            return;
        }

        Config.WindowWidth = bounds.Width;
        Config.WindowHeight = bounds.Height;
        Config.FreeLeft = bounds.Left;
        Config.FreeTop = bounds.Top;
        if (Config.PositionMode != GuidePositionMode.FollowGame || !_watcher.TryGetGameRect(out var game))
        {
            return;
        }

        var centerX = (bounds.Left + bounds.Right) / 2;
        var centerY = (bounds.Top + bounds.Bottom) / 2;
        var left = centerX < (game.Left + game.Right) / 2;
        var top = centerY < (game.Top + game.Bottom) / 2;
        var anchor = (left, top) switch
        {
            (true, true) => GuideAnchor.TopLeft,
            (false, true) => GuideAnchor.TopRight,
            (true, false) => GuideAnchor.BottomLeft,
            _ => GuideAnchor.BottomRight,
        };
        Config.FollowAnchor = anchor;
        Config.FollowOffsetX = left ? bounds.Left - game.Left : game.Right - bounds.Right;
        Config.FollowOffsetY = top ? bounds.Top - game.Top : game.Bottom - bounds.Bottom;
    }

    /// <summary>
    /// Place the small window where it should be according to the configuration
    /// </summary>
    private void ApplyPosition()
    {
        _view?.SetBounds(ComputeBounds());
    }

    /// <summary>
    /// Calculate the position and size (physical pixels) of the small window in position mode and clip back to the visible workspace
    /// </summary>
    private RECT ComputeBounds()
    {
        var scale = SystemScale;
        var minWidth = (int)Math.Round(MinWidthDip * scale);
        var minHeight = (int)Math.Round(MinHeightDip * scale);
        var width = Math.Max(Config.WindowWidth ?? (int)Math.Round(DefaultWidthDip * scale), minWidth);
        var height = Math.Max(Config.WindowHeight ?? (int)Math.Round(DefaultHeightDip * scale), minHeight);
        var margin = (int)Math.Round(DefaultMarginDip * scale);

        int left, top;
        if (Config.PositionMode == GuidePositionMode.FollowGame && _watcher.TryGetGameRect(out var game))
        {
            (left, top) = PlaceAtCorner(Config.FollowAnchor, game.Left, game.Top, game.Right, game.Bottom, width, height,
                Config.FollowOffsetX ?? margin, Config.FollowOffsetY ?? margin);
        }
        else if (Config.FreeLeft is { } freeLeft && Config.FreeTop is { } freeTop)
        {
            left = freeLeft;
            top = freeTop;
        }
        else
        {
            var area = FormsScreen.PrimaryScreen?.WorkingArea ?? new System.Drawing.Rectangle(0, 0, 1920, 1080);
            left = area.Right - margin - width;
            top = area.Top + margin;
        }

        (left, top) = EnsureVisible(left, top, width, height);
        return new RECT(left, top, left + width, top + height);
    }

    /// <summary>
    /// Calculate the coordinates of the upper left corner when placed in a corner of the area
    /// </summary>
    private static (int Left, int Top) PlaceAtCorner(GuideAnchor anchor, int areaLeft, int areaTop, int areaRight, int areaBottom,
        int width, int height, int offsetX, int offsetY) => anchor switch
    {
        GuideAnchor.TopLeft => (areaLeft + offsetX, areaTop + offsetY),
        GuideAnchor.TopRight => (areaRight - offsetX - width, areaTop + offsetY),
        GuideAnchor.BottomLeft => (areaLeft + offsetX, areaBottom - offsetY - height),
        _ => (areaRight - offsetX - width, areaBottom - offsetY - height),
    };

    /// <summary>
    /// At least an area the size of the window bar at the top of the small window falls within a certain workspace, otherwise it will be clipped to the nearest workspace (the rules are the same as WindowResizeBehavior)
    /// </summary>
    private static (int Left, int Top) EnsureVisible(int left, int top, int width, int height)
    {
        var screens = FormsScreen.AllScreens;
        if (screens.Length == 0)
        {
            return (left, top);
        }

        var visibleWidth = Math.Min(width, 120);
        var visibleHeight = Math.Min(height, 24);
        var titleBar = new System.Drawing.Rectangle(left, top, width, visibleHeight);
        if (screens.Any(screen => System.Drawing.Rectangle.Intersect(titleBar, screen.WorkingArea) is var hit
                                  && hit.Width >= visibleWidth && hit.Height >= visibleHeight))
        {
            return (left, top);
        }

        var area = screens
            .Select(screen => screen.WorkingArea)
            .OrderBy(work => DistanceSquared(left, top, work))
            .First();
        var correctedLeft = width <= area.Width ? Math.Clamp(left, area.Left, area.Right - width) : area.Left;
        var correctedTop = height <= area.Height ? Math.Clamp(top, area.Top, area.Bottom - height) : area.Top;
        return (correctedLeft, correctedTop);
    }

    /// <summary>
    /// Square distance from point to rectangle
    /// </summary>
    private static double DistanceSquared(int x, int y, System.Drawing.Rectangle rect)
    {
        var dx = x < rect.Left ? rect.Left - x : x > rect.Right ? x - rect.Right : 0d;
        var dy = y < rect.Top ? rect.Top - y : y > rect.Bottom ? y - rect.Bottom : 0d;
        return dx * dx + dy * dy;
    }

    /// <summary>
    /// System DPI scaling: Conversion of interface units to physical pixels
    /// </summary>
    private static double SystemScale
    {
        get
        {
            var scale = DpiHelper.GetScale().X;
            return scale > 0 ? scale : 1;
        }
    }

    /// <summary>
    /// The Chinese name of the docking corner
    /// </summary>
    private static string AnchorName(GuideAnchor anchor) => anchor switch
    {
        GuideAnchor.TopLeft => "upper left corner",
        GuideAnchor.TopRight => "upper right corner",
        GuideAnchor.BottomLeft => "lower left corner",
        _ => "lower right corner",
    };

    #endregion

    #region 网页、收藏与剪贴板

    /// <inheritdoc />
    public void ToggleFavorite() => RunOnUi(() =>
    {
        if (!RequirePlayer())
        {
            return;
        }

        if (string.IsNullOrEmpty(_currentVideoKey))
        {
            State.ShowOsd("The current page is not a video and cannot be saved");
            return;
        }

        var url = GuideLinkResolver.Normalize(State.Url);
        var favorite = _library.ToggleFavorite(_currentVideoKey, State.Title, url);
        State.IsFavorite = favorite;
        State.ShowOsd(favorite ? "Collected" : "Canceled favorites");
    });

    /// <inheritdoc />
    public void OpenFromClipboard() => RunOnUi(() =>
    {
        string? text = null;
        try
        {
            if (Clipboard.ContainsText())
            {
                text = Clipboard.GetText();
            }
        }
        catch (Exception e)
        {
            // Reading will fail when the clipboard is occupied by other programs
            _logger.LogDebug(e, "Failed to read clipboard");
        }

        if (!GuideLinkResolver.TryResolve(text, allowAnyUrl: true, out var link))
        {
            if (State.IsShown)
            {
                State.ShowOsd("There is no link to open in the clipboard");
            }
            else
            {
                Toast.Information("There is no link to open in the clipboard");
            }

            return;
        }

        OpenCore(new GuideOpenRequest(link.Url, GuideOpenSource.Clipboard));
    });

    /// <inheritdoc />
    public void NavigateFromInput(string input) => RunOnUi(() =>
    {
        var url = GuideLinkResolver.FromAddressInput(input);
        if (url is null)
        {
            return;
        }

        OpenCore(new GuideOpenRequest(url, GuideOpenSource.Address));
    });

    /// <inheritdoc />
    public void GoBack() => RunOnUi(() =>
    {
        if (_player is { CanGoBack: true } player)
        {
            player.GoBack();
        }
    });

    /// <inheritdoc />
    public void Reload() => RunOnUi(() => _player?.Reload());

    /// <inheritdoc />
    public void ReloadAfterCrash() => RunOnUi(() =>
    {
        State.NoticeText = string.Empty;
        _player?.Reload();
    });

    /// <inheritdoc />
    public void SetZoom(double factor) => RunOnUi(() =>
    {
        Config.ZoomFactor = Math.Clamp(factor, 0.5, 2);
        State.ShowOsd($"Web page zoom{Math.Round(Config.ZoomFactor * 100)}%");
    });

    /// <summary>
    /// Open the URL: first save the progress of the current video and record the processing methods of resumption and automatic playback.
    /// </summary>
    private void NavigateCore(string url, GuideOpenSource source)
    {
        if (_player is null)
        {
            return;
        }

        SaveProgress();
        var now = Environment.TickCount64;
        _pendingResume = new PendingResume(source, now + ResumeWindowMs);
        _suppressAutoplayUntil = source == GuideOpenSource.AutoOpen ? now + AutoplaySuppressMs : 0;
        State.Url = url;
        State.NoticeText = string.Empty;
        _player.Navigate(url);
    }

    #endregion

    #region 字幕浮窗

    /// <inheritdoc />
    public void BeginSubtitleAdjust() => RunOnUi(() =>
    {
        if (!IsOpen)
        {
            Toast.Information("Please open the floating window first");
            return;
        }

        State.IsSubtitleAdjusting = true;
        UpdateSubtitleWindow();
    });

    /// <inheritdoc />
    public void EndSubtitleAdjust() => RunOnUi(() =>
    {
        State.IsSubtitleAdjusting = false;
        UpdateSubtitleWindow();
    });

    /// <summary>
    /// Press the switch, subtitle text and small window status to display or hide the subtitle floating window
    /// </summary>
    private void UpdateSubtitleWindow()
    {
        var shouldShow = IsOpen && State.IsShown
                                && (State.IsSubtitleAdjusting || Config.SubtitleWindowEnabled && State.HasSubtitle);
        if (shouldShow)
        {
            _subtitleView ??= _subtitleFactory();
            UpdateSubtitleAnchor();
            if (!_subtitleView.IsShown)
            {
                _subtitleView.ShowWithoutActivation();
                _subtitleView.BringToTopmost();
            }

            return;
        }

        if (_subtitleView is { IsShown: true } subtitleView)
        {
            subtitleView.HideWindow();
        }
    }

    /// <summary>
    /// Positioning reference of subtitle floating window: game screen, main monitor workspace when there is no game window
    /// </summary>
    private void UpdateSubtitleAnchor()
    {
        if (_subtitleView is null)
        {
            return;
        }

        if (_watcher.TryGetGameRect(out var game))
        {
            _subtitleView.UpdateAnchor(game);
            return;
        }

        var area = FormsScreen.PrimaryScreen?.WorkingArea ?? new System.Drawing.Rectangle(0, 0, 1920, 1080);
        _subtitleView.UpdateAnchor(new RECT(area.Left, area.Top, area.Right, area.Bottom));
    }

    #endregion

    #region 状态计算

    /// <summary>
    /// Summarize all inputs, calculate and apply the display status of the small window
    /// </summary>
    private void Recompute()
    {
        var presentation = GuideWindowPresentation.Compute(new GuidePresentationInput(
            IsOpen,
            _hiddenByUser,
            _hiddenByTask,
            _taskForceShown,
            _hiddenByGame && !_gameForceShown,
            _interaction,
            Config.IsClickThrough,
            _pointerOver,
            _cursorInside,
            Config.SmartFadeEnabled,
            Config.Opacity,
            Config.SmartFadeOpacity));

        var wasShown = State.IsShown;
        State.IsOpen = IsOpen;
        State.IsShown = presentation.Visible;
        State.IsClickThrough = presentation.ClickThrough;
        State.IsActivatable = presentation.Activatable;
        State.Opacity = presentation.Opacity;
        State.IsBarAllowed = presentation.BarAllowed;
        State.IsInteraction = _interaction;
        State.IsTopmost = Config.Topmost;
        State.IsHiddenByUser = _hiddenByUser;
        State.IsHiddenByTask = _hiddenByTask && !_taskForceShown;
        State.IsHiddenByGame = _hiddenByGame && !_gameForceShown;

        if (_view is { } view)
        {
            if (presentation.Visible && !view.IsShown)
            {
                ApplyPosition();
                view.ShowWithoutActivation();
                view.BringToTopmost();
            }
            else if (!presentation.Visible && view.IsShown)
            {
                view.HideWindow();
            }
        }

        if (wasShown && !presentation.Visible)
        {
            OnBecameHidden();
        }

        UpdateSubtitleWindow();
    }

    /// <summary>
    /// The small window changes from displayed to hidden: end the temporary state, save the progress, and pause according to the setting
    /// </summary>
    private void OnBecameHidden()
    {
        _pointerOver = false;
        _cursorInside = false;
        EndBoost();
        if (_interaction)
        {
            EndInteractionCore(returnFocus: false);
        }

        SaveProgress();
        _library.FlushInBackground();
        if (Config.PauseWhenHidden && !State.IsHiddenByTask && State.IsPlaying)
        {
            _ = ExecuteAsync(GuidePlayerCommand.Pause);
        }
    }

    /// <summary>
    /// Configuration changes: recalculate display status, or synchronize settings to web pages
    /// </summary>
    private void OnConfigChanged(object? sender, PropertyChangedEventArgs e)
    {
        RunOnUi(() =>
        {
            switch (e.PropertyName)
            {
                case nameof(GuideWindowConfig.Opacity):
                case nameof(GuideWindowConfig.IsClickThrough):
                case nameof(GuideWindowConfig.Topmost):
                case nameof(GuideWindowConfig.SmartFadeEnabled):
                case nameof(GuideWindowConfig.SmartFadeOpacity):
                    Recompute();
                    if (e.PropertyName == nameof(GuideWindowConfig.Topmost) && Config.Topmost)
                    {
                        _view?.BringToTopmost();
                    }

                    break;
                case nameof(GuideWindowConfig.HideWhenGameInactive):
                case nameof(GuideWindowConfig.KeepVisibleOnOtherMonitor):
                    EvaluateGameState();
                    break;
                case nameof(GuideWindowConfig.ZoomFactor):
                    _player?.SetZoom(Config.ZoomFactor);
                    break;
                case nameof(GuideWindowConfig.SubtitleWindowEnabled):
                case nameof(GuideWindowConfig.HidePageSubtitle):
                    _ = ExecuteAsync(GuidePlayerCommand.SetPageSubtitleHidden,
                        Config.SubtitleWindowEnabled && Config.HidePageSubtitle ? 1 : 0);
                    UpdateSubtitleWindow();
                    break;
                case nameof(GuideWindowConfig.AutoEnableChineseSubtitle):
                    _ = ExecuteAsync(GuidePlayerCommand.SetAutoSubtitle, Config.AutoEnableChineseSubtitle ? 1 : 0);
                    break;
                case nameof(GuideWindowConfig.PositionMode):
                    ApplyPosition();
                    break;
                case nameof(GuideWindowConfig.RememberImmersive):
                    Config.Immersive = Config.RememberImmersive && State.IsImmersive;
                    break;
            }
        });
    }

    #endregion

    #region 游戏与任务联动

    /// <summary>
    /// Bind the screenshot maker to the game window: hook up the monitor and automatically open according to the settings
    /// </summary>
    private void OnRuntimeStarted(object? sender, EventArgs e)
    {
        var runtime = _runtimeService.Current;
        if (runtime is null || runtime.Kind != GameRuntimeKind.Win32Window)
        {
            return;
        }

        _watcher.Attach(runtime.Window);
        EvaluateGameState();
        if (IsOpen)
        {
            ApplyPosition();
            return;
        }

        var autoOpen = Config.AutoOpenOnGameStart switch
        {
            GuideAutoOpenMode.Always => true,
            GuideAutoOpenMode.RestoreLast => Config.WasOpen,
            _ => false,
        };
        if (autoOpen)
        {
            OpenCore(new GuideOpenRequest(null, GuideOpenSource.AutoOpen));
            _suppressAutoplayUntil = Environment.TickCount64 + AutoplaySuppressMs;
        }
    }

    /// <summary>
    /// Unbinding the screenshot maker: Unblock monitoring and no longer hide it according to game status
    /// </summary>
    private void OnRuntimeStopped(object? sender, EventArgs e)
    {
        _watcher.Detach();
        _hiddenByGame = false;
        _gameForceShown = false;
        Recompute();
    }

    /// <summary>
    /// Game foreground or minimized state changes
    /// </summary>
    private void OnGameStateChanged(object? sender, EventArgs e)
    {
        var gameForeground = _watcher.IsGameForeground;
        if (gameForeground && _interaction)
        {
            // The user clicks back to the game: the interactive mode ends and the focus is already on the game.
            EndInteractionCore(returnFocus: false);
        }

        if (!gameForeground)
        {
            // Keyboard and mouse monitoring only reports release when the game is in the foreground. Temporary acceleration ends after switching away to avoid continuous acceleration.
            EndBoost();
        }

        _gameForceShown = false;
        EvaluateGameState();
        if (gameForeground && State.IsShown)
        {
            _view?.BringToTopmost();
            _subtitleView?.BringToTopmost();
        }
    }

    /// <summary>
    /// Determine whether to automatically hide according to the game window status (see section 9.1 of the design document)
    /// </summary>
    private void EvaluateGameState()
    {
        bool hidden;
        if (!_watcher.IsAttached || !Config.HideWhenGameInactive)
        {
            hidden = false;
        }
        else if (_watcher.IsGameMinimized)
        {
            hidden = true;
        }
        else if (_watcher.IsGameForeground)
        {
            hidden = false;
        }
        else if (GuideGameWatcher.IsForegroundOwnedByBetterGi())
        {
            // Remains unchanged when the foreground is BetterGI itself (main interface, small window in interactive mode)
            hidden = _hiddenByGame;
        }
        else if (Config.KeepVisibleOnOtherMonitor && _view is { } view
                                                   && !GuideGameWatcher.IsOnSameMonitor(view.Handle, _watcher.GameHandle))
        {
            hidden = false;
        }
        else
        {
            hidden = true;
        }

        _hiddenByGame = hidden;
        Recompute();
    }

    /// <summary>
    /// Game window movement or scaling: position synchronization in follow mode, subtitle floating window synchronization reference area
    /// </summary>
    private void OnGameMoved(object? sender, EventArgs e)
    {
        if (IsOpen && Config.PositionMode == GuidePositionMode.FollowGame && State.IsShown)
        {
            ApplyPosition();
        }

        UpdateSubtitleAnchor();
    }

    /// <summary>
    /// After the mask is displayed or moved, it will be brought to the top, and then the small window and subtitle floating window will be reset to the top.
    /// </summary>
    private void OnMaskWindowStateChanged(object? sender, MaskWindowState e)
    {
        if (!State.IsShown || !Config.Topmost)
        {
            return;
        }

        _view?.BringToTopmost();
        _subtitleView?.BringToTopmost();
    }

    /// <summary>
    /// Task mode change (triggered on the task thread): pause and hide at the beginning, resume by setting after the end
    /// </summary>
    private void OnTaskModeChanged(object? sender, bool inTask)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted)
        {
            return;
        }

        // Delivered with highest priority, hidden until first click of task
        _ = dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() => ApplyTaskMode(inTask)));
    }

    /// <summary>
    /// Apply task mode changes in the interface thread
    /// </summary>
    private void ApplyTaskMode(bool inTask)
    {
        if (inTask)
        {
            EndBoost();
            if (_interaction)
            {
                EndInteractionCore(returnFocus: false);
            }

            if (Config.PauseDuringTask && State.IsPlaying)
            {
                _ = ExecuteAsync(GuidePlayerCommand.Pause);
            }

            if (Config.HideDuringTask)
            {
                _hiddenByTask = true;
                _taskForceShown = false;
            }
        }
        else
        {
            if (_hiddenByTask && !Config.RestoreAfterTask && !_taskForceShown)
            {
                _hiddenByUser = true;
            }

            _hiddenByTask = false;
            _taskForceShown = false;
        }

        Recompute();
    }

    #endregion

    #region 网页事件

    /// <summary>
    /// Report playback status on web page
    /// </summary>
    private void OnPlayerStateChanged(object? sender, GuidePlayerState state)
    {
        State.Title = state.Title;
        if (!string.IsNullOrEmpty(state.Href))
        {
            State.Url = state.Href;
            if (state.Href.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                _library.SetLastUrl(state.Href);
            }
        }

        State.HasVideo = state.HasVideo;
        State.IsPlaying = state.HasVideo && !state.Paused;
        State.Duration = state.Duration;
        State.CurrentTime = state.CurrentTime;
        State.PlaybackRate = state.PlaybackRate;
        State.Volume = state.Volume;
        State.IsMuted = _player?.IsMuted ?? false;
        State.CanGoBack = _player?.CanGoBack ?? false;
        State.HasPrevEpisode = state.HasPrevEpisode;
        State.HasNextEpisode = state.HasNextEpisode;
        State.EpisodeText = state.EpisodeCount > 1 && state.EpisodeIndex > 0 ? $"P{state.EpisodeIndex}/{state.EpisodeCount}" : string.Empty;
        State.Danmaku = state.Danmaku;
        State.AspectRatio = state.VideoWidth > 0 && state.VideoHeight > 0 ? state.VideoWidth / state.VideoHeight : 16d / 9d;

        if (!string.Equals(state.VideoKey, _currentVideoKey, StringComparison.Ordinal))
        {
            OnVideoKeyChanged(state.VideoKey);
        }

        State.IsFavorite = _library.IsFavorite(_currentVideoKey);

        // During the temporary acceleration period, the user changed the speed on the web page: it will not be restored and the user's new speed will be respected.
        if (_boostActive && Environment.TickCount64 - _boostStartedAt > 800
                         && Math.Abs(state.PlaybackRate - _boostAppliedRate) > 0.01)
        {
            _boostActive = false;
        }

        // When the web page is automatically opened, it will automatically play and pause once for the first time to avoid sudden sounds when entering the game.
        if (state.HasVideo && !state.Paused && _suppressAutoplayUntil > 0)
        {
            if (Environment.TickCount64 < _suppressAutoplayUntil)
            {
                _ = ExecuteAsync(GuidePlayerCommand.Pause);
            }

            _suppressAutoplayUntil = 0;
        }

        TryResume(state);

        if (state.HasVideo && _currentVideoKey is { } key && state.Duration > 0)
        {
            _progress = new ProgressSnapshot(key, state.Title, GuideLinkResolver.Normalize(state.Href), state.CurrentTime,
                state.Duration, _boostActive ? _boostPreviousRate : state.PlaybackRate);
        }

        if (state.Paused && !_lastPaused)
        {
            SaveProgress();
            _library.FlushInBackground();
        }

        _lastPaused = state.Paused;
    }

    /// <summary>
    /// Video switching: save the progress of the previous video, end temporary acceleration, and prepare to resume playback in "all videos" resume mode
    /// </summary>
    private void OnVideoKeyChanged(string? videoKey)
    {
        SaveProgress();
        _progress = null;
        _currentVideoKey = videoKey;
        _boostActive = false;
        State.SubtitleText = string.Empty;
        if (_pendingResume is null && videoKey is not null && Config.ResumeMode == GuideResumeMode.Always)
        {
            _pendingResume = new PendingResume(GuideOpenSource.User, Environment.TickCount64 + ResumeWindowMs);
        }

        UpdateSubtitleWindow();
    }

    /// <summary>
    /// After the video is loaded, press the resume setting to jump to the last viewed position (see section 10.3 of the design document)
    /// </summary>
    private void TryResume(GuidePlayerState state)
    {
        if (_pendingResume is not { } pending || state.VideoKey is null || !state.HasVideo || state.Duration <= 0)
        {
            return;
        }

        _pendingResume = null;
        if (Environment.TickCount64 > pending.Until)
        {
            return;
        }

        var allowed = Config.ResumeMode switch
        {
            GuideResumeMode.Always => true,
            GuideResumeMode.FromLibrary => pending.Source is GuideOpenSource.Favorite or GuideOpenSource.History,
            _ => false,
        };
        var record = allowed ? _library.FindRecord(state.VideoKey) : null;
        if (record is null || record.Finished || record.Position < 10 || state.CurrentTime > SiteResumedThreshold
            || record.Position >= state.Duration - 5)
        {
            return;
        }

        _ = ExecuteAsync(GuidePlayerCommand.SeekTo, record.Position);
        if (Config.RestorePlaybackRate && Math.Abs(record.PlaybackRate - state.PlaybackRate) > 0.01)
        {
            _ = ExecuteAsync(GuidePlayerCommand.SetRate, Math.Clamp(record.PlaybackRate, MinRate, MaxRate));
        }

        State.ShowOsd($"Continued from {GuideWindowState.FormatTime(record.Position)}", 2500);
    }

    /// <summary>
    /// Web subtitle changes
    /// </summary>
    private void OnPlayerSubtitleChanged(object? sender, string text)
    {
        State.SubtitleText = text;
        UpdateSubtitleWindow();
    }

    /// <summary>
    /// web event
    /// </summary>
    private void OnPlayerEventRaised(object? sender, GuidePlayerEvent e)
    {
        switch (e.Kind)
        {
            case GuidePlayerEventKind.Ready:
                // Each new document must re-tell the page's current settings.
                State.NoticeText = string.Empty;
                _ = ExecuteAsync(GuidePlayerCommand.SetAutoSubtitle, Config.AutoEnableChineseSubtitle ? 1 : 0);
                _ = ExecuteAsync(GuidePlayerCommand.SetPageSubtitleHidden, Config.SubtitleWindowEnabled && Config.HidePageSubtitle ? 1 : 0);
                if (State.IsImmersive)
                {
                    _ = ExecuteAsync(GuidePlayerCommand.SetImmersive, 1);
                }

                break;
            case GuidePlayerEventKind.Ended:
                if (_progress is { } progress)
                {
                    _library.UpdateProgress(progress.VideoKey, progress.Title, progress.Url, progress.Duration,
                        progress.Duration, progress.Rate, ended: true);
                    _library.FlushInBackground();
                }

                break;
            case GuidePlayerEventKind.PlayRejected:
                State.ShowOsd("The webpage refuses to play, please click the video once", 2000);
                break;
            case GuidePlayerEventKind.EditFocus:
                BeginInteractionCore();
                break;
            case GuidePlayerEventKind.ImmersiveExited:
                State.IsImmersive = false;
                if (Config.RememberImmersive)
                {
                    Config.Immersive = false;
                }

                break;
            case GuidePlayerEventKind.Crashed:
                State.CanReloadNotice = true;
                State.NoticeText = "Web page process exits abnormally";
                break;
            case GuidePlayerEventKind.BrowserExited:
                State.CanReloadNotice = false;
                State.NoticeText = "The web page process has exited. Please close the small window and reopen it.";
                break;
            case GuidePlayerEventKind.InitializeFailed:
                State.CanReloadNotice = false;
                State.NoticeText = $"Web page initialization failed: {e.Message}";
                break;
        }
    }

    #endregion

    #region 工具方法

    /// <summary>
    /// Write the progress of the current video to the viewing record (memory), called by the timer and each opportunity
    /// </summary>
    private void SaveProgress()
    {
        if (_progress is not { } progress)
        {
            return;
        }

        _library.UpdateProgress(progress.VideoKey, progress.Title, progress.Url, progress.Position, progress.Duration, progress.Rate);
        if (State.IsPlaying)
        {
            _library.FlushInBackground();
        }
    }

    /// <summary>
    /// The playback command requires the small window to be open
    /// </summary>
    private bool RequirePlayer() => _player is not null;

    /// <summary>
    /// Execute the play command, and the exception will turn into a failure result
    /// </summary>
    private async Task<GuideCommandResult> ExecuteAsync(GuidePlayerCommand command, double value = 0)
    {
        if (_player is not { } player)
        {
            return GuideCommandResult.NotReady;
        }

        try
        {
            return await player.ExecuteAsync(command, value);
        }
        catch (Exception e)
        {
            _logger.LogDebug(e, "Failed to execute small window playback command {Command}", command);
            return new GuideCommandResult(false, e.Message);
        }
    }

    /// <summary>
    /// When the command fails, the reason is prompted in a small window
    /// </summary>
    private void ShowFailure(GuideCommandResult result)
    {
        State.ShowOsd(result.Reason switch
        {
            "noVideo" => "There is no video on the current page",
            "noNext" => "no next episode",
            "noPrev" => "No previous episode",
            "unsupported" => "The current page does not support this operation",
            "notReady" => "The page is still loading",
            _ => "Operation failed",
        });
    }

    /// <summary>
    /// The shortcut key configuration value is converted to displayed text, such as "Ctrl+Alt+P"; it is empty when not bound
    /// </summary>
    private static string HotkeyText(string? value) =>
        string.IsNullOrWhiteSpace(value) ? string.Empty : value.Replace(" ", string.Empty);

    /// <summary>
    /// Executed on the interface thread
    /// </summary>
    private void RunOnUi(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted)
        {
            return;
        }

        if (dispatcher.CheckAccess())
        {
            Invoke(action);
            return;
        }

        _ = dispatcher.BeginInvoke(new Action(() => Invoke(action)));
    }

    /// <summary>
    /// Perform asynchronous operations on the interface thread, and only log exceptions
    /// </summary>
    private void RunOnUiAsync(Func<Task> action)
    {
        RunOnUi(() => _ = InvokeAsync(action));
    }

    /// <summary>
    /// Execute operations, exceptions are only logged and do not affect the caller (shortcut key callbacks, system events)
    /// </summary>
    private void Invoke(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            _logger.LogWarning(e, "The floating window operation failed");
        }
    }

    /// <summary>
    /// Perform asynchronous operations and only log exceptions
    /// </summary>
    private async Task InvokeAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception e)
        {
            _logger.LogWarning(e, "The floating window operation failed");
        }
    }

    #endregion
}
