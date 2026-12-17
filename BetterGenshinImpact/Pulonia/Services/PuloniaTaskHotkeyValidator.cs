using System;
using System.Windows.Input;
using BetterGenshinImpact.Model;
using BetterGenshinImpact.Pulonia.Models;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// The key position rules of hotkey triggers belong to the hotkey entrance side: they are called before the trigger host is registered and before the editor is saved.
/// Moved from <see cref="PuloniaTaskSchedule"/> to make schedule calculation and plan verification independent of WPF input types.
/// </summary>
public static class PuloniaTaskHotkeyValidator
{
    /// <summary>Verify hotkey modes and key value combinations. </summary>
    /// <param name="trigger">Hotkey trigger configuration. </param>
    /// <exception cref="FormatException">The mode is undefined or the key is not supported by the selected mode. </exception>
    public static void Validate(PuloniaTaskTrigger trigger)
    {
        var hotkey = HotKey.FromString(trigger.Hotkey);
        if (!Enum.IsDefined(trigger.HotkeyType) || hotkey.IsEmpty || !Enum.IsDefined(hotkey.Key)
            || !Enum.IsDefined(hotkey.MouseButton)
            || (hotkey.Modifiers & ~(ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift | ModifierKeys.Windows)) != 0)
            throw new FormatException("Please select a valid hotkey type and set the shortcut key.");
        // Both modes follow the boundaries of the existing hotkey system: listening only accepts single keys/side keys, and global registration accepts combination keys/function keys.
        if (trigger.HotkeyType == HotKeyTypeEnum.KeyboardMonitor)
        {
            if (hotkey.Modifiers != ModifierKeys.None
                || hotkey.MouseButton is not (MouseButton.Left or MouseButton.XButton1 or MouseButton.XButton2)
                || hotkey.MouseButton != MouseButton.Left && hotkey.Key != Key.None)
                throw new FormatException("Keyboard and mouse monitoring only supports single keyboard keys or mouse side keys, and does not support key combinations.");
            if (hotkey.MouseButton is MouseButton.XButton1 or MouseButton.XButton2) return;
        }
        else if (hotkey.MouseButton != MouseButton.Left || hotkey.Key == Key.F12
            || hotkey.Modifiers == ModifierKeys.None && hotkey.Key is not (>= Key.F1 and <= Key.F24))
            throw new FormatException("全局热键支持组合键或功能键；普通键需搭配 Ctrl / Alt / Win，F12 为系统保留。");
        if (hotkey.Key is Key.None or Key.System or Key.Clear or Key.OemClear or Key.Apps or Key.ImeProcessed or Key.DeadCharProcessed
                or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
                or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
            throw new FormatException("Please set valid keyboard keys, not just modifier keys.");
    }
}
