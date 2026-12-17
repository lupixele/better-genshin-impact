using BetterGenshinImpact.Model;
using CommunityToolkit.Mvvm.ComponentModel;
using System;

namespace BetterGenshinImpact.Core.Config;

/// <summary>
///     The format must be Shortcut Key and Shortcut Key Type
/// </summary>
[Serializable]
public partial class HotKeyConfig : ObservableObject
{
    [ObservableProperty]
    private string _autoTrackHotkey = "";

    [ObservableProperty]
    private string _autoTrackHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();

    [ObservableProperty]
    private string _autoDomainHotkey = "";

    [ObservableProperty]
    private string _autoDomainHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();

    [ObservableProperty]
    private string _autoFightHotkey = "";

    [ObservableProperty]
    private string _autoFightHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();

    [ObservableProperty]
    private string _autoFishingEnabledHotkey = "";

    [ObservableProperty]
    private string _autoFishingEnabledHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();

    [ObservableProperty]
    private string _autoGeniusInvokationHotkey = "";

    [ObservableProperty]
    private string _autoGeniusInvokationHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();

    [ObservableProperty]
    private string _autoPickEnabledHotkey = "";

    [ObservableProperty]
    private string _autoPickEnabledHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();

    [ObservableProperty]
    private string _autoSkipEnabledHotkey = "";

    [ObservableProperty]
    private string _autoSkipEnabledHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();

    [ObservableProperty]
    private string _autoSkipHangoutEnabledHotkey = "";

    [ObservableProperty]
    private string _autoSkipHangoutEnabledHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();

    [ObservableProperty]
    private string _autoWoodHotkey = "";

    [ObservableProperty]
    private string _autoWoodHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();

    [ObservableProperty]
    private string _bgiEnabledHotkey = "F11";

    [ObservableProperty]
    private string _bgiEnabledHotkeyType = HotKeyTypeEnum.GlobalRegister.ToString();

    [ObservableProperty]
    private string _enhanceArtifactHotkey = "";

    [ObservableProperty]
    private string _enhanceArtifactHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();

    [ObservableProperty]
    private string _quickBuyHotkey = "";

    [ObservableProperty]
    private string _quickBuyHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();

    [ObservableProperty]
    private string _oneKeyClaimRewardHotkey = "";

    [ObservableProperty]
    private string _oneKeyClaimRewardHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();

    [ObservableProperty]
    private string _quickSereniteaPotHotkey = "";

    [ObservableProperty]
    private string _quickSereniteaPotHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();

    [ObservableProperty]
    private string _quickTeleportEnabledHotkey = "";

    [ObservableProperty]
    private string _quickTeleportEnabledHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();

    // Quick transfer trigger
    [ObservableProperty]
    private string _quickTeleportTickHotkey = "";

    [ObservableProperty]
    private string _quickTeleportTickHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();
    
    // Skill CD prompt switch
    [ObservableProperty]
    private string _skillCdEnabledHotkey = "";

    [ObservableProperty]
    private string _skillCdEnabledHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();

    // screenshot
    [ObservableProperty]
    private string _takeScreenshotHotkey = "";

    [ObservableProperty]
    private string _takeScreenshotHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();

    // Recognition Template Assets
    [ObservableProperty]
    private string _recognitionTemplateEditorHotkey = "";

    [ObservableProperty]
    private string _recognitionTemplateEditorHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();

    [ObservableProperty]
    private string _turnAroundHotkey = "";

    [ObservableProperty]
    private string _turnAroundHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();

    // Click the confirm button
    [ObservableProperty]
    private string _clickGenshinConfirmButtonHotkey = "";

    [ObservableProperty]
    private string _clickGenshinConfirmButtonHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();

    // Click the cancel button
    [ObservableProperty]
    private string _clickGenshinCancelButtonHotkey = "";

    [ObservableProperty]
    private string _clickGenshinCancelButtonHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();

    // One-click combat macro
    [ObservableProperty]
    private string _oneKeyFightHotkey = "";

    [ObservableProperty]
    private string _oneKeyFightHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();

    // Map route recording start/stop
    [ObservableProperty]
    private string _mapPosRecordHotkey = "";

    [ObservableProperty]
    private string _mapPosRecordHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();

    // Activity audio game start/stop
    [ObservableProperty]
    private string _autoMusicGameHotkey = "";

    [ObservableProperty]
    private string _autoMusicGameHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();
    
    // Activity audio game start/stop
    [ObservableProperty]
    private string _autoFishingGameHotkey = "";

    [ObservableProperty]
    private string _autoFishingGameHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();

    // Automatic cooking start/stop
    [ObservableProperty]
    private string _autoCookGameHotkey = "";

    [ObservableProperty]
    private string _autoCookGameHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();

    // Automatic pathfinding
    [ObservableProperty]
    private string _autoTrackPathHotkey = "";

    [ObservableProperty]
    private string _autoTrackPathHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();

    // Test
    [ObservableProperty]
    private string _test1Hotkey = "";

    [ObservableProperty]
    private string _test1HotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();

    // Test 2
    [ObservableProperty]
    private string _test2Hotkey = "";

    [ObservableProperty]
    private string _test2HotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();

    // Path recording starts
    [ObservableProperty]
    private string _recBigMapPosHotkey = "";

    [ObservableProperty]
    private string _recBigMapPosHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();

    // Path recording starts
    [ObservableProperty]
    private string _pathRecorderHotkey = "";

    [ObservableProperty]
    private string _pathRecorderHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();

    // Add path recording points
    [ObservableProperty]
    private string _addWaypointHotkey = "";

    [ObservableProperty]
    private string _addWaypointHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();

    // path execution
    [ObservableProperty]
    private string _executePathHotkey = "";

    [ObservableProperty]
    private string _executePathHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();

    // Log and status window display
    [ObservableProperty]
    private string _logBoxDisplayHotkey = "";

    [ObservableProperty]
    private string _logBoxDisplayHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();

    // Mask indicator bar display
    [ObservableProperty]
    private string _overlayMetricsDisplayHotkey = "";

    [ObservableProperty]
    private string _overlayMetricsDisplayHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();

    // Keyboard and mouse recording/stop
    [ObservableProperty]
    private string _keyMouseMacroRecordHotkey = "";

    [ObservableProperty]
    private string _keyMouseMacroRecordHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();
    // pause
    [ObservableProperty]
    private string _suspendHotkey = "";

    [ObservableProperty]
    private string _suspendHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();
    // Stop any independent task
    [ObservableProperty]
    private string _cancelTaskHotkey = "";

    [ObservableProperty]
    private string _cancelTaskHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();
    
    // Stop any independent task
    [ObservableProperty]
    private string _onedragonHotkey = "";

    [ObservableProperty]
    private string _onedragonHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();

    // Toggle Map Overlay
    [ObservableProperty]
    private string _mapMaskEnabledHotkey = "";

    [ObservableProperty]
    private string _mapMaskEnabledHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();

    // ===== Suspended small window (four common operations are bound to the direction keys by default, and the rest are not bound by default) =====

    // Show/hide small window
    [ObservableProperty]
    private string _guideToggleHotkey = "Down";

    [ObservableProperty]
    private string _guideToggleHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();

    // Play/Pause
    [ObservableProperty]
    private string _guidePlayPauseHotkey = "Up";

    [ObservableProperty]
    private string _guidePlayPauseHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();

    // Rewind
    [ObservableProperty]
    private string _guideSeekBackwardHotkey = "Left";

    [ObservableProperty]
    private string _guideSeekBackwardHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();

    // fast forward
    [ObservableProperty]
    private string _guideSeekForwardHotkey = "Right";

    [ObservableProperty]
    private string _guideSeekForwardHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();

    // Double speed increase
    [ObservableProperty]
    private string _guideSpeedUpHotkey = "";

    [ObservableProperty]
    private string _guideSpeedUpHotkeyType = HotKeyTypeEnum.GlobalRegister.ToString();

    // Speed ​​reduction
    [ObservableProperty]
    private string _guideSpeedDownHotkey = "";

    [ObservableProperty]
    private string _guideSpeedDownHotkeyType = HotKeyTypeEnum.GlobalRegister.ToString();

    // Multiplier reset to 1x
    [ObservableProperty]
    private string _guideSpeedResetHotkey = "";

    [ObservableProperty]
    private string _guideSpeedResetHotkeyType = HotKeyTypeEnum.GlobalRegister.ToString();

    // Press and hold to temporarily accelerate (requires release event, can only be monitored using keyboard and mouse)
    [ObservableProperty]
    private string _guideBoostHotkey = "";

    [ObservableProperty]
    private string _guideBoostHotkeyType = HotKeyTypeEnum.KeyboardMonitor.ToString();

    // Opacity increased
    [ObservableProperty]
    private string _guideOpacityUpHotkey = "";

    [ObservableProperty]
    private string _guideOpacityUpHotkeyType = HotKeyTypeEnum.GlobalRegister.ToString();

    // Opacity reduced
    [ObservableProperty]
    private string _guideOpacityDownHotkey = "";

    [ObservableProperty]
    private string _guideOpacityDownHotkeyType = HotKeyTypeEnum.GlobalRegister.ToString();

    // Mouse penetration switch
    [ObservableProperty]
    private string _guideClickThroughHotkey = "";

    [ObservableProperty]
    private string _guideClickThroughHotkeyType = HotKeyTypeEnum.GlobalRegister.ToString();

    // Subtitle floating window switch
    [ObservableProperty]
    private string _guideSubtitleHotkey = "";

    [ObservableProperty]
    private string _guideSubtitleHotkeyType = HotKeyTypeEnum.GlobalRegister.ToString();
}
