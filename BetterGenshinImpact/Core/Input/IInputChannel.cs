using BetterGenshinImpact.Core.Simulator.Extensions;
using Vanara.PInvoke;

namespace BetterGenshinImpact.Core.Input;

/// <summary>
/// Input channel: one output inside the backend (frontend or backend)
/// </summary>
public interface IInputChannel
{
    IKeyboardInput Keyboard { get; }

    IMouseInput Mouse { get; }

    /// <summary>
    /// Simulate game actions, the keys are determined by the user's key configuration
    /// </summary>
    IInputChannel SimulateAction(GIActions action, KeyType type = KeyType.KeyPress);

    /// <summary>
    /// Whether the button is pressed, including mouse button VK_LBUTTON, etc.
    /// </summary>
    bool IsKeyDown(User32.VK key);

    IInputChannel Sleep(int ms);

    /// <summary>
    /// Release the pressed button in this channel
    /// </summary>
    void ReleaseAll();
}
