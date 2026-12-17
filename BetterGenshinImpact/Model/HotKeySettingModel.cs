using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.AutoFight;
using BetterGenshinImpact.Service.I18n;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Fischless.HotkeyCapture;
using System;
using System.ComponentModel;
using System.Collections.ObjectModel;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Windows.Forms;
using System.Windows.Input;
using Vanara.PInvoke;

namespace BetterGenshinImpact.Model;

/// <summary>
/// Display the shortcut key configuration object on the page
/// </summary>
public partial class HotKeySettingModel : ObservableObject
{
    /// <summary>Registration ownership shared by all portals to prevent global hotkeys and keyboard and mouse listeners from being executed repeatedly after binding the same key. </summary>
    private static readonly HashSet<HotKeySettingModel> _registeredHotkeys = [];
    /// <summary>Shared registry synchronization lock; registration and deregistration must still be called by the UI thread to which the hotkey belongs. </summary>
    private static readonly object _registrationLock = new();
    /// <summary>Whether to prohibit the system from repeatedly sending global hotkey messages when the hotkey is held down. The original functional behavior will be retained by default. </summary>
    public bool SuppressRepeat { get; set; }
    /// <summary>The reason for the latest registration failure, the caller can show the conflict without swallowing the error. </summary>
    public string? RegistrationError { get; private set; }
    [ObservableProperty] private HotKey _hotKey;

    /// <summary>
    /// Keyboard and mouse monitoring, global hotkeys
    /// </summary>
    [ObservableProperty] private HotKeyTypeEnum _hotKeyType;

    [ObservableProperty] private string _hotKeyTypeName;

    public string LocalizedHotKeyTypeName => HotKeyType.ToLocalizedName();

    [ObservableProperty]
    private ObservableCollection<HotKeySettingModel> _children = [];

    public string FunctionName { get; set; }

    public string LocalizedFunctionName => I18nService.Instance.Translate(FunctionName);

    /// <summary>
    /// Whether the group is expanded or not. It is expanded by default. Two-way binding to the tree node, the group containing the displayed items will be expanded when filtering
    /// </summary>
    [ObservableProperty]
    private bool _isExpanded = true;

    /// <summary>
    /// Whether to display on the shortcut page under the current filtering conditions is set by the shortcut page ViewModel according to the filter keyword.
    /// It only affects the row display on the shortcut page, not registration, nor other pages that share these objects.
    /// </summary>
    [ObservableProperty]
    private bool _isFilterVisible = true;

    /// <summary>
    /// The interface displays folders instead of shortcut keys
    /// </summary>
    [ObservableProperty]
    private bool _isDirectory;

    public string ConfigPropertyName { get; set; }

    public Action<object?, KeyPressedEventArgs>? OnKeyPressAction { get; set; }
    public Action<object?, KeyPressedEventArgs>? OnKeyDownAction { get; set; }
    public Action<object?, KeyPressedEventArgs>? OnKeyUpAction { get; set; }

    public bool IsHold { get; set; }

    [ObservableProperty] private bool _switchHotkeyTypeEnabled;

    /// <summary>
    /// Global hotkey configuration
    /// </summary>
    public HotkeyHook? GlobalRegisterHook { get; set; }

    /// <summary>
    /// Keyboard monitoring configuration
    /// </summary>
    public KeyboardHook? KeyboardMonitorHook { get; set; }

    /// <summary>
    /// Mouse listening configuration
    /// </summary>
    public MouseHook? MouseMonitorHook { get; set; }

    public HotKeySettingModel(string functionName)
    {
        FunctionName = functionName;
        IsDirectory = true;
        PropertyChangedEventManager.AddHandler(I18nService.Instance, OnI18nPropertyChanged, nameof(I18nService.Revision));
    }

    public HotKeySettingModel(string functionName, string configPropertyName, string hotkey, string hotKeyTypeCode, Action<object?, KeyPressedEventArgs>? onKeyPressAction, bool isHold = false)
    {
        FunctionName = functionName;
        ConfigPropertyName = configPropertyName;
        HotKey = HotKey.FromString(hotkey);
        HotKeyType = (HotKeyTypeEnum)Enum.Parse(typeof(HotKeyTypeEnum), hotKeyTypeCode);
        HotKeyTypeName = HotKeyType.ToChineseName();
        OnKeyPressAction = onKeyPressAction;
        IsHold = isHold;
        SwitchHotkeyTypeEnabled = !isHold;
        PropertyChangedEventManager.AddHandler(I18nService.Instance, OnI18nPropertyChanged, nameof(I18nService.Revision));
    }

    /// <summary>Use the software’s unified registration portal to check for cross-type conflicts and retain ownership of the actual hook. </summary>
    public void RegisterHotKey()
    {
        RegistrationError = null;
        if (HotKey.IsEmpty)
        {
            return;
        }

        try
        {
            UnRegisterHotKey();
            lock (_registrationLock)
            {
                if (_registeredHotkeys.Any(model => AreConflicting(model.HotKey, model.HotKeyType, HotKey, HotKeyType)))
                    throw new InvalidOperationException("This shortcut is already used by another function, task scheduler, or key macro.");
                if (HotKeyType == HotKeyTypeEnum.GlobalRegister)
                {
                    Hotkey hotkey = new(HotKey.ToString());
                    GlobalRegisterHook?.Dispose();
                    GlobalRegisterHook = new HotkeyHook();
                    if (OnKeyPressAction != null)
                    {
                        GlobalRegisterHook.KeyPressed -= OnKeyPressed;
                        GlobalRegisterHook.KeyPressed += OnKeyPressed;
                    }
                    GlobalRegisterHook.RegisterHotKey(SuppressRepeat
                        ? hotkey.ModifierKey | User32.HotKeyModifiers.MOD_NOREPEAT : hotkey.ModifierKey, hotkey.Key);
                }
                else
                {
                    MouseMonitorHook?.Dispose();
                    KeyboardMonitorHook?.Dispose();
                    if (HotKey.MouseButton is MouseButton.XButton1 or MouseButton.XButton2)
                    {
                        MouseMonitorHook = new MouseHook
                        {
                            IsHold = IsHold,
                            ConfigPropertyName = ConfigPropertyName
                        };

                        if (OnKeyPressAction != null)
                        {
                            MouseMonitorHook.MousePressed -= OnKeyPressed;
                            MouseMonitorHook.MousePressed += OnKeyPressed;
                        }
                        if (OnKeyDownAction != null)
                        {
                            MouseMonitorHook.MouseDownEvent -= OnKeyDown;
                            MouseMonitorHook.MouseDownEvent += OnKeyDown;
                        }
                        if (OnKeyUpAction != null)
                        {
                            MouseMonitorHook.MouseUpEvent -= OnKeyUp;
                            MouseMonitorHook.MouseUpEvent += OnKeyUp;
                        }
                        MouseMonitorHook.RegisterHotKey((MouseButtons)Enum.Parse(typeof(MouseButtons), HotKey.MouseButton.ToString()));
                    }
                    else
                    {
                        // If it is a key combination, it is not supported
                        if (HotKey.Modifiers != ModifierKeys.None)
                        {
                            HotKey = HotKey.None;
                            return;
                        }
                        KeyboardMonitorHook = new KeyboardHook
                        {
                            IsHold = IsHold,
                            ConfigPropertyName = ConfigPropertyName
                        };
                        if (OnKeyPressAction != null)
                        {
                            KeyboardMonitorHook.KeyPressedEvent -= OnKeyPressed;
                            KeyboardMonitorHook.KeyPressedEvent += OnKeyPressed;
                        }
                        if (OnKeyDownAction != null)
                        {
                            KeyboardMonitorHook.KeyDownEvent -= OnKeyDown;
                            KeyboardMonitorHook.KeyDownEvent += OnKeyDown;
                        }
                        if (OnKeyUpAction != null)
                        {
                            KeyboardMonitorHook.KeyUpEvent -= OnKeyUp;
                            KeyboardMonitorHook.KeyUpEvent += OnKeyUp;
                        }

                        KeyboardMonitorHook.RegisterHotKey((Keys)KeyInterop.VirtualKeyFromKey(HotKey.Key));
                    }
                }
                _registeredHotkeys.Add(this);
            }
        }
        catch (Exception e)
        {
            Debug.WriteLine(e);
            // Failed candidate hooks cannot remain in the listen list, nor can they unregister other functions that already occupy the same key.
            UnRegisterHotKey();
            RegistrationError = e.Message;
            HotKey = HotKey.None;
        }
    }

    /// <summary>Conflict according to actual monitoring rules; single-key monitoring does not check modifier keys, so it also conflicts with global key combinations with the same primary key. </summary>
    public static bool AreConflicting(HotKey first, HotKeyTypeEnum firstType, HotKey second, HotKeyTypeEnum secondType)
    {
        if (first.IsEmpty || second.IsEmpty) return false;
        if (first.MouseButton != MouseButton.Left || second.MouseButton != MouseButton.Left)
            return first.MouseButton == second.MouseButton;
        return first.Key == second.Key && (first.Modifiers == second.Modifiers
            || firstType == HotKeyTypeEnum.KeyboardMonitor || secondType == HotKeyTypeEnum.KeyboardMonitor);
    }

    /// <summary>
    /// Press the shortcut key to configure pre-checking for conflicts. Application hotkeys are registered only when they are constructed from the shortcut page ViewModel.
    /// Dynamically registered hotkeys (task schedules, key macros) may be registered before it. According to the shared registry first-come-first-served basis, application hotkey registration will fail, so check in advance according to configuration.
    /// </summary>
    /// <param name="hotKey">Shortcut keys to be registered</param>
    /// <param name="hotKeyType">Shortcut key types to be registered</param>
    /// <param name="config">App shortcut key configuration</param>
    /// Returns true</returns> when <returns> conflicts with any application shortcut key
    public static bool ConflictsWithHotKeyConfig(HotKey hotKey, HotKeyTypeEnum hotKeyType, HotKeyConfig config)
    {
        var configType = config.GetType();
        foreach (var property in configType.GetProperties().Where(property => property.PropertyType == typeof(string)
                     && property.Name.EndsWith("Hotkey", StringComparison.Ordinal)))
        {
            if (!Enum.TryParse<HotKeyTypeEnum>(configType.GetProperty(property.Name + "Type")?.GetValue(config) as string, out var type))
                continue;
            try
            {
                if (AreConflicting(hotKey, hotKeyType, HotKey.FromString(property.GetValue(config) as string ?? ""), type))
                    return true;
            }
            catch (ArgumentException)
            {
                // The illegal key value in the original setting is not a registrable hotkey and does not block other valid configurations.
            }
        }

        return false;
    }

    private void OnKeyPressed(object? sender, KeyPressedEventArgs e)
    {
        if (ShouldBlockGlobalRegister())
        {
            return;
        }

        OnKeyPressAction?.Invoke(sender, e);
    }

    private void OnKeyDown(object? sender, KeyPressedEventArgs e)
    {
        if (ShouldBlockGlobalRegister())
        {
            return;
        }

        OnKeyDownAction?.Invoke(sender, e);
    }

    private void OnKeyUp(object? sender, KeyPressedEventArgs e)
    {
        if (ShouldBlockGlobalRegister())
        {
            ResetBlockedKeyUpState();
            return;
        }

        OnKeyUpAction?.Invoke(sender, e);
    }

    private bool ShouldBlockGlobalRegister()
    {
        return HotKeyType == HotKeyTypeEnum.GlobalRegister && ChatUiHotkeyGuard.ShouldBlockHotkey(ConfigPropertyName);
    }

    private void ResetBlockedKeyUpState()
    {
        if (string.Equals(ConfigPropertyName, nameof(HotKeyConfig.OneKeyFightHotkey), StringComparison.Ordinal))
        {
            OneKeyFightTask.Instance.KeyUp();
        }
    }

    /// <summary>Release the registration owned by this model, and repeated logout will not affect the shortcut keys of other entrances. </summary>
    public void UnRegisterHotKey()
    {
        lock (_registrationLock) _registeredHotkeys.Remove(this);
        // Remove the ownership reference first, and then release various hooks; even if the NativeWindow cleanup fails, the monitoring will continue to be cleaned up.
        var global = GlobalRegisterHook;
        var mouse = MouseMonitorHook;
        var keyboard = KeyboardMonitorHook;
        GlobalRegisterHook = null;
        MouseMonitorHook = null;
        KeyboardMonitorHook = null;
        try { global?.Dispose(); }
        finally
        {
            try { mouse?.Dispose(); }
            finally { keyboard?.Dispose(); }
        }
    }

    [RelayCommand]
    public void OnSwitchHotKeyType()
    {
        HotKeyType = HotKeyType == HotKeyTypeEnum.GlobalRegister ? HotKeyTypeEnum.KeyboardMonitor : HotKeyTypeEnum.GlobalRegister;
        HotKeyTypeName = HotKeyType.ToChineseName();
        OnPropertyChanged(nameof(LocalizedHotKeyTypeName));
    }

    private void OnI18nPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(I18nService.Revision))
        {
            return;
        }

        OnPropertyChanged(nameof(LocalizedFunctionName));
        OnPropertyChanged(nameof(LocalizedHotKeyTypeName));
    }
}
