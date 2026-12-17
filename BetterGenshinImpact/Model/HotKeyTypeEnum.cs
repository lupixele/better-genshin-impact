using System;

using BetterGenshinImpact.Service.I18n;

namespace BetterGenshinImpact.Model;

public enum HotKeyTypeEnum
{
    GlobalRegister, // Global Hotkey
    KeyboardMonitor, // Keyboard monitoring
}

public static class HotKeyTypeEnumExtension
{
    public static string ToChineseName(this HotKeyTypeEnum type)
    {
        return type switch
        {
            HotKeyTypeEnum.GlobalRegister => "Global Hotkey",
            HotKeyTypeEnum.KeyboardMonitor => "Keyboard/Mouse Listener",
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
        };
    }

    public static string ToLocalizedName(this HotKeyTypeEnum type)
    {
        return type switch
        {
            HotKeyTypeEnum.GlobalRegister => I18nService.Instance.Translate("Global Hotkey"),
            HotKeyTypeEnum.KeyboardMonitor => I18nService.Instance.Translate("Keyboard/Mouse Listener"),
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
        };
    }
}
