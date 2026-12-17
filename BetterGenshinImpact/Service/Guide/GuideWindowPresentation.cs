using System;

namespace BetterGenshinImpact.Service.Guide;

/// <summary>
/// Calculate input required for display rules
/// </summary>
/// <param name="IsOpen">Whether the small window is open</param>
/// <param name="HiddenByUser">Hidden by user</param>
/// <param name="HiddenByTask"> is hidden due to task running </param>
/// <param name="TaskForceShown">The user actively displays </param> while the task is running.
/// <param name="HiddenByGame">Hidden because the game is minimized or switched to the background</param>
/// <param name="Interaction">Interactive Mode</param>
/// <param name="ClickThrough">The user has turned on mouse penetration</param>
/// <param name="PointerOver">Hover the mouse over the small window (when not penetrated) </param>
/// <param name="CursorInside">When the mouse penetrates, the visible mouse pointer is located on the small window </param>
/// <param name="SmartFade">Smart transparency turned on</param>
/// <param name="Opacity">set opacity </param>
/// <param name="SmartFadeOpacity">Opacity after smart transparency fade</param>
public readonly record struct GuidePresentationInput(
    bool IsOpen,
    bool HiddenByUser,
    bool HiddenByTask,
    bool TaskForceShown,
    bool HiddenByGame,
    bool Interaction,
    bool ClickThrough,
    bool PointerOver,
    bool CursorInside,
    bool SmartFade,
    double Opacity,
    double SmartFadeOpacity);

/// <summary>
/// Show the results of rule calculations
/// </summary>
/// <param name="Visible"> Whether to display </param>
/// <param name="ClickThrough"> Whether the mouse penetrates </param>
/// <param name="Activatable">Whether focus is allowed</param>
/// <param name="Opacity">Opacity</param>
/// <param name="BarAllowed">Whether the window bar is allowed to be displayed</param>
public readonly record struct GuidePresentation(bool Visible, bool ClickThrough, bool Activatable, double Opacity, bool BarAllowed);

/// <summary>
/// Small window display rules: judge from top to bottom, hit one and use that result (see section 6.2 of the design document). Pure function, does not access any state
/// </summary>
public static class GuideWindowPresentation
{
    /// <summary>
    /// Minimum opacity to prevent windows from being almost invisible but still blocking clicks
    /// </summary>
    public const double MinOpacity = 0.2;

    /// <summary>
    /// Calculate final display status according to priority
    /// </summary>
    public static GuidePresentation Compute(in GuidePresentationInput input)
    {
        var opacity = Math.Clamp(input.Opacity, MinOpacity, 1);

        // 1. Not opened, or hidden by user, task or game state
        if (!input.IsOpen || input.HiddenByUser || input.HiddenByTask && !input.TaskForceShown || input.HiddenByGame)
        {
            return new GuidePresentation(false, true, false, opacity, false);
        }

        // 2. Interactive mode: You can use the keyboard and mouse to fully operate the web page
        if (input.Interaction)
        {
            return new GuidePresentation(true, false, true, 1, true);
        }

        // 3. Temporarily displayed by the user while the task is running: forced penetration to avoid blocking the click of the task
        if (input.HiddenByTask && input.TaskForceShown)
        {
            return new GuidePresentation(true, true, false, opacity, false);
        }

        // 4. Mouse penetration: Intelligent transparency is turned on and the visible mouse fades when passing by, revealing the game screen below.
        if (input.ClickThrough)
        {
            var fade = Math.Clamp(input.SmartFadeOpacity, 0.1, 0.8);
            return new GuidePresentation(true, true, false,
                input.SmartFade && input.CursorInside ? Math.Min(opacity, fade) : opacity, false);
        }

        // 5. Hover: Show window bar, opacity 100%
        if (input.PointerOver)
        {
            return new GuidePresentation(true, false, false, 1, true);
        }

        // 6. Other: Use set opacity
        return new GuidePresentation(true, false, false, opacity, false);
    }
}
