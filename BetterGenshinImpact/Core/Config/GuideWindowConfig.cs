using System;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.Core.Config;

/// <summary>
/// Floating window configuration: preferences and window geometry. Playback progress, collections, and history are saved in separate files under User/GuideWindow and are not placed here.
/// (See Docs/design/guide-window.md section 12.2)
/// </summary>
[Serializable]
public partial class GuideWindowConfig : ObservableObject
{
    /// <summary>
    /// Default homepage, homepage of station B
    /// </summary>
    public const string DefaultHomeUrl = "https://www.bilibili.com/";

    /// <summary>
    /// Home page: Open when there is no previous page
    /// </summary>
    [ObservableProperty]
    private string _homeUrl = DefaultHomeUrl;

    /// <summary>
    /// Whether the small window is currently open for "restore last state when entering the game". Write when opening or closing the small window
    /// </summary>
    [ObservableProperty]
    private bool _wasOpen;

    /// <summary>
    /// Whether to automatically open a small window when entering the game (the screenshot maker is bound to the game window)
    /// </summary>
    [ObservableProperty]
    private GuideAutoOpenMode _autoOpenOnGameStart = GuideAutoOpenMode.RestoreLast;

    /// <summary>
    /// The game automatically hides when it is minimized or switched to other programs.
    /// </summary>
    [ObservableProperty]
    private bool _hideWhenGameInactive = true;

    /// <summary>
    /// When the small window and the game are not on the same monitor, the game will not be hidden when it is switched to the background (the game will still be hidden when it is minimized)
    /// </summary>
    [ObservableProperty]
    private bool _keepVisibleOnOtherMonitor = true;

    /// <summary>
    /// Pause the video when the small window is hidden (hidden by the user or automatically); hiding caused by tasks is determined by <see cref="PauseDuringTask"/>
    /// </summary>
    [ObservableProperty]
    private bool _pauseWhenHidden;

    /// <summary>
    /// Hide small windows when executing independent tasks, schedulers, one-stop tasks, etc.
    /// </summary>
    [ObservableProperty]
    private bool _hideDuringTask = true;

    /// <summary>
    /// Pause video when task starts
    /// </summary>
    [ObservableProperty]
    private bool _pauseDuringTask = true;

    /// <summary>
    /// After the task is completed, the small window will be restored (playback will not continue automatically)
    /// </summary>
    [ObservableProperty]
    private bool _restoreAfterTask = true;

    /// <summary>
    /// Opacity when the mouse is not on the small window, 0.2–1.0
    /// </summary>
    [ObservableProperty]
    private double _opacity = 0.85;

    /// <summary>
    /// Mouse penetration: The small window does not accept the mouse, and the click falls to the game below
    /// </summary>
    [ObservableProperty]
    private bool _isClickThrough;

    /// <summary>
    /// In interactive mode, the number of seconds after the mouse leaves the small window will automatically end; 0 means it will not end automatically.
    /// </summary>
    [ObservableProperty]
    private int _interactionAutoExitSeconds = 2;

    /// <summary>
    /// Always on top
    /// </summary>
    [ObservableProperty]
    private bool _topmost = true;

    /// <summary>
    /// Position mode: follow the game window or place freely
    /// </summary>
    [ObservableProperty]
    private GuidePositionMode _positionMode = GuidePositionMode.Free;

    /// <summary>
    /// The corner of the game client area that is docked when following the game
    /// </summary>
    [ObservableProperty]
    private GuideAnchor _followAnchor = GuideAnchor.TopRight;

    /// <summary>
    /// The horizontal distance (physical pixels) between the small window and the docking corner when following the game. If it is empty, the default margin will be used.
    /// </summary>
    [ObservableProperty]
    private int? _followOffsetX;

    /// <summary>
    /// The vertical distance (physical pixels) between the small window and the docking corner when following the game. If it is empty, the default margin will be used.
    /// </summary>
    [ObservableProperty]
    private int? _followOffsetY;

    /// <summary>
    /// The screen abscissa (physical pixels) of the upper left corner of the small window in free mode
    /// </summary>
    [ObservableProperty]
    private int? _freeLeft;

    /// <summary>
    /// Screen ordinate (physical pixel) of the upper left corner of the small window in free mode
    /// </summary>
    [ObservableProperty]
    private int? _freeTop;

    /// <summary>
    /// Small window width (physical pixels), converted to 480 DIP when empty
    /// </summary>
    [ObservableProperty]
    private int? _windowWidth;

    /// <summary>
    /// Small window height (physical pixels), converted to 270 DIP when empty
    /// </summary>
    [ObservableProperty]
    private int? _windowHeight;

    /// <summary>
    /// Whether it is currently in immersive mode (full screen of station B web page)
    /// </summary>
    [ObservableProperty]
    private bool _immersive;

    /// <summary>
    /// Remember immersive mode and use it next time you open a video
    /// </summary>
    [ObservableProperty]
    private bool _rememberImmersive = true;

    /// <summary>
    /// Scale the small window according to the video ratio in immersive mode
    /// </summary>
    [ObservableProperty]
    private bool _lockAspectInImmersive = true;

    /// <summary>
    /// When the window bar is hidden, the playback progress line is displayed at the bottom of the small window.
    /// </summary>
    [ObservableProperty]
    private bool _showProgressLine = true;

    /// <summary>
    /// Web page zoom ratio
    /// </summary>
    [ObservableProperty]
    private double _zoomFactor = 1.0;

    /// <summary>
    /// Number of seconds to fast forward and rewind, 1–60
    /// </summary>
    [ObservableProperty]
    private int _seekSeconds = 5;

    /// <summary>
    /// The step size for each speed adjustment
    /// </summary>
    [ObservableProperty]
    private double _rateStep = 0.25;

    /// <summary>
    /// Press and hold to temporarily accelerate the speed, 1.25–4.0
    /// </summary>
    [ObservableProperty]
    private double _boostRate = 2.0;

    /// <summary>
    /// The step size for each volume adjustment (0–1)
    /// </summary>
    [ObservableProperty]
    private double _volumeStep = 0.1;

    /// <summary>
    /// When to jump to the last viewed position
    /// </summary>
    [ObservableProperty]
    private GuideResumeMode _resumeMode = GuideResumeMode.FromLibrary;

    /// <summary>
    /// When resuming playback, the recorded speed will be restored at the same time
    /// </summary>
    [ObservableProperty]
    private bool _restorePlaybackRate = true;

    /// <summary>
    /// Automatically turn on Chinese subtitles when opening Bilibili videos
    /// </summary>
    [ObservableProperty]
    private bool _autoEnableChineseSubtitle = true;

    /// <summary>
    /// Subtitle floating window switch
    /// </summary>
    [ObservableProperty]
    private bool _subtitleWindowEnabled;

    /// <summary>
    /// Subtitle floating window font size, 12–48
    /// </summary>
    [ObservableProperty]
    private double _subtitleFontSize = 22;

    /// <summary>
    /// Subtitle float background opacity, 0–0.8
    /// </summary>
    [ObservableProperty]
    private double _subtitleBackgroundOpacity = 0.4;

    /// <summary>
    /// Hide the subtitles in the web page when the subtitle floating window is turned on
    /// </summary>
    [ObservableProperty]
    private bool _hidePageSubtitle = true;

    /// <summary>
    /// The position of the center of the subtitle floating window relative to the width of the game screen, 0–1
    /// </summary>
    [ObservableProperty]
    private double _subtitleCenterXRatio = 0.5;

    /// <summary>
    /// The distance between the bottom edge of the subtitle floating window and the bottom of the game screen, as a proportion of the height of the game screen, 0–1
    /// </summary>
    [ObservableProperty]
    private double _subtitleBottomRatio = 0.22;

    /// <summary>
    /// The maximum width of the subtitle floating window, as a proportion of the width of the game screen, 0.2–1
    /// </summary>
    [ObservableProperty]
    private double _subtitleWidthRatio = 0.6;

    /// <summary>
    /// Intelligent Transparency: When the mouse passes through the small window, it will automatically fade out, revealing the game screen below.
    /// </summary>
    [ObservableProperty]
    private bool _smartFadeEnabled = true;

    /// <summary>
    /// Smart transparency faded opacity, 0.1–0.8
    /// </summary>
    [ObservableProperty]
    private double _smartFadeOpacity = 0.25;

    /// <summary>
    /// Video links in map points are opened in a small window by default.
    /// </summary>
    [ObservableProperty]
    private bool _openMapVideoInWindow = true;

    /// <summary>
    /// When the main interface is activated, identify the B site link in the clipboard and ask whether to open it in a small window
    /// </summary>
    [ObservableProperty]
    private bool _clipboardPromptEnabled = true;

    /// <summary>
    /// Has the prompt "Hold Alt to operate a small window" been displayed?
    /// </summary>
    [ObservableProperty]
    private bool _altHintShown;
}

/// <summary>
/// How to automatically open a small window when entering the game
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<GuideAutoOpenMode>))]
public enum GuideAutoOpenMode
{
    /// <summary>Does not open automatically</summary>
    Never,

    /// <summary>The small window was opened when you exited last time</summary>
    RestoreLast,

    /// <summary>Always open </summary>
    Always,
}

/// <summary>
/// Window position mode
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<GuidePositionMode>))]
public enum GuidePositionMode
{
    /// <summary>Follow the game window movement</summary>
    FollowGame,

    /// <summary>Freely placed on screen</summary>
    Free,
}

/// <summary>
/// The corner of the game client area that is docked when following the game
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<GuideAnchor>))]
public enum GuideAnchor
{
    /// <summary>Top left</summary>
    TopLeft,

    /// <summary>Top right</summary>
    TopRight,

    /// <summary>Bottom left</summary>
    BottomLeft,

    /// <summary>Bottom right</summary>
    BottomRight,
}

/// <summary>
/// When to jump to the last viewed position
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<GuideResumeMode>))]
public enum GuideResumeMode
{
    /// <summary> Only when opening from favorites or viewing history </summary>
    FromLibrary,

    /// <summary>When opening any recorded video</summary>
    Always,

    /// <summary>Never</summary>
    Never,
}
