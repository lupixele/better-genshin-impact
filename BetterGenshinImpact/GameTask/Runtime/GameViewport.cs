using Vanara.PInvoke;

namespace BetterGenshinImpact.GameTask.Runtime;

/// <summary>
/// The area of ​​the game screen on the screen
/// </summary>
/// <param name="ScreenRect">Physical pixel rectangle, the size is consistent with the screenshot frame (i.e. SystemInfo.CaptureAreaRect) </param>
/// <param name="DpiScale">Input coordinate scaling ratio: Win32 scales the display, and the web version is fixed at 1</param>
public readonly record struct GameViewport(RECT ScreenRect, float DpiScale)
{
    public int Width => ScreenRect.Width;

    public int Height => ScreenRect.Height;
}
