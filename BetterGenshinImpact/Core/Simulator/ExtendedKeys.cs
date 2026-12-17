using Vanara.PInvoke;

namespace BetterGenshinImpact.Core.Simulator;

/// <summary>
/// Determine whether the key is an extended key by pressing the behavior of the real keyboard (KEYEVENTF_EXTENDEDKEY of SendInput, bit 24 of lParam of the key message).
/// <para>
/// Not using Fischless's InputBuilder.IsExtendedKey: it counts left Alt and generally Alt / Ctrl as extended keys,
/// Emitted will be recognized as Right Alt / Right Ctrl.
/// </para>
/// Reference:https://learn.microsoft.com/windows/win32/inputdev/about-keyboard-input#extended-key-flag
/// </summary>
public static class ExtendedKeys
{
    public static bool IsExtended(User32.VK key) => key switch
    {
        // Right Ctrl / Alt; left and generic Ctrl / Alt are not extension keys
        User32.VK.VK_RCONTROL or User32.VK.VK_RMENU => true,

        // The editing area and arrow keys on the left side of the small keyboard
        User32.VK.VK_INSERT or User32.VK.VK_DELETE
            or User32.VK.VK_HOME or User32.VK.VK_END
            or User32.VK.VK_PRIOR or User32.VK.VK_NEXT
            or User32.VK.VK_LEFT or User32.VK.VK_UP
            or User32.VK.VK_RIGHT or User32.VK.VK_DOWN => true,

        // Numpad / and NumLock, Break (Ctrl+Pause) and PrintScreen
        User32.VK.VK_DIVIDE or User32.VK.VK_NUMLOCK
            or User32.VK.VK_CANCEL or User32.VK.VK_SNAPSHOT => true,

        // Left and right Win and menu keys
        User32.VK.VK_LWIN or User32.VK.VK_RWIN or User32.VK.VK_APPS => true,

        _ => false,
    };
}
