using BetterGenshinImpact.Helpers;
using CommunityToolkit.Mvvm.ComponentModel;
using System;
using System.Collections.Generic;
using System.Windows.Media;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.Core.Config;

/// <summary>
/// Theme type configuration
/// </summary>
public enum ThemeType
{
    DarkNone,
    DarkMica,
    DarkAcrylic,
    LightNone,
    LightMica,
    LightAcrylic,
}


/// <summary>
///     Mask window configuration
/// </summary>
[Serializable]
public partial class CommonConfig : ObservableObject
{
    /// <summary>
    ///     Whether to enable the mask window
    /// </summary>
    [ObservableProperty]
    private bool _screenshotEnabled;

    /// <summary>
    ///     Whether UID masking is enabled
    /// </summary>
    [ObservableProperty]
    private bool _screenshotUidCoverEnabled = true;

    /// <summary>
    ///     Whether to save reward recognition debugging screenshots
    /// </summary>
    [ObservableProperty]
    private bool _rewardRecognitionScreenshotEnabled;

    /// <summary>
    ///     Minimize to tray on exit
    /// </summary>
    [ObservableProperty]
    private bool _exitToTray;

    /// <summary>
    /// Current theme type (new version of theme)
    /// </summary>
    [ObservableProperty]
    private ThemeType _currentThemeType = OsVersionHelper.IsWindows11_22523_OrGreater ? ThemeType.DarkMica : ThemeType.DarkNone;

    /// <summary>
    /// Theme (legacy theme, compatibility retained)
    /// </summary>
    [ObservableProperty]
    private WindowBackdropType _currentBackdropType = WindowBackdropType.Mica;

    /// <summary>
    /// Whether to enable the custom background image of the main window
    /// </summary>
    [ObservableProperty]
    private bool _mainBackgroundEnabled;

    /// <summary>
    /// Main window custom background image path, empty string means not set
    /// </summary>
    [ObservableProperty]
    private string _mainBackgroundImagePath = string.Empty;

    /// <summary>
    /// The opacity of the main window background image. The smaller the value, the lighter the background and the clearer the text.
    /// </summary>
    [ObservableProperty]
    private double _mainBackgroundOpacity = 0.35;

    /// <summary>
    /// Main window background image stretch mode
    /// </summary>
    [ObservableProperty]
    private Stretch _mainBackgroundStretch = Stretch.UniformToFill;

    /// <summary>
    /// Is it the first time to run
    /// </summary>
    [ObservableProperty]
    private bool _isFirstRun = true;

    /// <summary>
    /// Has this version been run?
    /// </summary>
    [ObservableProperty]
    private string _runForVersion = string.Empty;

    /// <summary>
    /// List of running device IDs for a device that only runs once
    /// </summary>
    [ObservableProperty]
    private List<string> _onceHadRunDeviceIdList = new();
    
    
    /// <summary>
    /// Redemption code push version currently viewed
    /// </summary>
    [ObservableProperty]
    private string _redeemCodeFeedsUpdateVersion = "20251013";

    /// <summary>
    /// Whether notifications are allowed for national server redemption code updates
    /// </summary>
    [ObservableProperty]
    private bool _redeemCodeCnFeedsNotificationEnabled = true;

    /// <summary>
    /// Whether notifications are allowed for international server redemption code updates
    /// </summary>
    [ObservableProperty]
    private bool _redeemCodeGlobalFeedsNotificationEnabled;

    /// <summary>
    /// The push version of the international server redemption code that I have seen so far
    /// </summary>
    [ObservableProperty]
    private string _redeemCodeGlobalFeedsUpdateVersion = string.Empty;
}
