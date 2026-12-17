using System;
using System.Windows;
using Vanara.PInvoke;

namespace BetterGenshinImpact.Core.Mask;

/// <summary>
/// Mask window host: The only one responsible for the creation, display, hiding, top and following of the mask window.
/// Code outside the View layer can only access the mask window through it.
/// </summary>
public interface IMaskWindowHost
{
    /// <summary>
    /// UI thread call. Create a window when calling for the first time, bind the game window and display it
    /// </summary>
    void Attach(nint gameHandle);

    /// <summary>
    /// UI thread call. Hide the window and unbind it, and the window instance remains for reuse
    /// </summary>
    void Detach();

    /// <summary>
    /// UI thread call. Close and release the window (when the program exits)
    /// </summary>
    void Close();

    /// <summary>
    /// Called by any thread, adjustable per frame, returns immediately. After removing duplicates, the host decides to show, hide, and follow.
    /// </summary>
    void ReportGameWindow(GameWindowState state);

    /// <summary>
    /// The state last applied to the window, readable by any thread
    /// </summary>
    MaskWindowState State { get; }

    /// <summary>
    /// Triggered on the UI thread after visibility or position changes, subscribed to attached masks (HtmlMask, etc.)
    /// </summary>
    event EventHandler<MaskWindowState>? StateChanged;
}

/// <summary>
/// The state of the game window. It describes the game window, not the mask window, so the MaskWindow prefix is ​​not added.
/// </summary>
/// <param name="IsCapturing">Is the screenshot maker running</param>
/// <param name="IsActive"> Whether the game window is in the foreground </param>
/// <param name="IsMinimized">Whether the game window is minimized</param>
/// <param name="IsForegroundOwnedByBetterGiOrGame">The foreground window belongs to BetterGI itself or the game process (or there is no foreground window). Judge by process ID</param>
/// <param name="Bounds">Game capture area (physical pixels of the screen), empty means the position will not be updated this time</param>
public readonly record struct GameWindowState(
    bool IsCapturing,
    bool IsActive,
    bool IsMinimized,
    bool IsForegroundOwnedByBetterGiOrGame,
    RECT Bounds);

/// <summary>
/// The status of the mask window
/// </summary>
/// Is <param name="IsVisible"> visible? </param>
/// <param name="Bounds">Window Position (DIP) </param>
public readonly record struct MaskWindowState(bool IsVisible, Rect Bounds);
