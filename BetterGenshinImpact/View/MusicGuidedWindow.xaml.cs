using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.Music.Model;
using BetterGenshinImpact.GameTask.Music.Service;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Helpers.DpiAwareness;
using Vanara.PInvoke;

namespace BetterGenshinImpact.View;

/// <summary>
/// Top-level overlay window for guided follow-up.
///
/// The window is attached to the game screen and clicked through (without grabbing the game mouse and focus), and only a guide circle is drawn on the screen:
/// A highly saturated bright-colored circle is placed on the key to be pressed in this section (the anchor circle stops at the edge of the key, and a circle of ripples spreads outward to indicate "it's time to press")——
/// The position of the circle is calculated directly according to the real keys on the Genshin Impact performance interface (see <see cref="MusicKeyLayout"/>).
/// No longer draw a prompt board by yourself (the user explicitly requested "add prompts on Genshin Impact's performance keys").
/// The judgment is completed by <see cref="MusicGuidedSession"/> directly reading the real keyboard event, and this window is only responsible for display.
///
/// The overlay cannot get keyboard focus, so all "key presses" use asynchronous key status polling: Esc to exit,
/// Use Ctrl + arrow keys to fine-tune the position of the guide circle on-site (the fine-tuning results are automatically written back to the configuration).
/// </summary>
public partial class MusicGuidedWindow : Window, IMusicGuidedOverlay
{
    /// <summary>The time from when the guide circle ripples stick to the keys to when they spread and disappear</summary>
    private static readonly TimeSpan ContractionPeriod = TimeSpan.FromMilliseconds(1500);

    /// <summary>The red flashing time when the wrong button is pressed</summary>
    private static readonly TimeSpan ErrorFlashDuration = TimeSpan.FromMilliseconds(420);

    /// <summary>On-site fine-tuned keys (virtual key codes; the overlay uses GetAsyncKeyState polling, WPF keyboard events cannot be used) </summary>
    private const int VkControl = 0x11;
    private const int VkShift = 0x10;
    private const int VkReturn = 0x0D;
    private const int VkPrior = 0x21;
    private const int VkNext = 0x22;
    private const int VkLeft = 0x25;
    private const int VkUp = 0x26;
    private const int VkRight = 0x27;
    private const int VkDown = 0x28;
    private const int VkOemMinus = 0xBD;
    private const int VkOemPlus = 0xBB;
    private const int VkOemComma = 0xBC;
    private const int VkOemPeriod = 0xBE;
    private const int VkOem4 = 0xDB;
    private const int VkOem6 = 0xDD;
    private const int VkR = 0x52;

    private const string DefaultHint = "Play according to the circled keys, and after playing the whole section correctly, the next section will be automatically displayed.";

    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoActivate = 0x0010;
    private static readonly nint HwndTopmost = new(-1);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint hWnd, nint hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    private static readonly Brush AccentBrush = new SolidColorBrush(Color.FromRgb(0x63, 0xC7, 0xFF));
    private static readonly Brush SatisfiedBrush = new SolidColorBrush(Color.FromRgb(0x3D, 0xDC, 0x84));
    private static readonly Brush ErrorBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0x3B, 0x30));
    private static readonly Brush HintBrush = new SolidColorBrush(Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF));

    /// <summary>Waiting to press: Highly saturated cyan, the most popular color on the off-white keyboard buttons </summary>
    private static readonly Brush PendingRingBrush = new SolidColorBrush(Color.FromRgb(0x00, 0xC8, 0xFF));

    /// <summary>The chord has been held down, but this time the keys have not been pressed all the way: bright gold, the most distinguishable from the cyan "to be pressed" </summary>
    private static readonly Brush HeldRingBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xB3, 0x00));

    /// <summary>This time the key has been played correctly </summary>
    private static readonly Brush SatisfiedRingBrush = new SolidColorBrush(Color.FromRgb(0x3D, 0xDC, 0x84));

    /// <summary> Flashing red when pressed incorrectly </summary>
    private static readonly Brush ErrorRingBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0x3B, 0x30));

    /// <summary>The dark stroke under the guide circle: the bright circle will not blur when pressed on the off-white piano keys or the bright part of the sky</summary>
    private static readonly Brush RingHaloBrush = new SolidColorBrush(Color.FromArgb(0xCC, 0x00, 0x1B, 0x2E));

    private static readonly Brush ChipPendingBrush = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF));
    private static readonly Brush ChipSatisfiedBrush = new SolidColorBrush(Color.FromArgb(0x59, 0x3D, 0xDC, 0x84));
    private static readonly Brush ChipErrorBrush = new SolidColorBrush(Color.FromArgb(0x59, 0xFF, 0x3B, 0x30));
    private static readonly Brush ChipTextPendingBrush = new SolidColorBrush(Color.FromArgb(0xF2, 0xFF, 0xFF, 0xFF));
    private static readonly Brush ChipTextSatisfiedBrush = new SolidColorBrush(Color.FromRgb(0xD8, 0xFF, 0xE4));
    private static readonly Brush ChipTextErrorBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xE0, 0xDD));

    private readonly Dictionary<char, KeyVisual> _keys = [];
    private readonly ObservableCollection<ChipVisual> _chips = [];
    private readonly HashSet<int> _downKeys = [];
    private readonly DispatcherTimer _renderTimer;
    private readonly DispatcherTimer _followTimer;
    private DispatcherTimer? _hintTimer;

    private MusicGuidedPress[] _segmentPresses = [];
    private nint _gameHandle;
    private double _dpiScaleX = 1;
    private double _dpiScaleY = 1;
    private long _contractionStart;
    private bool _escapeHeld;
    private bool _isClosing;
    private bool _isPumping;
    private MusicGuidedSession? _session;

    /// <summary>Query interval (milliseconds) whether the game is in the foreground </summary>
    private const int GameActiveCheckInterval = 250;

    /// <summary>
    /// The cache time of "whether the game is in the foreground": the overlay refreshes a frame every 16ms, and it takes milliseconds to check the process name.
    /// It's not worth checking every frame, so <see cref="IsGameActive"/> caches the results for <see cref="GameActiveCheckInterval"/> milliseconds.
    /// </summary>
    private long _gameActiveCheckedAt;

    /// <inheritdoc cref="_gameActiveCheckedAt" />
    private bool _gameActiveCached;

    public MusicGuidedWindow()
    {
        InitializeComponent();

        DpiAwarenessExtension.InitializeDpiAwareness(this);
        KeyChips.ItemsSource = _chips;

        _renderTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(16)
        };
        _renderTimer.Tick += (_, _) => RenderFrame();

        _followTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(120)
        };
        _followTimer.Tick += (_, _) => FollowGameWindow();

        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    /// <summary>Triggered when ✕ is clicked in the upper right corner (the window is click-through, usually exit with Esc) </summary>
    public event Action? ExitRequested;

    /// <summary>
    /// Associated boot session: The rendering frame drives the session to rescale key positions when the window size changes.
    /// </summary>
    public MusicGuidedSession? Session
    {
        get => _session;
        set => _session = value;
    }

    /// <summary>
    /// Key parameters (shares the same configuration instance as the boot session).
    /// On-site fine-tuning changes this configuration. After the change, the session is immediately redrawn according to the new parameters and the configuration file is automatically written back.
    /// </summary>
    public MusicGuidedKeyLayoutConfig? KeyLayout { get; set; }

    /// <summary>
    /// Determine whether the game is in the foreground, provided by the creator according to the current running environment; when not set, judge according to the process name of the foreground window.
    /// </summary>
    public Func<bool>? IsGameForeground { get; set; }

    /// <summary>
    /// The game window has been pasted (IsLoaded will not change to true synchronously after Show(), so only the handle is looked at).
    /// </summary>
    public bool IsAttached => _gameHandle != 0 && !_isClosing;

    public (double Width, double Height) CanvasSize
        => (Math.Max(1, OverlayCanvas.ActualWidth), Math.Max(1, OverlayCanvas.ActualHeight));

    /// <summary>Scale ratio of screen height relative to 1080P (guiding circle parameters are all 1080P benchmark) </summary>
    private double LayoutScale
    {
        get
        {
            var height = OverlayCanvas.ActualHeight;
            return height > 1 ? height / MusicKeyLayout.ReferenceHeight : 1;
        }
    }

    /// <summary>
    /// Open the window and paste it over the game window.
    /// </summary>
    public bool Attach(nint gameHandle)
    {
        if (gameHandle == 0)
        {
            return false;
        }

        _gameHandle = gameHandle;

        if (!IsVisible)
        {
            Show();
        }

        UpdateBounds();
        SetClickThrough(true);

        FitStatusPanel();
        _renderTimer.Start();
        _followTimer.Start();
        return true;
    }

    /// <summary>
    /// The boot session is called back on the keyboard hook thread/startup thread. These methods will touch WPF elements and be transferred to the UI thread uniformly.
    /// </summary>
    private void OnUiThread(Action action)
    {
        if (_isClosing)
        {
            return;
        }

        var dispatcher = Dispatcher;
        if (dispatcher == null || dispatcher.CheckAccess())
        {
            action();
            return;
        }

        dispatcher.BeginInvoke(action);
    }

    public void UpdateDetach()
    {
        OnUiThread(UpdateDetachCore);
    }

    private void UpdateDetachCore()
    {
        _renderTimer.Stop();
        _followTimer.Stop();
        ClearRings();
        _chips.Clear();
        KeyChips.Items.Refresh();
    }

    public void UpdateSegment(int index, int total, IReadOnlyList<MusicGuidedPress> presses,
        IReadOnlyDictionary<char, GuidedKeyPosition> positions, string trackName,
        IReadOnlyList<int> satisfiedPressIndices)
    {
        OnUiThread(() => UpdateSegmentCore(index, total, presses, positions, trackName, satisfiedPressIndices));
    }

    private void UpdateSegmentCore(int index, int total, IReadOnlyList<MusicGuidedPress> presses,
        IReadOnlyDictionary<char, GuidedKeyPosition> positions, string trackName,
        IReadOnlyList<int> satisfiedPressIndices)
    {
        if (_isClosing)
        {
            return;
        }

        _segmentPresses = presses.ToArray();
        RebuildRings(positions);
        _contractionStart = Environment.TickCount64;

        var missing = new List<char>();
        foreach (var key in _segmentPresses.SelectMany(p => p.Keys).Distinct())
        {
            if (!positions.ContainsKey(key))
            {
                missing.Add(key);
            }
        }

        SegmentText.Text = total <= 0
            ? "Keys in this section"
            : $"No.{index + 1} / {total}paragraph · this paragraph{presses.Count}key press";
        TrackText.Text = trackName;
        UnmappedText.Text = missing.Count == 0
            ? string.Empty
            : $"The current instrument does not have these keys: {string.Join(' ', missing)}";
        UnmappedText.Visibility = missing.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

        RefreshChips(_segmentPresses);
        HintText.Foreground = HintBrush;
        HintText.Text = DefaultHint;

        ApplyProgress(satisfiedPressIndices, []);
    }

    public void UpdateProgress(IReadOnlyList<int> satisfiedPressIndices, IReadOnlyList<char> heldKeys)
    {
        OnUiThread(() => ApplyProgress(satisfiedPressIndices, heldKeys));
    }

    /// <summary>
    /// Changes in progress within a segment: The status panel ticks the keys that have been played, and the guide circle on the screen is replaced by
    /// "Has been played (green, shrinks and fades)/has been pressed (bright gold, stops on the keys to breathe)/waiting to be pressed (cyan anchor ring + spreading ripples)".
    /// The entire process is recalculated based on the current state every time, so if you press the wrong button and clear the section, you can correctly return to "waiting".
    /// </summary>
    private void ApplyProgress(IReadOnlyList<int> satisfiedPressIndices, IReadOnlyList<char> heldKeys)
    {
        if (_isClosing)
        {
            return;
        }

        var satisfied = new HashSet<int>(satisfiedPressIndices);
        var held = heldKeys.Count == 0 ? null : new HashSet<char>(heldKeys);

        for (var i = 0; i < _chips.Count; i++)
        {
            var done = satisfied.Contains(i);
            var chip = _chips[i];
            chip.Background = done ? ChipSatisfiedBrush : ChipPendingBrush;
            chip.BorderBrush = done ? SatisfiedBrush : PendingRingBrush;
            chip.Foreground = done ? ChipTextSatisfiedBrush : ChipTextPendingBrush;
        }

        if (_chips.Count > 0)
        {
            KeyChips.Items.Refresh();
        }

        foreach (var visual in _keys.Values)
        {
            var order = FindCurrentOrder(visual.Key, satisfied);
            if (order < 0)
            {
                // The key that this key participated in has been played: a shrinking green circle is left to indicate "pressed"
                visual.SetSatisfied();
            }
            else if (held != null && held.Contains(visual.Key))
            {
                visual.SetHeld();
            }
            else
            {
                visual.SetActive();
            }
        }
    }

    public void UpdateError(string wrongKeys)
    {
        OnUiThread(() => UpdateErrorCore(wrongKeys));
    }

    private void UpdateErrorCore(string wrongKeys)
    {
        if (_isClosing)
        {
            return;
        }

        HintText.Foreground = ErrorBrush;
        HintText.Text = string.IsNullOrEmpty(wrongKeys)
            ? "I pressed the wrong button, please try this section again."
            : $"If you press the wrong button ({wrongKeys}), try this section again.";

        foreach (var chip in _chips)
        {
            chip.Background = ChipErrorBrush;
            chip.BorderBrush = ErrorBrush;
            chip.Foreground = ChipTextErrorBrush;
        }

        KeyChips.Items.Refresh();

        var now = Environment.TickCount64;
        foreach (var visual in _keys.Values)
        {
            if (visual.IsActive)
            {
                visual.FlashError(now);
            }
        }

        ScheduleHintRestore();
    }

    /// <summary>Player grabs the shot (incorrect order within the segment): unclear segment, no error, only prompts which button to press currently </summary>
    public void UpdateOrderHint(string expectedKeys)
    {
        OnUiThread(() => UpdateOrderHintCore(expectedKeys));
    }

    private void UpdateOrderHintCore(string expectedKeys)
    {
        if (_isClosing)
        {
            return;
        }

        ShowTransientHint(HeldRingBrush, string.IsNullOrEmpty(expectedKeys)
            ? "Play in order: Play the previously unfinished key first."
            : $"Play in order: press {expectedKeys} first");
    }

    public void UpdateCompleted(string trackName)
    {
        OnUiThread(() => UpdateCompletedCore(trackName));
    }

    private void UpdateCompletedCore(string trackName)
    {
        if (_isClosing)
        {
            return;
        }

        HintText.Foreground = SatisfiedBrush;
        HintText.Text = string.IsNullOrEmpty(trackName)
            ? "The whole song has been played!"
            : $"'{trackName}' has been played in its entirety!";

        ClearRings();
    }

    public void UpdateStopped(string reason)
    {
        OnUiThread(() => UpdateStoppedCore(reason));
    }

    /// <summary>Display key source (resolution/parameter automatically recognized, or reason for falling back to configuration parameters) </summary>
    public void UpdateDetection(string text)
    {
        OnUiThread(() => UpdateDetectionCore(text));
    }

    private void UpdateDetectionCore(string text)
    {
        if (_isClosing)
        {
            return;
        }

        DetectionText.Text = text ?? string.Empty;
    }

    private void UpdateStoppedCore(string reason)
    {
        if (_isClosing)
        {
            return;
        }

        HintText.Foreground = HintBrush;
        HintText.Text = string.IsNullOrEmpty(reason) ? "Guided follow-up has ended" : $"Guided follow-up has ended: {reason}";

        ClearRings();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        SetClickThrough(true);
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _isClosing = true;
        _renderTimer.Stop();
        _followTimer.Stop();
        _hintTimer?.Stop();
    }

    private void OnExitClick(object sender, RoutedEventArgs e)
    {
        ExitRequested?.Invoke();
    }

    /// <summary>
    /// Find the sequence number of the key in the segment that "has not yet been played" for this key; when the key has been played (or there is no such key in this segment), -1 is returned.
    /// </summary>
    private int FindCurrentOrder(char key, HashSet<int> satisfied)
    {
        for (var i = 0; i < _segmentPresses.Length; i++)
        {
            if (!satisfied.Contains(i) && _segmentPresses[i].Keys.Contains(key))
            {
                return i;
            }
        }

        return -1;
    }

    private void ClearRings()
    {
        foreach (var visual in _keys.Values)
        {
            OverlayCanvas.Children.Remove(visual.Root);
        }

        _keys.Clear();
    }

    /// <summary>
    /// Rebuild the guidance circle according to the current paragraph (and the position after fine-tuning in the field): one circle for each key to be pressed in this paragraph.
    /// </summary>
    private void RebuildRings(IReadOnlyDictionary<char, GuidedKeyPosition> positions)
    {
        ClearRings();

        var thickness = Math.Max(1.5, (KeyLayout?.RingThickness ?? 3.2) * LayoutScale);
        foreach (var key in _segmentPresses.SelectMany(p => p.Keys).Distinct())
        {
            if (!positions.TryGetValue(key, out var position))
            {
                // The current instrument does not have this key: no circle is drawn, and it is listed by the prompt in the status panel.
                continue;
            }

            var visual = new KeyVisual(key, position, thickness);
            _keys[key] = visual;
            OverlayCanvas.Children.Add(visual.Root);
        }
    }

    /// <summary>
    /// Paste the window to the game client area (consistent with the positioning method of HtmlMaskWindow).
    /// </summary>
    private void UpdateBounds()
    {
        if (_gameHandle == 0)
        {
            return;
        }

        var rect = SystemControl.GetCaptureRect(_gameHandle);
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            return;
        }

        var scale = DpiHelper.GetScale(_gameHandle);
        _dpiScaleX = scale.X <= 0 ? 1 : scale.X;
        _dpiScaleY = scale.Y <= 0 ? 1 : scale.Y;

        Left = rect.Left / _dpiScaleX;
        Top = rect.Top / _dpiScaleY;
        Width = rect.Width / _dpiScaleX;
        Height = rect.Height / _dpiScaleY;
    }

    /// <summary>
    /// The game window follows when it is moved/zoomed and ensures that it is always on top.
    /// </summary>
    private void FollowGameWindow()
    {
        if (_gameHandle == 0 || _isClosing)
        {
            return;
        }

        var rect = SystemControl.GetCaptureRect(_gameHandle);
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            return;
        }

        var expectedWidth = rect.Width / _dpiScaleX;
        var expectedHeight = rect.Height / _dpiScaleY;
        if (Math.Abs(Width - expectedWidth) > 0.5 || Math.Abs(Height - expectedHeight) > 0.5
            || Math.Abs(Left - rect.Left / _dpiScaleX) > 0.5 || Math.Abs(Top - rect.Top / _dpiScaleY) > 0.5)
        {
            UpdateBounds();
        }

        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (hwnd != 0)
        {
            _ = SetWindowPos(hwnd, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
        }
    }

    /// <summary>
    /// Click penetration + never grab focus: does not accept the mouse, and will not push the game window down when activated.
    /// (The user requested "automatically return to the game interface after entering the performance", and the overlay itself cannot steal the front desk).
    /// </summary>
    public void SetClickThrough(bool enabled)
    {
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (hwnd == 0)
        {
            return;
        }

        var style = User32.GetWindowLong(hwnd, User32.WindowLongFlags.GWL_EXSTYLE);
        var value = (long)style;
        if (enabled)
        {
            value |= (long)User32.WindowStylesEx.WS_EX_TRANSPARENT;
            value |= (long)User32.WindowStylesEx.WS_EX_LAYERED;
            value |= (long)User32.WindowStylesEx.WS_EX_TOOLWINDOW;
            value |= (long)User32.WindowStylesEx.WS_EX_NOACTIVATE;
        }
        else
        {
            value &= ~(long)User32.WindowStylesEx.WS_EX_TRANSPARENT;
            value &= ~(long)User32.WindowStylesEx.WS_EX_NOACTIVATE;
        }

        User32.SetWindowLong(hwnd, User32.WindowLongFlags.GWL_EXSTYLE, (nint)value);
    }

    /// <summary>
    /// The panel width is narrowed by the window width to avoid overflowing in narrow game windows.
    /// </summary>
    private void FitStatusPanel()
    {
        StatusPanel.MaxWidth = Math.Max(240, Width - 80);
    }

    private void RefreshChips(IReadOnlyList<MusicGuidedPress> presses)
    {
        _chips.Clear();
        foreach (var press in presses)
        {
            _chips.Add(new ChipVisual(press.Display));
        }

        KeyChips.Items.Refresh();
    }

    private void ScheduleHintRestore()
    {
        var restore = new DispatcherTimer { Interval = ErrorFlashDuration };
        restore.Tick += (_, _) =>
        {
            restore.Stop();
            if (!_isClosing)
            {
                HintText.Foreground = HintBrush;
            }
        };
        restore.Start();
    }

    /// <summary>
    /// Whether the game is in the foreground (results are cached for <see cref="GameActiveCheckInterval"/> milliseconds to avoid looking up the process name every frame).
    ///
    /// The overlay is on top and can be clicked through. Players may switch to other programs at any time; the Esc/Ctrl key combination pressed at this time should not be used.
    /// It applies to the boot session, otherwise closing a dialog box elsewhere will abort the entire boot session.
    /// </summary>
    private bool IsGameActive()
    {
        var now = Environment.TickCount64;
        if (now - _gameActiveCheckedAt < GameActiveCheckInterval)
        {
            return _gameActiveCached;
        }

        _gameActiveCheckedAt = now;
        _gameActiveCached = IsGameForeground?.Invoke() ?? SystemControl.IsGameForeground(null);
        return _gameActiveCached;
    }

    /// <summary>
    /// Refresh every frame: Let the anchor circle on each key to be pressed breathe, and the ripples spread outward and fade out.
    /// </summary>
    private void RenderFrame()
    {
        if (_isClosing)
        {
            return;
        }

        // The window is click-through and cannot get keyboard focus, so asynchronous key status detection is used to support Esc exit and on-site fine-tuning.
        // These hotkeys are only recognized when the game is in the foreground: pressing Esc / Ctrl after switching to another program should not affect the boot session.
        var gameActive = IsGameActive();
        if (gameActive && IsKeyDown((int)User32.VK.VK_ESCAPE))
        {
            if (!_escapeHeld)
            {
                _escapeHeld = true;
                ExitRequested?.Invoke();
            }
        }
        else
        {
            _escapeHeld = false;
        }

        PollCalibration(gameActive);

        // Let the session recalculate keystrokes when the game window is moved/scaled during the session.
        PumpSession();

        if (_keys.Count == 0)
        {
            return;
        }

        var now = Environment.TickCount64;
        var period = Math.Max(200, ContractionPeriod.TotalMilliseconds);
        var phase = (now - _contractionStart) / period;

        foreach (var visual in _keys.Values)
        {
            visual.Render(phase, now);
        }
    }

    /// <summary>
    /// Let the session recalculate key positions when the canvas size changes; the session calls back to this window and adds reentrancy protection.
    /// </summary>
    private void PumpSession()
    {
        if (_isPumping || _session == null)
        {
            return;
        }

        _isPumping = true;
        try
        {
            _session.Pump();
        }
        finally
        {
            _isPumping = false;
        }
    }

    /// <summary>
    /// Fine-tune the position of the guidance circle on the spot: hold down Ctrl and press the direction keys / [ ] / , . / PgUp PgDn.
    /// It only responds when "the game is in the foreground + hold down Ctrl" to avoid accidentally changing the key position when playing normally or switching to other programs.
    /// </summary>
    private void PollCalibration(bool gameActive)
    {
        if (KeyLayout == null || _isClosing || _session == null)
        {
            return;
        }

        if (!gameActive || !IsKeyDown(VkControl))
        {
            // Not in the foreground of the game, or the keystroke history is cleared as soon as Ctrl is released.
            // Avoid the next press being treated as "still pressed" and missing a fine adjustment
            if (_downKeys.Count > 0)
            {
                _downKeys.Clear();
            }

            return;
        }

        var layout = KeyLayout;
        var step = IsKeyDown(VkShift) ? 10d : 1d;
        var changed = false;

        if (PressedOnce(VkLeft))
        {
            layout.BaseX -= step;
            changed = true;
        }

        if (PressedOnce(VkRight))
        {
            layout.BaseX += step;
            changed = true;
        }

        if (PressedOnce(VkUp))
        {
            layout.BaseY -= step;
            changed = true;
        }

        if (PressedOnce(VkDown))
        {
            layout.BaseY += step;
            changed = true;
        }

        if (PressedOnce(VkOemMinus))
        {
            layout.ColumnSpacing = Math.Max(10, layout.ColumnSpacing - step);
            changed = true;
        }

        if (PressedOnce(VkOemPlus))
        {
            layout.ColumnSpacing += step;
            changed = true;
        }

        if (PressedOnce(VkOem4))
        {
            layout.RowIndent = Math.Max(0, layout.RowIndent - step);
            changed = true;
        }

        if (PressedOnce(VkOem6))
        {
            layout.RowIndent += step;
            changed = true;
        }

        if (PressedOnce(VkOemComma))
        {
            layout.RowSpacing = Math.Max(10, layout.RowSpacing - step);
            changed = true;
        }

        if (PressedOnce(VkOemPeriod))
        {
            layout.RowSpacing += step;
            changed = true;
        }

        if (PressedOnce(VkPrior))
        {
            layout.RingRadius = Math.Max(8, layout.RingRadius - step);
            changed = true;
        }

        if (PressedOnce(VkNext))
        {
            layout.RingRadius += step;
            changed = true;
        }

        if (changed)
        {
            ApplyCalibration();
        }
        else if (PressedOnce(VkR))
        {
            // Ctrl+R: Re-identify the actual position of the keys from the game screen (no need to reopen after changing resolution or window size)
            RedetectKeys();
        }
        else if (PressedOnce(VkReturn))
        {
            ShowCalibrationStatus();
        }
    }

    /// <summary>
    /// Re-recognize key positions: The session will first remove the overlay from the screen (so as not to cut the guide circle itself),
    /// Capture a frame of the game screen and re-measure it. When the measurement is completed, write back the key parameters and redraw immediately.
    ///
    /// Frame capture and recognition are placed on background threads in the session (see <see cref="MusicGuidedSession.RedetectKeysAsync"/>):
    /// This is the UI thread where the keyboard hook callback is located. Synchronously waiting for the recognition to be completed will block the key callback and also block the overlay timer.
    /// </summary>
    private async void RedetectKeys()
    {
        if (_isPumping || _session == null)
        {
            return;
        }

        _isPumping = true;
        try
        {
            if (!await _session.RedetectKeysAsync())
            {
                HintText.Foreground = HintBrush;
                HintText.Text = "I couldn't recognize the keys on the screen, so I still circled the current parameters.";
                ScheduleHintRestore();
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Failed to re-recognize keys: {ex}");
        }
        finally
        {
            _isPumping = false;
        }
    }

    /// <summary>
    /// Fine-tuning takes effect: Let the session recalculate the position according to the new parameters and redraw the current segment (the circle will follow immediately),
    /// And display the current value on the status panel. The layout configuration is an ObservableObject,
    /// Its property changes are captured by the global configuration tracker and automatically saved to config.json.
    /// </summary>
    private void ApplyCalibration()
    {
        if (_isPumping || _session == null)
        {
            return;
        }

        // Make a note of "This set of numbers was adjusted by the player himself": next time you start booting, don't automatically recognize and overwrite them.
        // (User requirement: After manual fine-tuning is saved, the next time you open it, it will still be the position you adjusted last time).
        if (KeyLayout != null)
        {
            KeyLayout.ManualCalibrated = true;
        }

        _isPumping = true;
        try
        {
            _session.RefreshLayout();
        }
        finally
        {
            _isPumping = false;
        }

        ShowCalibrationStatus();
    }

    private void ShowCalibrationStatus()
    {
        var layout = KeyLayout;
        if (layout == null || _isClosing)
        {
            return;
        }

        ShowTransientHint(AccentBrush, $"Key position: X {layout.BaseX:0} Y {layout.BaseY:0} · Bond distance {layout.ColumnSpacing:0} ·"
                                       + $"Spacing {layout.RowSpacing:0} · Indent {layout.RowIndent:0} · Circle {layout.RingRadius:0} (It has been automatically saved and will be used next time you open it)");
    }

    /// <summary>Display a sentence on the prompt line and automatically restore to the default prompt after a few seconds</summary>
    private void ShowTransientHint(Brush brush, string text)
    {
        HintText.Foreground = brush;
        HintText.Text = text;

        _hintTimer ??= CreateHintTimer();
        _hintTimer.Stop();
        _hintTimer.Start();
    }

    private DispatcherTimer CreateHintTimer()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (!_isClosing)
            {
                HintText.Foreground = HintBrush;
                HintText.Text = DefaultHint;
            }
        };
        return timer;
    }

    /// <summary>Asynchronous key status: Is this key pressed now</summary>
    private static bool IsKeyDown(int virtualKey)
        => (User32.GetAsyncKeyState(virtualKey) & 0x8000) != 0;

    /// <summary> Only returns true in the frame "just pressed" (long press will not trigger continuously) </summary>
    private bool PressedOnce(int virtualKey)
    {
        if (!IsKeyDown(virtualKey))
        {
            _downKeys.Remove(virtualKey);
            return false;
        }

        return _downKeys.Add(virtualKey);
    }

    /// <summary>The four states of the guidance circle</summary>
    private enum KeyState
    {
        /// <summary>Not in this paragraph</summary>
        Idle,

        /// <summary>I need to press this paragraph, but I haven’t pressed it yet</summary>
        Pending,

        /// The <summary> chord has been held down, but this time the key has not been pressed all the way </summary>
        Held,

        /// <summary>This time the key has been played correctly </summary>
        Satisfied
    }

    /// <summary>
    /// A guide ring = an "anchor ring" that fits around the edge of the key + a circle of ripples that spreads outward.
    ///
    /// The anchor ring does not perform shrinking animation: it stops on the edge of the key (radius = measured key button radius), and you can see whether there is registration at any time.
    /// There will be no situation where "the circle shrinks to half and you can't see where to put it"; "it's time to press" is expressed by the ripples that spread out and fade out from the anchor circle.
    /// The anchor ring is made of two layers of dark strokes and high-saturation bright-color thin rings, which are conspicuous even when pressed against the off-white keys.
    ///
    /// The circle leaves a gap (<see cref="GapHalfAngle"/>) at the bottom: the bottom of the Genshin Impact key button presses the roll call
    /// (do / re / mi...) and key letter blocks, the full circle will be drawn across them, leaving an opening and the circle will only stick to the edge of the button.
    /// If the keys are blocked, you can't see which one to press.
    /// </summary>
    private sealed class KeyVisual
    {
        /// <summary>Bottom notch half angle (degree): The part not drawn = directly below ± this angle</summary>
        private const double GapHalfAngle = 45d;

        /// <summary>Anchor ring: dark stroke + bright thin ring (always stop at the edge of the key) </summary>
        private readonly List<RingShape> _anchor = [];

        /// <summary>Ripples: A bright circle of color spreading out from the anchor circle</summary>
        private readonly List<RingShape> _ripple = [];

        private readonly ScaleTransform _anchorScale = new(1, 1);
        private readonly ScaleTransform _rippleScale = new(1, 1);

        private KeyState _state = KeyState.Pending;
        private long _errorStart = -1;

        public KeyVisual(char key, GuidedKeyPosition position, double thickness)
        {
            Key = key;

            var radius = Math.Max(6, position.Size / 2);
            var box = radius * 2 * 1.9;

            Root = new Canvas
            {
                Width = box,
                Height = box,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(Root, position.X - box / 2);
            Canvas.SetTop(Root, position.Y - box / 2);

            var center = box / 2;

            var anchorHost = CreateLayer(box, _anchorScale);
            AddArc(anchorHost, _anchor, center, radius, thickness * 2.4, RingHaloBrush, 0.45, false);
            AddArc(anchorHost, _anchor, center, radius, thickness, PendingRingBrush, 1);
            Root.Children.Add(anchorHost);

            var rippleHost = CreateLayer(box, _rippleScale);
            AddArc(rippleHost, _ripple, center, radius, Math.Max(2, thickness * 1.6), PendingRingBrush, 0.6,
                true, new BlurEffect { Radius = Math.Max(3, thickness * 2.2), KernelType = KernelType.Gaussian });
            Root.Children.Add(rippleHost);
        }

        public char Key { get; }

        public Canvas Root { get; }

        public bool IsActive => _state != KeyState.Idle;

        public void SetIdle()
        {
            _state = KeyState.Idle;
            Repaint();
        }

        public void SetActive()
        {
            _state = KeyState.Pending;
            _errorStart = -1;
            Repaint();
        }

        public void SetHeld()
        {
            _state = KeyState.Held;
            _errorStart = -1;
            Repaint();
        }

        public void SetSatisfied()
        {
            _state = KeyState.Satisfied;
            _errorStart = -1;
            Repaint();
        }

        public void FlashError(long now)
        {
            _errorStart = now;
            ApplyBrush(ErrorRingBrush);
            SetLayerOpacity(_anchor, 1);
            SetLayerOpacity(_ripple, 0.8);
            _anchorScale.ScaleX = _anchorScale.ScaleY = 1.06;
            _rippleScale.ScaleX = _rippleScale.ScaleY = 1.06;
            Root.Opacity = 1;
        }

        /// <summary>Set a static appearance according to the current state (do not participate in breathing animation) </summary>
        private void Repaint()
        {
            if (_state == KeyState.Idle)
            {
                Root.Opacity = 0;
                return;
            }

            Root.Opacity = 1;
            ApplyBrush(_state switch
            {
                KeyState.Held => HeldRingBrush,
                KeyState.Satisfied => SatisfiedRingBrush,
                _ => PendingRingBrush
            });

            // Finished playing: The entire circle shrinks and fades, leaving a trace of "clicked" (a small green faint circle)
            var done = _state == KeyState.Satisfied;
            var scale = done ? 0.62 : 1d;
            _anchorScale.ScaleX = _anchorScale.ScaleY = scale;
            _rippleScale.ScaleX = _rippleScale.ScaleY = scale;
            SetLayerOpacity(_anchor, done ? 0.5 : 1);
            SetLayerOpacity(_ripple, done ? 0.2 : 0);
        }

        /// <summary>
        /// Refreshed every frame. When pressed, the anchor ring breathes gently in place, and the ripples spread out from the anchor ring and fade out; press and hold the anchor ring to breathe, and the ripples shrink;
        /// Make a heartbeat pulse during the red flash.
        /// </summary>
        public void Render(double phase, long now)
        {
            if (_state == KeyState.Idle)
            {
                return;
            }

            if (_errorStart >= 0)
            {
                if (now - _errorStart >= ErrorFlashDuration.TotalMilliseconds)
                {
                    _errorStart = -1;
                    Repaint();
                    return;
                }

                var pulse = 1.06 + 0.06 * Math.Sin((now - _errorStart) / 55d);
                _anchorScale.ScaleX = _anchorScale.ScaleY = pulse;
                _rippleScale.ScaleX = _rippleScale.ScaleY = pulse;
                return;
            }

            if (_state == KeyState.Satisfied)
            {
                return;
            }

            if (_state == KeyState.Held)
            {
                // Already pressed: the anchor circle breathes in place and no longer spreads outward (wait for this set of chords to be pressed completely)
                _anchorScale.ScaleX = _anchorScale.ScaleY = 1 + 0.03 * Math.Sin(phase * 4 * Math.PI);
                SetLayerOpacity(_anchor, 1);
                SetLayerOpacity(_ripple, 0);
                return;
            }

            // Waiting to press: The anchor ring is always marked on the key (slight breathing), the ripples spread out from the anchor ring and fade out, prompting "Press now"
            var breath = 0.5 + 0.5 * Math.Sin(phase * 2 * Math.PI);
            _anchorScale.ScaleX = _anchorScale.ScaleY = 1 + 0.015 * breath;
            SetLayerOpacity(_anchor, 0.8 + 0.2 * breath);

            var cycle = phase - Math.Floor(phase);
            var grow = 1 + 0.32 * cycle;
            _rippleScale.ScaleX = _rippleScale.ScaleY = grow;
            var fade = cycle < 0.15 ? cycle / 0.15 : 1 - (cycle - 0.15) / 0.85;
            SetLayerOpacity(_ripple, fade);
        }

        /// <summary>Change the color of the entire set of circles (the dark stroke does not change accordingly, it is only responsible for pressing the background color) </summary>
        private void ApplyBrush(Brush brush)
        {
            foreach (var shape in _anchor.Where(x => x.Tinted))
            {
                shape.Shape.Stroke = brush;
            }

            foreach (var shape in _ripple.Where(x => x.Tinted))
            {
                shape.Shape.Stroke = brush;
            }
        }

        private static void SetLayerOpacity(List<RingShape> layer, double factor)
        {
            foreach (var shape in layer)
            {
                shape.Shape.Opacity = shape.BaseOpacity * factor;
            }
        }

        /// <summary>One-layer circle: a canvas that is aligned with the center of the circle and can be scaled as a whole</summary>
        private static Canvas CreateLayer(double size, ScaleTransform scale)
        {
            return new Canvas
            {
                Width = size,
                Height = size,
                IsHitTestVisible = false,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = scale
            };
        }

        /// <summary>
        /// Draw an arc (leaving a gap at the bottom). The angle is calculated according to the WPF canvas: the y-axis is downward, 90° is exactly below,
        /// 缺口 = 90°±<see cref="GapHalfAngle"/>，其余 270° 用一条大弧补上。
        /// </summary>
        private static void AddArc(Canvas host, List<RingShape> layer, double center, double radius,
            double thickness, Brush brush, double opacity, bool tinted = true, Effect? effect = null)
        {
            var gap = GapHalfAngle * Math.PI / 180d;
            var startAngle = Math.PI / 2 + gap;
            var endAngle = Math.PI / 2 - gap;

            var figure = new PathFigure
            {
                StartPoint = new Point(center + radius * Math.Cos(startAngle), center + radius * Math.Sin(startAngle)),
                IsClosed = false,
                IsFilled = false
            };
            figure.Segments.Add(new ArcSegment
            {
                Point = new Point(center + radius * Math.Cos(endAngle), center + radius * Math.Sin(endAngle)),
                Size = new Size(radius, radius),
                IsLargeArc = true,
                SweepDirection = SweepDirection.Clockwise
            });

            var path = new Path
            {
                Data = new PathGeometry([figure]),
                Stroke = brush,
                StrokeThickness = thickness,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Opacity = opacity,
                IsHitTestVisible = false
            };
            if (effect != null)
            {
                path.Effect = effect;
            }

            host.Children.Add(path);
            layer.Add(new RingShape(path, opacity, tinted));
        }

        private sealed record RingShape(Shape Shape, double BaseOpacity, bool Tinted);
    }

    /// <summary>
    /// Keybox on the status panel. Width adaptive: The text of the chord is "E + T", which is much longer than the single key.
    /// The font size is reduced by one step according to the length of the text to ensure that the entire key position can be fully displayed.
    /// </summary>
    private sealed class ChipVisual(string text)
    {
        public string Text { get; set; } = text;

        /// <summary>Single key 19, chords with two or three keys 15, longer chords 13</summary>
        public double FontSize { get; } = text.Length switch
        {
            <= 2 => 19,
            <= 5 => 15,
            _ => 13
        };

        public Brush Background { get; set; } = ChipPendingBrush;

        public Brush BorderBrush { get; set; } = PendingRingBrush;

        public Brush Foreground { get; set; } = ChipTextPendingBrush;
    }
}
