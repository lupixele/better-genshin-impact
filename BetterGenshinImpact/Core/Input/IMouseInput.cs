namespace BetterGenshinImpact.Core.Input;

/// <summary>
/// Mouse input. The method name is consistent with Fischless.WindowsInput.IMouseSimulator
/// </summary>
public interface IMouseInput
{
    /// <summary>
    /// Relative movement (perspective control)
    /// </summary>
    IMouseInput MoveMouseBy(int dx, int dy);

    /// <summary>
    /// Absolute positioning. Same as Fischless: absolute coordinates of the desktop, normalized to 0~65535 by the main screen.
    /// Whether it is 1080P coordinates is converted by the caller (Region system), and the input layer does not sense the game resolution.
    /// </summary>
    IMouseInput MoveMouseTo(double absX, double absY);

    IMouseInput LeftButtonDown();

    IMouseInput LeftButtonUp();

    IMouseInput LeftButtonClick();

    IMouseInput RightButtonDown();

    IMouseInput RightButtonUp();

    IMouseInput RightButtonClick();

    IMouseInput MiddleButtonDown();

    IMouseInput MiddleButtonUp();

    IMouseInput MiddleButtonClick();

    /// <param name="buttonId">1 = Side key 1 (XBUTTON1), 2 = Side key 2 (XBUTTON2) </param>
    IMouseInput XButtonDown(int buttonId);

    /// <param name="buttonId">1 = Side key 1 (XBUTTON1), 2 = Side key 2 (XBUTTON2) </param>
    IMouseInput XButtonUp(int buttonId);

    /// <param name="buttonId">1 = Side key 1 (XBUTTON1), 2 = Side key 2 (XBUTTON2) </param>
    IMouseInput XButtonClick(int buttonId);

    IMouseInput VerticalScroll(int scrollAmountInClicks);

    IMouseInput Sleep(int ms);
}
