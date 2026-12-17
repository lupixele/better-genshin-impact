using BetterGenshinImpact.Model;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.GameTask.KeyMacro;

/// <summary>
/// How to trigger key macro
/// </summary>
public enum KeyMacroTriggerMode
{
    /// <summary>
    /// Single: Click once to execute once, press again during execution to ignore
    /// </summary>
    Once,

    /// <summary>
    /// Press and hold loop: Repeat when pressed, terminate immediately when released
    /// </summary>
    Hold,

    /// <summary>
    /// Switch cycle: press once to start the cycle, press again to terminate immediately
    /// </summary>
    Toggle
}

/// <summary>
/// A key macro. Corresponds to a txt file under User/BgiMacro, and the file name is the name.
/// Created and modified by <see cref="BetterGenshinImpact.Service.KeyMacro.KeyMacroStore"/> on the UI thread
/// </summary>
public partial class KeyMacroDefinition : ObservableObject
{
    /// <summary>
    /// Macro name, which is the file name without extension. It can only be modified through KeyMacroStore.TryRename to ensure that the file is renamed synchronously.
    /// </summary>
    [ObservableProperty]
    private string _name = string.Empty;

    /// <summary>
    /// Whether to enable it; no shortcut keys will be registered when disabled
    /// </summary>
    [ObservableProperty]
    private bool _enabled = true;

    /// <summary>
    /// Shortcut key string, the format is the same as the hotkey in HotKeyConfig (such as F6, Ctrl + D1, XButton1), the empty string means not set
    /// </summary>
    [ObservableProperty]
    private string _hotkey = string.Empty;

    /// <summary>
    /// Shortcut key type. You can only use keyboard and mouse to monitor while holding down the loop.
    /// </summary>
    [ObservableProperty]
    private HotKeyTypeEnum _hotkeyType = HotKeyTypeEnum.KeyboardMonitor;

    /// <summary>
    /// Trigger mode
    /// </summary>
    [ObservableProperty]
    private KeyMacroTriggerMode _triggerMode = KeyMacroTriggerMode.Once;

    /// <summary>
    /// Macro script (without the settings line at the beginning of the file)
    /// </summary>
    [ObservableProperty]
    private string _script = string.Empty;

    /// <summary>
    /// Full path to macro file
    /// </summary>
    public string FilePath { get; set; } = string.Empty;

    /// <summary>
    /// Actual effective shortcut key type: press and hold the cycle to release the event, fixed use of keyboard and mouse monitoring
    /// </summary>
    public HotKeyTypeEnum EffectiveHotkeyType => TriggerMode == KeyMacroTriggerMode.Hold ? HotKeyTypeEnum.KeyboardMonitor : HotkeyType;
}
