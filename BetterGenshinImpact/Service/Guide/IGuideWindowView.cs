using System;
using Vanara.PInvoke;

namespace BetterGenshinImpact.Service.Guide;

/// <summary>
/// The abstraction of a small window is implemented by GuideWindow in the View layer. The service layer only controls windows through it and does not reference WPF window types.
/// All members are only called in the interface thread; coordinates and sizes are physical pixels
/// </summary>
public interface IGuideWindowView
{
    /// <summary>
    /// Web player in window
    /// </summary>
    IGuidePlayer Player { get; }

    /// <summary>
    /// Window handle, when called it will ensure that the handle has been created
    /// </summary>
    nint Handle { get; }

    /// <summary>
    /// Whether the window is currently displayed
    /// </summary>
    bool IsShown { get; }

    /// <summary>
    /// Display the window without activating or grabbing focus.
    /// </summary>
    void ShowWithoutActivation();

    /// <summary>
    /// Hide the window and keep the web page
    /// </summary>
    void HideWindow();

    /// <summary>
    /// Close the window and release the web page
    /// </summary>
    void CloseWindow();

    /// <summary>
    /// Set window position and size (physical pixels), do not activate the window
    /// </summary>
    void SetBounds(RECT bounds);

    /// <summary>
    /// Read window position and size (physical pixels)
    /// </summary>
    bool TryGetBounds(out RECT bounds);

    /// <summary>
    /// Move it back to the top without activating the window.
    /// </summary>
    void BringToTopmost();

    /// <summary>
    /// Activates the window to receive keyboard input, only called in interactive mode
    /// </summary>
    void ActivateForInput();

    /// <summary>
    /// The window has been closed (either by the user or by the program)
    /// </summary>
    event EventHandler? Closed;
}

/// <summary>
/// The abstraction of the subtitle floating window is implemented by GuideSubtitleWindow in the View layer. All members are only called in the interface thread
/// </summary>
public interface IGuideSubtitleView
{
    /// <summary>
    /// Whether the window is currently displayed
    /// </summary>
    bool IsShown { get; }

    /// <summary>
    /// Show window, inactive
    /// </summary>
    void ShowWithoutActivation();

    /// <summary>
    /// Hide window
    /// </summary>
    void HideWindow();

    /// <summary>
    /// close window
    /// </summary>
    void CloseWindow();

    /// <summary>
    /// Update positioning reference area (physical pixels): game screen, main monitor workspace when there is no game window. The floating window is placed in it according to the proportion in the configuration
    /// </summary>
    void UpdateAnchor(RECT anchor);

    /// <summary>
    /// Move it back to the top without activating the window.
    /// </summary>
    void BringToTopmost();
}
