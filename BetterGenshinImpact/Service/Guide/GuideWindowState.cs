using System;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.Service.Guide;

/// <summary>
/// The current status of the small window is written by <see cref="GuideWindowService"/> in the interface thread. The small window, subtitle floating window and settings page are bound to it.
/// </summary>
public partial class GuideWindowState : ObservableObject
{
    /// <summary>
    /// Whether the small window is open (the web page has been created)
    /// </summary>
    [ObservableProperty]
    private bool _isOpen;

    /// <summary>
    /// Whether the small window is currently displayed on the screen
    /// </summary>
    [ObservableProperty]
    private bool _isShown;

    /// <summary>
    /// Whether the mouse is currently penetrating (the result of combining user settings, scenes and interaction modes)
    /// </summary>
    [ObservableProperty]
    private bool _isClickThrough;

    /// <summary>
    /// Whether focus is currently allowed, only true in interactive mode
    /// </summary>
    [ObservableProperty]
    private bool _isActivatable;

    /// <summary>
    /// Current opacity
    /// </summary>
    [ObservableProperty]
    private double _opacity = 1;

    /// <summary>
    /// Whether window bars are currently allowed to be displayed (hover or interactive mode)
    /// </summary>
    [ObservableProperty]
    private bool _isBarAllowed;

    /// <summary>
    /// Is it in interactive mode?
    /// </summary>
    [ObservableProperty]
    private bool _isInteraction;

    /// <summary>
    /// Is it in immersive mode?
    /// </summary>
    [ObservableProperty]
    private bool _isImmersive;

    /// <summary>
    /// Whether to always keep it on top
    /// </summary>
    [ObservableProperty]
    private bool _isTopmost = true;

    /// <summary>
    /// Hidden by user
    /// </summary>
    [ObservableProperty]
    private bool _isHiddenByUser;

    /// <summary>
    /// Automatically hidden due to task running
    /// </summary>
    [ObservableProperty]
    private bool _isHiddenByTask;

    /// <summary>
    /// Automatically hidden because the game is minimized or switched to the background
    /// </summary>
    [ObservableProperty]
    private bool _isHiddenByGame;

    /// <summary>
    /// Web page title
    /// </summary>
    [ObservableProperty]
    private string _title = string.Empty;

    /// <summary>
    /// Web page address
    /// </summary>
    [ObservableProperty]
    private string _url = string.Empty;

    /// <summary>
    /// Is there a video on the current page?
    /// </summary>
    [ObservableProperty]
    private bool _hasVideo;

    /// <summary>
    /// Whether the current video has been collected
    /// </summary>
    [ObservableProperty]
    private bool _isFavorite;

    /// <summary>
    /// is playing
    /// </summary>
    [ObservableProperty]
    private bool _isPlaying;

    /// <summary>
    /// Current location (seconds)
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Progress))]
    [NotifyPropertyChangedFor(nameof(TimeText))]
    private double _currentTime;

    /// <summary>
    /// Duration (seconds)
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Progress))]
    [NotifyPropertyChangedFor(nameof(HasProgress))]
    [NotifyPropertyChangedFor(nameof(TimeText))]
    private double _duration;

    /// <summary>
    /// Double speed
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RateText))]
    private double _playbackRate = 1;

    /// <summary>
    /// Volume, 0–1
    /// </summary>
    [ObservableProperty]
    private double _volume = 1;

    /// <summary>
    /// Is the web page muted?
    /// </summary>
    [ObservableProperty]
    private bool _isMuted;

    /// <summary>
    /// Is it possible to go back
    /// </summary>
    [ObservableProperty]
    private bool _canGoBack;

    /// <summary>
    /// Is there a previous episode?
    /// </summary>
    [ObservableProperty]
    private bool _hasPrevEpisode;

    /// <summary>
    /// Is there a next episode?
    /// </summary>
    [ObservableProperty]
    private bool _hasNextEpisode;

    /// <summary>
    /// Episode text, such as "P3/12", empty if there is no episode
    /// </summary>
    [ObservableProperty]
    private string _episodeText = string.Empty;

    /// <summary>
    /// Whether the barrage is enabled or not. If the site does not support it, it will be null.
    /// </summary>
    [ObservableProperty]
    private bool? _danmaku;

    /// <summary>
    /// Video aspect ratio, 16:9 without video
    /// </summary>
    [ObservableProperty]
    private double _aspectRatio = 16d / 9d;

    /// <summary>
    /// Current subtitle text
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSubtitle))]
    private string _subtitleText = string.Empty;

    /// <summary>
    /// Whether the subtitle floating window is in adjustment position mode
    /// </summary>
    [ObservableProperty]
    private bool _isSubtitleAdjusting;

    /// <summary>
    /// Hotkey feedback text
    /// </summary>
    [ObservableProperty]
    private string _osdText = string.Empty;

    /// <summary>
    /// The hotkey feedback serial number is incremented by one each time the feedback is displayed, and the interface restarts timing accordingly.
    /// </summary>
    [ObservableProperty]
    private int _osdSerial;

    /// <summary>
    /// Hotkey feedback display time (milliseconds)
    /// </summary>
    [ObservableProperty]
    private int _osdDurationMs = 1200;

    /// <summary>
    /// Web page exception description, will not be displayed if empty
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice))]
    private string _noticeText = string.Empty;

    /// <summary>
    /// Whether to provide "reload" under the webpage exception description
    /// </summary>
    [ObservableProperty]
    private bool _canReloadNotice;

    /// <summary>
    /// Playback progress, 0–1
    /// </summary>
    public double Progress => Duration > 0 ? Math.Clamp(CurrentTime / Duration, 0, 1) : 0;

    /// <summary>
    /// Is there progress that can be displayed (duration is known)
    /// </summary>
    public bool HasProgress => Duration > 0;

    /// <summary>
    /// Double speed text, such as "1.25x"
    /// </summary>
    public string RateText => $"{PlaybackRate:0.##}x";

    /// <summary>
    /// Time text, such as "12:35 / 20:10"
    /// </summary>
    public string TimeText => Duration > 0 ? $"{FormatTime(CurrentTime)} / {FormatTime(Duration)}" : FormatTime(CurrentTime);

    /// <summary>
    /// Whether there is subtitle text
    /// </summary>
    public bool HasSubtitle => !string.IsNullOrWhiteSpace(SubtitleText);

    /// <summary>
    /// Whether to display web page exception description
    /// </summary>
    public bool HasNotice => !string.IsNullOrEmpty(NoticeText);

    /// <summary>
    /// Show a hotkey feedback
    /// </summary>
    /// <param name="text">Feedback text</param>
    /// <param name="durationMs">Display duration (milliseconds) </param>
    public void ShowOsd(string text, int durationMs = 1200)
    {
        OsdDurationMs = durationMs;
        OsdText = text;
        OsdSerial++;
    }

    /// <summary>
    /// Seconds formatted as m:ss or h:mm:ss
    /// </summary>
    public static string FormatTime(double seconds)
    {
        if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0)
        {
            seconds = 0;
        }

        var time = TimeSpan.FromSeconds(Math.Floor(seconds));
        return time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : time.ToString(@"m\:ss");
    }
}
