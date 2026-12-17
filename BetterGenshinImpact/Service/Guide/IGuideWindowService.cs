using BetterGenshinImpact.Core.Config;

namespace BetterGenshinImpact.Service.Guide;

/// <summary>
/// Open the source of the small window and decide whether to continue playing or whether to play automatically.
/// </summary>
public enum GuideOpenSource
{
    /// <summary>Users open </summary> through shortcut keys, buttons, and trays
    User,

    /// <summary>Open automatically when entering the game</summary>
    AutoOpen,

    /// <summary>Open </summary> from favorites
    Favorite,

    /// <summary>Open </summary> from viewing history
    History,

    /// <summary>Open </summary> from map point details
    MapPoint,

    /// <summary>Open </summary> from clipboard
    Clipboard,

    /// <summary>Open </summary> from the address box
    Address,
}

/// <summary>
/// Request to open a small window
/// </summary>
/// <param name="Url">The URL to open; if empty, restore the last page or open the homepage</param>
/// <param name="Source">Source</param>
public sealed record GuideOpenRequest(string? Url, GuideOpenSource Source = GuideOpenSource.User);

/// <summary>
/// The only entrance to the floating window: shortcut keys, window bar, tray, map point, clipboard, and settings page are all called here (see section 5.3 of the design document).
/// All methods can be called in any thread, and are internally switched to the interface thread for execution.
/// </summary>
public interface IGuideWindowService
{
    /// <summary>
    /// The current status of the small window, used for interface binding
    /// </summary>
    GuideWindowState State { get; }

    /// <summary>
    /// Small window configuration
    /// </summary>
    GuideWindowConfig Config { get; }

    /// <summary>
    /// Can the current instance use small windows (the first version is only available in the main instance)
    /// </summary>
    bool IsAvailable { get; }

    /// <summary>
    /// Open a small window; it will be displayed when it is opened, and it will be opened when there is a URL in the request.
    /// </summary>
    void Open(GuideOpenRequest? request = null);

    /// <summary>
    /// Show or hide the small window; open it when it is not open
    /// </summary>
    void ToggleVisible();

    /// <summary>
    /// Hide the small window and keep the web page
    /// </summary>
    void Hide();

    /// <summary>
    /// Close the small window and release the web page
    /// </summary>
    void Close();

    /// <summary>
    /// Emergency recovery: display small window, exit interactive and immersive mode, turn off mouse penetration, restore opacity to 100%, move back to visible area
    /// </summary>
    void RestoreEmergency();

    /// <summary>
    /// Play or pause
    /// </summary>
    void TogglePlay();

    /// <summary>
    /// Fast forward (1) or rewind (-1), the step size takes the set value
    /// </summary>
    void SeekBy(int direction);

    /// <summary>
    /// The speed increases (1) or decreases (-1)
    /// </summary>
    void ChangeRate(int direction);

    /// <summary>
    /// Set double speed
    /// </summary>
    void SetRate(double rate);

    /// <summary>
    /// Start pressing and holding temporary acceleration
    /// </summary>
    void BeginBoost();

    /// <summary>
    /// End pressing and holding to temporarily accelerate and return to original speed.
    /// </summary>
    void EndBoost();

    /// <summary>
    /// Volume increases (1) or decreases (-1)
    /// </summary>
    void ChangeVolume(int direction);

    /// <summary>
    /// Mute or unmute
    /// </summary>
    void ToggleMute();

    /// <summary>
    /// Previous episode (-1) or next episode (1)
    /// </summary>
    void SwitchEpisode(int offset);

    /// <summary>
    /// Mouse penetration switch
    /// </summary>
    void ToggleClickThrough();

    /// <summary>
    /// Interactive mode switch
    /// </summary>
    void ToggleInteraction();

    /// <summary>
    /// Enter interactive mode (automatically called when editing address or web page input box gets focus)
    /// </summary>
    void BeginInteraction();

    /// <summary>
    /// End interactive mode and return focus to the game when the previous game is in the foreground.
    /// </summary>
    void EndInteraction();

    /// <summary>
    /// Immersion mode switch
    /// </summary>
    void ToggleImmersive();

    /// <summary>
    /// Subtitle floating window switch
    /// </summary>
    void ToggleSubtitle();

    /// <summary>
    /// Opacity increases (1) or decreases (-1) in steps of 10%
    /// </summary>
    void ChangeOpacity(int direction);

    /// <summary>
    /// Always on top switch
    /// </summary>
    void ToggleTopmost();

    /// <summary>
    /// Barrage switch (site B only)
    /// </summary>
    void ToggleDanmaku();

    /// <summary>
    /// Favorite or unfavorite the current video
    /// </summary>
    void ToggleFavorite();

    /// <summary>
    /// Open link from clipboard
    /// </summary>
    void OpenFromClipboard();

    /// <summary>
    /// Open the content entered in the address box: URL, BV number or search term
    /// </summary>
    void NavigateFromInput(string input);

    /// <summary>
    /// Web page back
    /// </summary>
    void GoBack();

    /// <summary>
    /// Web page refresh
    /// </summary>
    void Reload();

    /// <summary>
    /// Set web page zoom ratio
    /// </summary>
    void SetZoom(double factor);

    /// <summary>
    /// Switch position mode and retain the current position of the small window
    /// </summary>
    void SetPositionMode(GuidePositionMode mode);

    /// <summary>
    /// Dock to a corner of the game screen (Follow mode) or the current monitor (Free mode)
    /// </summary>
    void Dock(GuideAnchor anchor);

    /// <summary>
    /// Move to the upper right corner of the specified monitor and switch to free mode
    /// </summary>
    /// <param name="monitorIndex">Monitor serial number, consistent with the order of System.Windows.Forms.Screen.AllScreens </param>
    void MoveToMonitor(int monitorIndex);

    /// <summary>
    /// The small window reports whether the mouse is hovering over the window (when not penetrated)
    /// </summary>
    void SetPointerOver(bool over);

    /// <summary>
    /// Small windows report whether the visible mouse pointer is over the window (when passthrough, used for smart transparency)
    /// </summary>
    void SetCursorInside(bool inside);

    /// <summary>
    /// The widget reports the end of dragging or zooming to the user and saves the position and size.
    /// </summary>
    void CommitBounds();

    /// <summary>
    /// The small window reports that the window accidentally gained focus (when not in interactive mode), and returns the focus to the game after the mouse is released.
    /// </summary>
    void OnUnexpectedActivation();

    /// <summary>
    /// Start adjusting the position of the subtitle floating window
    /// </summary>
    void BeginSubtitleAdjust();

    /// <summary>
    /// Finish adjusting the subtitle floating window position
    /// </summary>
    void EndSubtitleAdjust();

    /// <summary>
    /// Web page reloads after exception
    /// </summary>
    void ReloadAfterCrash();
}
