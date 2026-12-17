using Vanara.PInvoke;

namespace BetterGenshinImpact.Core.Input;

/// <summary>
/// Keyboard input. When the mouse button VK (VK_LBUTTON, VK_RBUTTON, VK_MBUTTON, VK_XBUTTON1, VK_XBUTTON2) is passed in, the corresponding mouse button is processed.
/// </summary>
public interface IKeyboardInput
{
    IKeyboardInput KeyDown(User32.VK key);

    IKeyboardInput KeyUp(User32.VK key);

    IKeyboardInput KeyPress(User32.VK key);

    IKeyboardInput Sleep(int ms);
}
