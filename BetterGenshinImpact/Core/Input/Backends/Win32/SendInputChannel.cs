using BetterGenshinImpact.Core.Simulator;
using Fischless.WindowsInput;
using Vanara.PInvoke;

namespace BetterGenshinImpact.Core.Input.Backends.Win32;

/// <summary>
/// Front channel: wrapper Simulation.SendInput(Fischless.WindowsInput)
/// </summary>
internal sealed class SendInputChannel : InputChannelBase
{
    private static InputSimulator Input => Simulation.SendInput;

    // The extended flags are judged according to the real keyboard (see ExtendedKeys): left Alt, etc. are not included to avoid being recognized as right Alt; arrow keys, etc. are included, to avoid being recognized as small keyboard keys.
    // Fischless's automatic judgment is not used, it counts left Alt and generally Alt / Ctrl as extended keys.
    protected override void OnKeyDown(User32.VK key) => Input.Keyboard.KeyDown(ExtendedKeys.IsExtended(key), key);

    protected override void OnKeyUp(User32.VK key) => Input.Keyboard.KeyUp(ExtendedKeys.IsExtended(key), key);

    protected override void OnKeyPress(User32.VK key) => Input.Keyboard.KeyPress(ExtendedKeys.IsExtended(key), key);

    protected override void OnMouseButton(InputMouseButton button, bool down)
    {
        var mouse = Input.Mouse;
        switch (button)
        {
            case InputMouseButton.Left:
                _ = down ? mouse.LeftButtonDown() : mouse.LeftButtonUp();
                break;
            case InputMouseButton.Right:
                _ = down ? mouse.RightButtonDown() : mouse.RightButtonUp();
                break;
            case InputMouseButton.Middle:
                _ = down ? mouse.MiddleButtonDown() : mouse.MiddleButtonUp();
                break;
            case InputMouseButton.X1:
                _ = down ? mouse.XButtonDown(0x0001) : mouse.XButtonUp(0x0001);
                break;
            case InputMouseButton.X2:
                _ = down ? mouse.XButtonDown(0x0002) : mouse.XButtonUp(0x0002);
                break;
        }
    }

    protected override void OnMouseClick(InputMouseButton button)
    {
        var mouse = Input.Mouse;
        switch (button)
        {
            case InputMouseButton.Left:
                mouse.LeftButtonClick();
                break;
            case InputMouseButton.Right:
                mouse.RightButtonClick();
                break;
            case InputMouseButton.Middle:
                mouse.MiddleButtonClick();
                break;
            case InputMouseButton.X1:
                mouse.XButtonClick(0x0001);
                break;
            case InputMouseButton.X2:
                mouse.XButtonClick(0x0002);
                break;
        }
    }

    protected override void OnMoveBy(int dx, int dy) => Input.Mouse.MoveMouseBy(dx, dy);

    protected override void OnMoveTo(double absX, double absY) => Input.Mouse.MoveMouseTo(absX, absY);

    protected override void OnScroll(int clicks) => Input.Mouse.VerticalScroll(clicks);

    /// <summary>
    /// Consistent with the original Simulation.IsKeyDown, query the actual key status of the system
    /// </summary>
    public override bool IsKeyDown(User32.VK key) => Simulation.IsKeyDown(key);

    /// <summary>
    /// Press the record to lift, and then use Simulation.ReleaseAllKey to find out (consistent with the original Simulation.ReleaseAllKey behavior)
    /// </summary>
    public override void ReleaseAll()
    {
        base.ReleaseAll();
        Simulation.ReleaseAllKey();
    }
}
