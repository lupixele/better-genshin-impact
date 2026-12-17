namespace BetterGenshinImpact.GameTask.Runtime;

/// <summary>
/// The types of game running environments are divided according to the carrier of the game screen. Determined by the instance type, unchanged within the process
/// </summary>
public enum GameRuntimeKind
{
    /// <summary>
    /// Native Win32 game window: local Genshin Impact, Windows cloud Genshin Impact
    /// </summary>
    Win32Window,

    /// <summary>
    /// The web version of Yuanyuanshen hosted by WebView2
    /// </summary>
    WebPage,
}
