using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Music.Model;
using BetterGenshinImpact.GameTask.Runtime;
using Fischless.GameCapture;
using OpenCvSharp;

namespace BetterGenshinImpact.GameTask.Music.Service;

/// <summary>
/// Visual overlay for guided tracking. View layer implementation (WPF top window),
/// The service layer only relies on this abstraction to facilitate future implementation changes or interfaceless testing.
/// </summary>
public interface IMusicGuidedOverlay
{
    /// <summary>Is the overlay already available? </summary>
    bool IsAttached { get; }

    /// <summary>Binds to the game window and displays the overlay. Returns false</summary> when the handle is 0
    bool Attach(nint gameHandle);

    /// <summary>Overlay canvas size (= game screen size, unit: screen pixels) </summary>
    (double Width, double Height) CanvasSize { get; }

    /// <summary>Hide overlay</summary>
    void UpdateDetach();

    /// <summary>Refresh the paragraph to be displayed. index is the segment number (starting from 0), total is the total number of segments;
    /// satisfiedPressIndices is the key sequence number that has been played in this section (the sequence number in the section is allowed to be discontinuous);
    /// Each element in presses is a "key press" (chords pressed simultaneously count as one). </summary>
    void UpdateSegment(int index, int total, IReadOnlyList<MusicGuidedPress> presses,
        IReadOnlyDictionary<char, GuidedKeyPosition> positions, string trackName,
        IReadOnlyList<int> satisfiedPressIndices);

    /// <summary>The progress of this section changes. satisfiedPressIndices is the key sequence number that has been played in this paragraph.
    /// heldKeys is the key that is currently pressed (but the key has not been fully pressed this time). </summary>
    void UpdateProgress(IReadOnlyList<int> satisfiedPressIndices, IReadOnlyList<char> heldKeys);

    /// <summary>The player asked to exit on the overlay (such as pressing Esc or clicking ✕ in the upper right corner) </summary>
    event Action? ExitRequested;

    /// <summary>The player pressed the wrong button: the current segment was cleared and restarted</summary>
    void UpdateError(string wrongKeys);

    /// <summary>Urge the player to play in order: expectedKeys is the current key to play (such as "E + T").
    /// When using "the paragraph must be from left to right", pressing the following key in advance - it does not count as a wrong press or unclear paragraph, just a reminder. </summary>
    void UpdateOrderHint(string expectedKeys);

    /// <summary>The whole song has been played</summary>
    void UpdateCompleted(string trackName);

    /// <summary>Display a line of key diagnosis instructions (automatic recognition results/failure reasons/resolution information) </summary>
    void UpdateDetection(string text);

    /// <summary>Session stopped </summary>
    void UpdateStopped(string reason);
}

/// <summary>
/// Guided follow-up service: monitor the player's real keystrokes, and unlock the guidance circle step by step by pressing "every N keystrokes is a section".
///
/// Judgment method (clarified after user feedback): **Directly determine whether the keyboard is pressed** - all judgments come from
/// The real KeyDown event of <see cref="MusicPlayerInputHook"/> does not do screen recognition and does not rely on overlays.
/// The overlay is only responsible for display. By default, the sections must be played in order from left to right (<see cref="MusicGuidedSessionOptions.StrictOrder"/>):
/// Pressing subsequent keys in advance does not count and only prompts which key to press first; turning off strict order will return to "any order within the segment".
///
/// Design constraints (behavior confirmed with users):
/// - Only display guidance, never press: This service will not send any keys to the game;
/// - Press the keys of the original score completely, there is no rhythm limit, players can play as fast or slow as they want;
/// - Chords (multiple keys at the same time) are combined into "one key press". Each key draws a circle and shrinks at the same time. The keys within the chord are not in any order;
/// - If you press the wrong button, only the current paragraph will be cleared. If you press the paragraph again, the completed paragraph will be retained;
/// - Only when the current section is played correctly will the key guidance for the next section be displayed.
/// </summary>
public sealed class MusicGuidedSession : IDisposable
{
    private readonly object _sync = new();
    private readonly IReadOnlyList<MusicGuidedPress> _presses;
    private readonly HashSet<char> _keySet;
    private readonly MusicGuidedSessionOptions _options;

    private MusicPlayerInputHook? _hook;
    private int _segmentIndex;
    private int _pressIndex;

    /// <summary>Snapshot of keys in this section (reinstall every time when changing sections/restarting) </summary>
    private MusicGuidedPress[] _segmentPresses = [];

    /// <summary>The key sequence number that has not been played in this section (the serial number within the section, in the order of the music chart) </summary>
    private readonly List<int> _unplayedPresses = [];

    /// <summary>The key sequence number that has been played in this section (serial number within the section, discontinuous allowed) </summary>
    private readonly List<int> _satisfiedPresses = [];

    /// <summary>The keys that have been pressed on each key that has not been played yet (for chords) </summary>
    private readonly Dictionary<int, HashSet<char>> _pendingChords = [];

    /// <summary>The key that is currently pressed and belongs to the key to be completed in this section (only used for interface highlighting) </summary>
    private readonly HashSet<char> _heldKeys = [];

    private DateTime _errorCooldownUntil;
    private IReadOnlyDictionary<char, GuidedKeyPosition> _positions = new Dictionary<char, GuidedKeyPosition>();
    private double _layoutWidth;
    private double _layoutHeight;
    private bool _disposed;

    /// <summary>Result description of automatic key position recognition (displayed on the diagnostic line of the overlay, and the reason will also be written when it fails) </summary>
    private string _detectionText = string.Empty;

    /// <summary>
    /// Re-recognizing keys. Keys pressed by the player during the recognition period are ignored: at that time, the overlay has been removed and the key parameters have not yet been determined.
    /// The judgment is meaningless. Instead, the progress of the current period will be recorded as a wrong press.
    /// </summary>
    private bool _redetecting;

    /// <summary>Automatic recognition times and intervals: give two more chances if it fails the first time to avoid the moment when the game interface is switching</summary>
    private const int DetectAttempts = 3;

    /// <inheritdoc cref="DetectAttempts" />
    private const int DetectRetryDelayMilliseconds = 130;

    /// <summary>The maximum relative deviation between the recognition result and the built-in default value. If it exceeds the value, the measured thing is considered unreliable. Continue to use the configuration parameter </summary>
    /// <remarks>
    /// The comparison is with the built-in default value rather than the current configuration: the default value itself is the measured true value of 1080P, and the recognized scale coordinates are at any resolution/aspect ratio.
    /// They should stick to it (the difference between leaving a black border above and below 16:10 is only a few percent), so this is just a safety net to "prevent a ridiculous measurement result."
    /// </remarks>
    private const double MaxAcceptedDeviation = 0.45;

    /// <summary>The allowed deviation between the screenshot aspect ratio and the game window aspect ratio</summary>
    private const double AspectTolerance = 0.02;

    public MusicGuidedSession(IReadOnlyList<MusicGuidedPress> presses, MusicGuidedSessionOptions options)
    {
        _presses = presses;
        _options = options;
        _keySet = new HashSet<char>(presses.SelectMany(p => p.Keys));
    }

    /// <summary>Total number of paragraphs</summary>
    public int SegmentCount { get; private set; }

    /// <summary>Overlay implementation (held by View, used to drive <see cref="Pump"/>() when the window size changes) </summary>
    public IMusicGuidedOverlay? Overlay => _options.Overlay;

    /// <summary>Current paragraph number (starting from 0)</summary>
    public int SegmentIndex => _segmentIndex;

    /// <summary> Whether the session has ended (finished playing or stopped) </summary>
    public bool IsFinished { get; private set; }

    /// <summary>The total number of wrong presses</summary>
    public int ErrorCount { get; private set; }

    /// <summary>The number of correct keystrokes in the current segment</summary>
    public int SegmentProgress => _pressIndex;

    /// <summary>Whether the play button/stop button should display "Playing" </summary>
    public bool IsRunning => !IsFinished;

    /// <summary>
    /// Boot boot: install keyboard hook, show overlay, show segment 1.
    /// </summary>
    public bool Start()
    {
        ThrowIfDisposed();
        if (_presses.Count == 0)
        {
            return false;
        }

        SegmentCount = (_presses.Count + _options.SegmentSize - 1) / _options.SegmentSize;

        // First measure the position of the keys and then apply the overlay: the overlay itself is also drawn on the game screen.
        // Waiting for it to display before taking a screenshot may capture the guide circle (this will happen when taking a screenshot with BitBlt).
        DetectKeysOnStart();

        var overlay = _options.Overlay;
        if (overlay != null && _options.OverlayEnabled)
        {
            overlay.ExitRequested += OnOverlayExitRequested;
            var handle = ResolveGameHandle();
            if (handle == 0 || !overlay.Attach(handle))
            {
                // It is allowed to continue even if the overlay is not displayed: when the status panel is missing, you can still rely on the progress prompt on the main interface to follow.
                overlay = null;
            }
        }
        else
        {
            overlay = null;
        }

        lock (_sync)
        {
            _segmentIndex = 0;
            IsFinished = false;
            LoadSegmentLocked(0);
        }

        _hook = new MusicPlayerInputHook();
        _hook.KeyPressed += OnKeyPressed;
        _hook.KeyReleased += OnKeyReleased;
        if (!_hook.Start())
        {
            _hook.Dispose();
            _hook = null;
            overlay?.UpdateDetach();
            _options.Logger?.Invoke("Guided boot failed: Unable to install keyboard hook.");
            return false;
        }

        // The overlay has been attached to the game window. The key positions are calculated first and then the first paragraph is displayed.
        Pump();
        PushSegment();
        _options.Overlay?.UpdateDetection(_detectionText);
        _options.Logger?.Invoke($"Guided follow-up starts: {SegmentCount} segments in total, each segment requires {_options.SegmentSize} key presses.");
        return true;
    }

    /// <summary>
    /// Re-recognize key positions (called by pressing Ctrl+R on the overlay): first let the overlay avoid the screenshot, then paste it back after measuring and redraw the current segment according to the new position.
    ///
    /// Frame capture and recognition are run in a background thread: the callback of the low-level keyboard hook is executed on the thread where the hook is installed (UI thread).
    /// Here, synchronous frame capture + recognition will block the callback, which may cause the key press to be delayed, or the system's LowLevelHooksTimeout to be exceeded.
    /// After being unhooked, the button can no longer be pressed. Therefore, this method must call:await in the UI thread before returning to the UI thread to operate the overlay.
    /// </summary>
    /// <returns> Whether the recognition is successful </returns>
    public async Task<bool> RedetectKeysAsync()
    {
        if (IsFinished || _disposed)
        {
            return false;
        }

        var overlay = _options.Overlay;
        var wasAttached = overlay is { IsAttached: true };

        lock (_sync)
        {
            if (_redetecting)
            {
                return false;
            }

            _redetecting = true;
        }

        MusicDetectedKeyGrid? grid;
        try
        {
            if (wasAttached)
            {
                overlay!.UpdateDetach();
                await Task.Delay(DetectRetryDelayMilliseconds);
            }

            // This is re-identification requested by the user and is not affected by the "automatic identification" switch.
            grid = await Task.Run(TryDetectKeys);
        }
        finally
        {
            // The session may have been stopped/released during recognition (the player will press Stop when pressing Esc to exit, switch songs, or leave the page):
            // The overlay cannot be put back on at this time. _redetecting must be cleared anyway.
            if (wasAttached && !IsFinished && !_disposed)
            {
                overlay!.Attach(ResolveGameHandle());
            }

            lock (_sync)
            {
                _redetecting = false;
            }
        }

        // In the same way: Don't write back the key parameters after the session has ended. This will overwrite the shared KeyLayout of the subsequent session.
        if (IsFinished || _disposed)
        {
            return false;
        }

        if (grid == null)
        {
            // Even if you haven't measured it yet, you have to draw back the section just now. Don't let the players stare at an empty overlay in a daze.
            if (wasAttached)
            {
                RefreshLayout();
                _options.Overlay?.UpdateDetection(_detectionText);
            }

            return false;
        }

        ApplyDetectedGrid(grid);
        _options.Logger?.Invoke($"Keys re-recognized: {_detectionText}");
        if (wasAttached)
        {
            RefreshLayout();
            _options.Overlay?.UpdateDetection(_detectionText);
        }

        return true;
    }

    /// <summary>
    /// Before starting, measure the actual position of the keys from one frame of the game screen and write it back as <see cref="MusicGuidedSessionOptions.KeyLayout"/>.
    ///
    /// Why do this: The position of the keys on the screen is determined by the game's own interface scaling, 1080P / 2K / 4K, 16:10, 21:9
    /// Each has its own ratio, and there will always be deviations in calculations based on "default parameters × conversion ratio" (this is the reason for the "inaccuracy at 2K" reported by users).
    /// The measured result will be converted into a 1080P baseline writeback configuration, so the three resolutions will be automatically adapted and will be used as a fallback value when the next recognition fails.
    /// Recognition failure does not affect use: only one log is recorded, and the parameters in the configuration are still used.
    /// </summary>
    private void DetectKeysOnStart()
    {
        // If the player has fine-tuned it himself, his/her adjustment will prevail: the recognition will overwrite the manually adjusted position.
        // And "Adjust it once, and it will still be in this position every time you open it in the future" is a clearly required behavior.
        if (_options.KeyLayout.ManualCalibrated)
        {
            _detectionText = "键位：使用上次手动校准的参数（想重新识别按 Ctrl+R）";
            _options.Logger?.Invoke("键位参数是玩家手动校准过的，本次不自动识别（Ctrl+R 可强制重新识别）。");
            return;
        }

        if (!_options.AutoDetectKeys)
        {
            _detectionText = "Key position: Use configuration parameters (automatic recognition is turned off)";
            return;
        }

        var grid = TryDetectKeys();
        if (grid == null)
        {
            return;
        }

        ApplyDetectedGrid(grid);
        _options.Logger?.Invoke(_detectionText);
    }

    /// <summary>Write the measured key array back to the key parameters (the unit is changed back to 1080P standard) </summary>
    private void ApplyDetectedGrid(MusicDetectedKeyGrid grid)
    {
        var layout = _options.KeyLayout;
        layout.BaseX = grid.OriginX1080P;
        layout.BaseY = grid.OriginY1080P;
        layout.ColumnSpacing = grid.ColumnSpacing1080P;
        layout.RowSpacing = grid.RowSpacing1080P;
        layout.RingRadius = grid.Radius1080P;

        // The left edges of Genshin Impact's three rows of keys are aligned up and down (actual measurement: 611.2 / 611.3 / 611.4 pixels), so we can easily reset it to zero here:
        // The old version wrote the default value of RowIndent as over 48, and that set of numbers will remain in the player configuration.
        // Move the entire bottom row to the right by 2×48×scale (exactly +128 pixels at 2K) – there’s no reason to keep it if the recognition is successful.
        layout.RowIndent = 0;

        // The parameters are already "measured" rather than "manually adjusted", and automatic recognition can continue from next time.
        layout.ManualCalibrated = false;

        _detectionText = grid.Describe();
    }

    /// <summary>Capture a frame of the game screen and measure the key position; if any step is not successful, null will be returned (never throw exceptions to the boot process) </summary>
    private MusicDetectedKeyGrid? TryDetectKeys()
    {
        // First use the parameters in the configuration as a priori - the player may have fine-tuned it with Ctrl, which is closest to his real position on the screen.
        var priors = _options.KeyLayout;
        var grid = DetectWithPriors(priors);

        // If the configuration is written incorrectly by an old version, or if you cannot test it by pressing it, change the built-in default value (the measured true value of 16:9) and try again.
        // This prevents the "old values ​​in the configuration" from becoming a stumbling block for automatic recognition.
        if (grid == null)
        {
            var defaults = new MusicGuidedKeyLayoutConfig();
            if (priors.BaseX != defaults.BaseX || priors.BaseY != defaults.BaseY ||
                priors.ColumnSpacing != defaults.ColumnSpacing || priors.RowSpacing != defaults.RowSpacing ||
                priors.RingRadius != defaults.RingRadius)
            {
                grid = DetectWithPriors(defaults);
            }
        }

        if (grid == null)
        {
            _detectionText = "键位：使用配置参数（自动识别没能在画面里找到琴键，可按 Ctrl+R 重试）";
            return null;
        }

        var deviation = MaxRelativeDeviation(grid, new MusicGuidedKeyLayoutConfig());
        if (deviation > MaxAcceptedDeviation)
        {
            _options.Logger?.Invoke(
                $"The difference between the result of automatic key position identification and the default position is {deviation:P0}, exceeding {MaxAcceptedDeviation:P0}. For the sake of safety, the configuration parameters are still used.");
            _detectionText = $"Key position: The automatic recognition result deviation is too large ({deviation:P0}), use configuration parameters";
            return null;
        }

        return grid;
    }

    /// <summary>Catch the screen to find the keys according to the given a priori parameters (up to <see cref="DetectAttempts" /> times, avoiding the one or two frames where the interface switches) </summary>
    private MusicDetectedKeyGrid? DetectWithPriors(MusicGuidedKeyLayoutConfig priors)
    {
        var handle = ResolveGameHandle();
        for (var attempt = 0; attempt < DetectAttempts; attempt++)
        {
            if (attempt > 0)
            {
                System.Threading.Thread.Sleep(DetectRetryDelayMilliseconds);
            }

            Mat? frame = null;
            try
            {
                frame = OpenGameFrame(handle);
                if (frame == null || frame.Empty())
                {
                    continue;
                }

                if (!IsCaptureAspectPlausible(frame.Width, frame.Height, handle))
                {
                    _detectionText = "Key position: Use configuration parameters (the screenshot ratio is inconsistent with the game window)";
                    return null;
                }

                var grid = MusicKeyAutoDetector.TryDetect(
                    frame, priors.ColumnSpacing, priors.RowSpacing, priors.RingRadius);
                if (grid != null)
                {
                    return grid;
                }
            }
            catch (Exception ex)
            {
                _options.Logger?.Invoke($"Automatic key recognition failed: {ex.Message}");
                _detectionText = "键位：自动识别失败（使用配置参数，可按 Ctrl+R 重试）";
                return null;
            }
            finally
            {
                frame?.Dispose();
            }
        }

        return null;
    }

    /// <summary>
    /// Capture a frame of game screen, and the caller is responsible for releasing the returned screen.
    ///
    /// Prioritize using BetterGI’s screenshot maker of the current running environment (<c>GameRuntime.CaptureToRectArea</c>: Will press
    /// min(width/1920, height/1080) normalized to be exactly the same as the picture seen in the task, which is what the user calls "the resolution recognized by the screenshot maker");
    /// If the player just opens the performance page and has not clicked "Start" on the main interface, and the screenshot maker has not started yet, he will temporarily create one, capture one frame and release it immediately.
    /// In this way, automatic key recognition does not depend on whether the task is running.
    /// </summary>
    private Mat? OpenGameFrame(nint gameHandle)
    {
        // When the screenshot is bound to the game, it directly uses the current running environment.
        if (_options.CurrentRuntime?.Invoke() is { } runtime)
        {
            using var region = runtime.CaptureToRectArea();
            var mat = region.SrcMat;
            return mat == null || mat.Empty() ? null : mat.Clone();
        }

        if (gameHandle == 0)
        {
            return null;
        }

        // The temporary screenshotter requires screenshot methods and parameters; screenshots cannot be taken when the configuration root is not provided.
        var config = _options.Config;
        if (config == null)
        {
            return null;
        }

        CaptureModes mode;
        try
        {
            mode = config.CaptureMode.ToCaptureMode();
        }
        catch (Exception)
        {
            mode = CaptureModes.BitBlt;
        }

        var capture = GameCaptureFactory.Create(mode);
        try
        {
            capture.Start(gameHandle, GameCaptureSettings.From(config));
            var frame = capture.Capture()?.Frame;
            return frame == null || frame.Empty() ? null : frame.Clone();
        }
        finally
        {
            capture.Dispose();
        }
    }

    /// <summary>
    /// The screenshot must be a proportional scaling of the "entire game window screen" (BetterGI's screenshots will be normalized by min (width/1920, height/1080)),
    /// Otherwise, the measured proportional coordinates cannot be directly moved back to the overlay. If the ratio does not match, the automatic recognition will be abandoned.
    /// </summary>
    private bool IsCaptureAspectPlausible(double captureWidth, double captureHeight, nint handle)
    {
        if (captureWidth <= 0 || captureHeight <= 0)
        {
            return false;
        }

        if (handle == 0)
        {
            return true;
        }

        var rect = SystemControl.GetCaptureRect(handle);
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            return true;
        }

        var captureAspect = captureWidth / captureHeight;
        var windowAspect = rect.Width / (double)rect.Height;
        return Math.Abs(captureAspect - windowAspect) / windowAspect <= AspectTolerance;
    }

    private static double MaxRelativeDeviation(MusicDetectedKeyGrid grid, MusicGuidedKeyLayoutConfig layout)
    {
        return new[]
        {
            RelativeDeviation(grid.OriginX1080P, layout.BaseX),
            RelativeDeviation(grid.OriginY1080P, layout.BaseY),
            RelativeDeviation(grid.ColumnSpacing1080P, layout.ColumnSpacing),
            RelativeDeviation(grid.RowSpacing1080P, layout.RowSpacing),
            RelativeDeviation(grid.Radius1080P, layout.RingRadius)
        }.Max();
    }

    private static double RelativeDeviation(double value, double reference)
    {
        return Math.Abs(reference) < 1e-6 ? 0 : Math.Abs(value - reference) / Math.Abs(reference);
    }

    /// <summary>
    /// Active stop (the user pressed stop/cut away the page).
    /// </summary>
    public void Stop(string reason)
    {
        if (IsFinished)
        {
            return;
        }

        IsFinished = true;
        DetachHook();
        if (_options.Overlay != null)
        {
            _options.Overlay.ExitRequested -= OnOverlayExitRequested;
        }

        _options.Overlay?.UpdateStopped(reason);
        _options.Logger?.Invoke($"End of guided follow-up: {reason}");
    }

    /// <summary>
    /// Called every frame by the overlay: rescale key positions when the game window size changes.
    /// </summary>
    public void Pump()
    {
        if (IsFinished)
        {
            return;
        }

        var overlay = _options.Overlay;
        if (overlay == null || !overlay.IsAttached)
        {
            return;
        }

        var canvas = overlay.CanvasSize;
        if (Math.Abs(canvas.Width - _layoutWidth) < 0.5 && Math.Abs(canvas.Height - _layoutHeight) < 0.5)
        {
            return;
        }

        RebuildLayout(canvas.Width, canvas.Height);

        // If the position changes, you must press the new position immediately to redraw the current segment, otherwise the circle will not appear in the correct position until the next key press.
        RedrawCurrentSegment();
    }

    /// <summary>
    /// Key parameters are fine-tuned on the spot (hold Ctrl + arrow keys on the overlay, etc.) and the current segment is immediately recalculated and redrawn.
    /// The overlay and session share the same <see cref="MusicGuidedSessionOptions.KeyLayout"/> instance.
    /// </summary>
    public void RefreshLayout()
    {
        var overlay = _options.Overlay;
        if (overlay == null || IsFinished || !overlay.IsAttached)
        {
            return;
        }

        var canvas = overlay.CanvasSize;
        RebuildLayout(canvas.Width, canvas.Height);
        RedrawCurrentSegment();
    }

    /// <summary>
    /// Redraw the current segment using the current key position (used when the window is first displayed, or when the game window is moved/zoomed).
    /// </summary>
    private void RedrawCurrentSegment()
    {
        var overlay = _options.Overlay;
        if (overlay == null || IsFinished || _segmentIndex >= SegmentCount)
        {
            return;
        }

        MusicGuidedPress[]? segment = null;
        int[] satisfied = [];
        char[] held = [];
        lock (_sync)
        {
            if (_segmentIndex < SegmentCount)
            {
                segment = _segmentPresses.ToArray();
                satisfied = _satisfiedPresses.ToArray();
                held = _heldKeys.ToArray();
            }
        }

        if (segment == null)
        {
            return;
        }

        overlay.UpdateSegment(_segmentIndex, SegmentCount, segment, _positions, _options.TrackName, satisfied);
        overlay.UpdateProgress(satisfied, held);
    }

    private void RebuildLayout(double width, double height)
    {
        _layoutWidth = width;
        _layoutHeight = height;

        var profile = _options.KeyProfile;
        if (profile == null || width <= 0 || height <= 0)
        {
            _positions = new Dictionary<char, GuidedKeyPosition>();
            return;
        }

        _positions = MusicKeyLayout.Resolve(profile, _options.KeyLayout, width, height);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        DetachHook();
    }

    private void DetachHook()
    {
        var hook = _hook;
        _hook = null;
        if (hook == null)
        {
            return;
        }

        hook.KeyPressed -= OnKeyPressed;
        hook.KeyReleased -= OnKeyReleased;
        hook.Dispose();
    }

    private void OnOverlayExitRequested()
    {
        ExitRequested?.Invoke();
    }

    /// <summary>The player asked to exit (Esc/✕) on the overlay, and the session ended after being subscribed by the ViewModel </summary>
    public event Action? ExitRequested;

    private nint ResolveGameHandle()
    {
        // Give priority to using the window bound to the running environment; when the screenshot is not started, search for the Genshin Impact window by process
        var handle = _options.CurrentRuntime?.Invoke()?.Window.Handle ?? nint.Zero;
        return handle != nint.Zero ? handle : SystemControl.FindGenshinImpactHandle();
    }

    private void OnKeyPressed(Keys key)
    {
        // The Ctrl/Alt key combination is the overlay's own function key (Ctrl+R for re-identification, Ctrl+arrow keys for on-site fine-tuning),
        // The letters pressed with them are not keys and cannot be used for judgment.
        if ((Control.ModifierKeys & (Keys.Control | Keys.Alt)) != 0)
        {
            return;
        }

        var pianoKey = ToPianoKey(key);
        if (pianoKey == null)
        {
            return;
        }

        var value = pianoKey.Value;
        var advance = false;
        lock (_sync)
        {
            if (IsFinished || _redetecting || _options.IsGameActive?.Invoke() == false)
            {
                return;
            }

            if (!_keySet.Contains(value))
            {
                // This key is not in the entire song: it’s the wrong one.
                HandleWrongKeyLocked(value.ToString());
                return;
            }

            advance = HandleCorrectKeyLocked(value);
        }

        if (advance)
        {
            AdvanceLocked();
        }
    }

    private void OnKeyReleased(Keys key)
    {
        var pianoKey = ToPianoKey(key);
        if (pianoKey == null)
        {
            return;
        }

        var value = pianoKey.Value;
        lock (_sync)
        {
            // Release must clear the "pressed" state: even if Ctrl / Alt is pressed at the moment (the key combination is the overlay's own function key),
            // Or it is being re-recognized, and the released key cannot be left in _heldKeys, otherwise the overlay will always show that it is pressed.
            // Of course, keys that you have not remembered (such as R in Ctrl+R) cannot be deleted, so you can just return.
            var removed = _heldKeys.Remove(value);
            if (IsFinished || _redetecting || !removed)
            {
                return;
            }

            // Letting go only affects the "pressed" highlight and does not affect the completion judgment (completion is determined the moment it is pressed).
            _options.Overlay?.UpdateProgress(_satisfiedPresses, _heldKeys.ToArray());
        }
    }

    private void HandleWrongKeyLocked(string wrongKeys)
    {
        var now = DateTime.UtcNow;
        if (now < _errorCooldownUntil)
        {
            return;
        }

        _errorCooldownUntil = now.AddMilliseconds(Math.Max(250, _options.SegmentSize * 120));
        ErrorCount++;

        // Requirement: If you press the wrong button, only the current paragraph will be cleared. If you press the paragraph again, the completed paragraph will be retained.
        _unplayedPresses.Clear();
        for (var i = 0; i < _segmentPresses.Length; i++)
        {
            _unplayedPresses.Add(i);
        }

        _satisfiedPresses.Clear();
        _pendingChords.Clear();
        _heldKeys.Clear();
        _pressIndex = 0;

        _options.Overlay?.UpdateProgress(_satisfiedPresses, _heldKeys.ToArray());
        _options.Overlay?.UpdateError(wrongKeys);
    }

    /// <summary>
    /// Handles a real key press.
    /// Returning true means that this section has been pressed and needs to be changed to the next section (the caller must call <see cref="AdvanceLocked"/> outside the lock).
    ///
    /// The ordering rules are determined by <see cref="MusicGuidedSessionOptions.StrictOrder"/>:
    /// - On (default, the user explicitly requires that "it must be pressed in order from left to right to determine it is correct"): only the current key press counts.
    ///   Pressing the next key in advance does not count as a mistake, nor does it clear the stage. It only prompts which key to press first - because that key does exist in this stage, and the player just took the picture.
    /// - Close: In any order within the section, as long as the pressed keys belong to one of the unfinished keys in this section, they will be recorded first.
    /// In both cases, it is required that "this key belongs to this segment", otherwise it will be considered a wrong press.
    /// </summary>
    private bool HandleCorrectKeyLocked(char key)
    {
        // The only legal target in strict order is the first unplayed key (_unplayedPresses is always ordered in strict mode).
        var required = _options.StrictOrder && _unplayedPresses.Count > 0 ? _unplayedPresses[0] : -1;

        var target = -1;
        foreach (var local in _unplayedPresses)
        {
            if (Array.IndexOf(_segmentPresses[local].Keys, key) >= 0)
            {
                target = local;
                break;
            }
        }

        if (target < 0)
        {
            // This key belongs to the following paragraph: if you press it incorrectly, you will have to start over with the current paragraph.
            HandleWrongKeyLocked(key.ToString());
            return false;
        }

        if (required >= 0 && target != required)
        {
            // The key is correct, but it was pressed in advance: no counting, no error, and a reminder of which key should be pressed.
            _options.Overlay?.UpdateOrderHint(_segmentPresses[required].Display);
            return false;
        }

        if (!_pendingChords.TryGetValue(target, out var pending))
        {
            pending = [];
            _pendingChords[target] = pending;
        }

        if (!pending.Add(key))
        {
            // The system automatically repeats (long press) the same key sent in: no repeated counting.
            return false;
        }

        _heldKeys.Add(key);

        // The interface first marks the key pressed this time; the chord is not completed until all the keys are pressed.
        if (!_segmentPresses[target].Keys.All(pending.Contains))
        {
            _options.Overlay?.UpdateProgress(_satisfiedPresses, _heldKeys.ToArray());
            return false;
        }

        // The chord has been pressed all the way: Complete this key press directly without waiting for release (to prevent players from getting stuck by pressing for a long time).
        _pendingChords.Remove(target);
        _unplayedPresses.Remove(target);
        _satisfiedPresses.Add(target);
        _pressIndex = _satisfiedPresses.Count;

        // This time the button press is completed: let the overlay close the corresponding circle and check the status panel.
        _options.Overlay?.UpdateProgress(_satisfiedPresses, _heldKeys.ToArray());
        return _unplayedPresses.Count == 0;
    }

    private void LoadSegmentLocked(int segmentIndex)
    {
        _segmentPresses = GetSegment(segmentIndex).ToArray();
        _unplayedPresses.Clear();
        _satisfiedPresses.Clear();
        _pendingChords.Clear();
        _heldKeys.Clear();
        _pressIndex = 0;

        for (var i = 0; i < _segmentPresses.Length; i++)
        {
            _unplayedPresses.Add(i);
        }
    }

    private void AdvanceLocked()
    {
        MusicGuidedPress[]? nextSegment = null;
        var segmentIndex = -1;
        var totalSegments = 0;
        string? completedTrack = null;
        var finished = false;

        lock (_sync)
        {
            if (IsFinished)
            {
                return;
            }

            _segmentIndex++;
            if (_segmentIndex >= SegmentCount)
            {
                IsFinished = true;
                finished = true;
                completedTrack = _options.TrackName;
            }
            else
            {
                LoadSegmentLocked(_segmentIndex);
                nextSegment = _segmentPresses.ToArray();
                segmentIndex = _segmentIndex;
                totalSegments = SegmentCount;
            }
        }

        if (finished)
        {
            DetachHook();
            if (_options.Overlay != null)
            {
                _options.Overlay.ExitRequested -= OnOverlayExitRequested;
            }

            _options.Overlay?.UpdateCompleted(completedTrack ?? "Current track");
            _options.Logger?.Invoke("Guided follow-through: The entire piece has been played correctly.");
            return;
        }

        _options.Overlay?.UpdateSegment(segmentIndex, totalSegments, nextSegment!, _positions,
            _options.TrackName, []);
        _options.OnSegmentChanged?.Invoke(segmentIndex, totalSegments);
    }

    private void PushSegment()
    {
        MusicGuidedPress[] segment;
        int index;
        int total;
        int[] satisfied;
        lock (_sync)
        {
            segment = _segmentPresses.ToArray();
            index = _segmentIndex;
            total = SegmentCount;
            satisfied = _satisfiedPresses.ToArray();
        }

        _options.Overlay?.UpdateSegment(index, total, segment, _positions, _options.TrackName, satisfied);
        _options.OnSegmentChanged?.Invoke(index, total);
    }

    private IReadOnlyList<MusicGuidedPress> GetSegment(int segmentIndex)
    {
        var start = segmentIndex * _options.SegmentSize;
        var count = Math.Min(_options.SegmentSize, _presses.Count - start);
        if (count <= 0)
        {
            return [];
        }

        var result = new List<MusicGuidedPress>(count);
        for (var i = 0; i < count; i++)
        {
            result.Add(_presses[start + i]);
        }

        return result;
    }

    private static char? ToPianoKey(Keys key)
    {
        if (key < Keys.A || key > Keys.Z)
        {
            return null;
        }

        return (char)('A' + (key - Keys.A));
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(MusicGuidedSession));
        }
    }
}

/// <summary>
/// Constructor parameters for guided follow-up sessions.
/// </summary>
public sealed class MusicGuidedSessionOptions
{
    /// <summary>The number of keystrokes included in each section (chords count once) </summary>
    public int SegmentSize { get; init; } = 5;

    /// <summary>Whether to display the top overlay</summary>
    public bool OverlayEnabled { get; init; } = true;

    /// <summary>Wrong press and flashing duration</summary>
    public int ErrorFlashMilliseconds { get; init; } = 260;

    /// <summary>Current track name (only used for interface prompts) </summary>
    public string TrackName { get; init; } = string.Empty;

    /// <summary>Current output instrument name (only used for interface prompts) </summary>
    public string InstrumentName { get; init; } = string.Empty;

    /// <summary>Current output instrument file: used to convert key positions into screen positions </summary>
    public InstrumentProfile? KeyProfile { get; init; }

    /// <summary>Key prompt board layout configuration</summary>
    public MusicGuidedKeyLayoutConfig KeyLayout { get; init; } = new();

    /// <summary> Whether to automatically recognize the actual position of the keys from the game screen at the beginning (the recognition result will be written back to <see cref="KeyLayout"/>) </summary>
    public bool AutoDetectKeys { get; init; } = true;

    /// <summary>Whether the paragraph must be played in order from left to right (on by default; if turned off, any order within the paragraph will be considered correct)</summary>
    public bool StrictOrder { get; init; } = true;

    /// <summary>Overlay implementation</summary>
    public IMusicGuidedOverlay? Overlay { get; init; }

    /// <summary> Determine whether it is in the foreground of the game window (ignore the key when returning false) </summary>
    public Func<bool>? IsGameActive { get; init; }

    /// <summary>Log output</summary>
    public Action<string>? Logger { get; init; }

    /// <summary>Paragraph switching callback (paragraph number starts from 0) </summary>
    public Action<int, int>? OnSegmentChanged { get; init; }

    /// <summary>Read the currently bound game running environment; if it is not bound, return null, and the session will use the temporary screenshotter to capture frames </summary>
    public Func<GameRuntime?>? CurrentRuntime { get; init; }

    /// <summary>Configure the root and provide the screenshot method and parameters of the temporary screenshotter </summary>
    public AllConfig? Config { get; init; }
}
