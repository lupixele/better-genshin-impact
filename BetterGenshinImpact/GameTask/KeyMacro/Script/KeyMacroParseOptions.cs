using Vanara.PInvoke;

namespace BetterGenshinImpact.GameTask.KeyMacro.Script;

/// <summary>
/// Parsing options. Part of the check relies on macro triggering methods and shortcut keys.
/// </summary>
/// <param name="Mode">Trigger mode, used to check whether waiting </param> is missing in loop mode
/// <param name="HotkeyKey">The keyboard key corresponding to the shortcut key; an error will be reported when it appears in the script to prevent the macro from triggering itself</param>
/// <param name="HotkeyButton">The side mouse button corresponding to the shortcut key; when it appears in the script, an error is reported </param>
public sealed record KeyMacroParseOptions(
    KeyMacroTriggerMode Mode = KeyMacroTriggerMode.Once,
    User32.VK? HotkeyKey = null,
    KeyMacroMouseButton? HotkeyButton = null)
{
    /// <summary>
    /// Default option to not do shortcut key related checks
    /// </summary>
    public static KeyMacroParseOptions Default { get; } = new();
}
