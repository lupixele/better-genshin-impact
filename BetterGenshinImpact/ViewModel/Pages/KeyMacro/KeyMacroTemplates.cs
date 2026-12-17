using BetterGenshinImpact.GameTask.KeyMacro;
using System.Collections.Generic;

namespace BetterGenshinImpact.ViewModel.Pages.KeyMacro;

/// <summary>
/// Create a new macro template
/// </summary>
/// <param name="Key">Template identifier, as command parameter </param>
/// <param name="Title">Menu display name</param>
/// <param name="Name">Default name for new macro</param>
/// <param name="Mode">Trigger method</param>
/// <param name="Script">Script</param>
public sealed record KeyMacroTemplate(string Key, string Title, string Name, KeyMacroTriggerMode Mode, string Script);

/// <summary>
/// Built-in templates. Written in code, no new resource files are added
/// </summary>
public static class KeyMacroTemplates
{
    /// <summary>
    /// All templates, arranged in menu order
    /// </summary>
    public static IReadOnlyList<KeyMacroTemplate> All { get; } =
    [
        new("blank", "blank macro", "Create new macro", KeyMacroTriggerMode.Once, ""),
        new("click", "Connect left click (switch cycle)", "Connect left click", KeyMacroTriggerMode.Toggle,
            "// 按一下开始连点，再按一下停止\r\nclick(left)\r\nwait(0.05)"),
        new("hold", "Press and hold a key for 1 second (single)", "Press and hold E", KeyMacroTriggerMode.Once,
            "keydown(e)\r\nwait(1)\r\nkeyup(e)"),
        new("charge-jump", "Heavy hit followed by jump (hold to cycle)", "Jump with a heavy hit", KeyMacroTriggerMode.Hold,
            "// 按住时循环：重击后跳跃取消后摇\r\nmousedown(left)\r\nwait(0.35)\r\nmouseup(left)\r\nkeypress(space)  // 跳跃取消\r\nwait(0.4)")
    ];
}
