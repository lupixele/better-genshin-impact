using System;
using System.Threading.Tasks;

namespace BetterGenshinImpact.Service.Guide;

/// <summary>
/// Player abstraction for small window web pages. Implemented by the playback bridge of the View layer, the service layer does not reference the WebView2 control (see Section 13 of the design document).
/// Members are only called in the interface thread, and events are also triggered in the interface thread.
/// </summary>
public interface IGuidePlayer
{
    /// <summary>
    /// The most recently reported playback status, which is null when the web page has not yet been reported.
    /// </summary>
    GuidePlayerState? State { get; }

    /// <summary>
    /// The current address of the web page, null when the web page has not been initialized.
    /// </summary>
    string? CurrentUrl { get; }

    /// <summary>
    /// Is it possible to go back
    /// </summary>
    bool CanGoBack { get; }

    /// <summary>
    /// Whether the entire web page is muted
    /// </summary>
    bool IsMuted { get; set; }

    /// <summary>
    /// Play status update
    /// </summary>
    event EventHandler<GuidePlayerState>? StateChanged;

    /// <summary>
    /// The current subtitle text changes. If there are no subtitles, it is an empty string.
    /// </summary>
    event EventHandler<string>? SubtitleChanged;

    /// <summary>
    /// Web page events: video switching, playback end, input box getting focus, etc.
    /// </summary>
    event EventHandler<GuidePlayerEvent>? EventRaised;

    /// <summary>
    /// Execute the play command. When the web page is not ready or the command fails, <see cref="GuideCommandResult.Ok"/> is returned as false and no exception is thrown.
    /// </summary>
    /// <param name="command">Command</param>
    /// <param name="value">Command parameters, such as fast forward seconds, double speed, volume </param>
    Task<GuideCommandResult> ExecuteAsync(GuidePlayerCommand command, double value = 0);

    /// <summary>
    /// Open the URL. When the web page has not been initialized, it will be opened after the initialization is completed.
    /// </summary>
    void Navigate(string url);

    /// <summary>
    /// Back
    /// </summary>
    void GoBack();

    /// <summary>
    /// Refresh
    /// </summary>
    void Reload();

    /// <summary>
    /// Set web page zoom ratio
    /// </summary>
    void SetZoom(double factor);
}

/// <summary>
/// Play command, one-to-one correspondence with cmd of page script window.__bgiGuide.exec
/// </summary>
public enum GuidePlayerCommand
{
    /// <summary>Play</summary>
    Play,

    /// <summary>Pause</summary>
    Pause,

    /// <summary>Play or pause </summary>
    Toggle,

    /// <summary>Relative jump, the parameter is the number of seconds, negative number goes back </summary>
    SeekBy,

    /// <summary> Jump to the specified position, the parameter is the number of seconds </summary>
    SeekTo,

    /// <summary>Set double speed </summary>
    SetRate,

    /// <summary>Set the volume, 0–1</summary>
    SetVolume,

    /// <summary>Previous episode</summary>
    PrevEpisode,

    /// <summary>Next episode</summary>
    NextEpisode,

    /// <summary>Enter or exit immersive mode. Parameter greater than 0 means entering </summary>
    SetImmersive,

    /// <summary> Whether to automatically turn on Chinese subtitles after a new video is loaded. A parameter greater than 0 means it is turned on </summary>
    SetAutoSubtitle,

    /// <summary>Whether to hide the subtitles in the web page, parameter greater than 0 means hiding </summary>
    SetPageSubtitleHidden,

    /// <summary>Switch barrage on and off (site B only), parameter greater than 0 means open </summary>
    SetDanmaku,

    /// <summary>Report the playback status immediately</summary>
    RequestState,
}

/// <summary>
/// Web event type
/// </summary>
public enum GuidePlayerEventKind
{
    /// <summary>Page script is ready (once per document) </summary>
    Ready,

    /// <summary>Switched to another video (including in-page jumps and cuts) </summary>
    VideoChanged,

    /// <summary>Video playback ends</summary>
    Ended,

    /// <summary>The web page refuses to play (autoplay policy or website restriction) </summary>
    PlayRejected,

    /// <summary>The input box in the web page gets focus</summary>
    EditFocus,

    /// <summary>The input box in the web page has lost focus</summary>
    EditBlur,

    /// <summary>The user exited the full screen page within the webpage</summary>
    ImmersiveExited,

    /// <summary>The web page process crashes repeatedly, requiring the user to reload</summary>
    Crashed,

    /// <summary>The browser process exits and the small window can only be closed and reopened</summary>
    BrowserExited,

    /// <summary>Web page initialization failed</summary>
    InitializeFailed,
}

/// <summary>
/// web event
/// </summary>
/// <param name="Kind">Event Type</param>
/// <param name="Message">Additional instructions, such as the reason for initialization failure</param>
public sealed record GuidePlayerEvent(GuidePlayerEventKind Kind, string? Message = null);

/// <summary>
/// Play command execution results
/// </summary>
/// <param name="Ok">Success</param>
/// <param name="Reason">Failure reason: noVideo, noNext, noPrev, unsupported, notReady, etc. </param>
public sealed record GuideCommandResult(bool Ok, string? Reason = null)
{
    /// <summary>
    /// Page is not ready yet
    /// </summary>
    public static GuideCommandResult NotReady { get; } = new(false, "notReady");

    /// <summary>
    /// success
    /// </summary>
    public static GuideCommandResult Success { get; } = new(true);
}

/// <summary>
/// The playback status reported by the page (see section 7.1 of the design document)
/// </summary>
public sealed record GuidePlayerState
{
    /// <summary>Page address</summary>
    public string Href { get; init; } = string.Empty;

    /// <summary>Page or video title</summary>
    public string Title { get; init; } = string.Empty;

    /// <summary>Site: bilibili or generic</summary>
    public string Site { get; init; } = "generic";

    /// <summary>Video identification, non-video pages are null</summary>
    public string? VideoKey { get; init; }

    /// <summary>Whether there is a video</summary>
    public bool HasVideo { get; init; }

    /// <summary>Whether to pause </summary>
    public bool Paused { get; init; } = true;

    /// <summary>Current location (seconds) </summary>
    public double CurrentTime { get; init; }

    /// <summary>Duration (seconds), unknown or live broadcast is 0</summary>
    public double Duration { get; init; }

    /// <summary>X speed</summary>
    public double PlaybackRate { get; init; } = 1;

    /// <summary>Volume, 0–1</summary>
    public double Volume { get; init; } = 1;

    /// <summary>Video width (pixels) </summary>
    public double VideoWidth { get; init; }

    /// <summary>Video height (pixels) </summary>
    public double VideoHeight { get; init; }

    /// <summary>Whether it is in immersive mode (full screen or universal focus on station B web page) </summary>
    public bool Immersive { get; init; }

    /// <summary>Current episode number (starting from 1), unknown is 0</summary>
    public int EpisodeIndex { get; init; }

    /// <summary>Total number of episodes, unknown is 0</summary>
    public int EpisodeCount { get; init; }

    /// <summary>Is there a previous episode</summary>
    public bool HasPrevEpisode { get; init; }

    /// <summary>Is there a next episode</summary>
    public bool HasNextEpisode { get; init; }

    /// <summary>Whether the barrage is enabled or not. If the site does not support it, it will be null</summary>
    public bool? Danmaku { get; init; }

    /// <summary>The time when this status was received (<see cref="Environment.TickCount64"/>) </summary>
    public long ReceivedAt { get; init; }
}
