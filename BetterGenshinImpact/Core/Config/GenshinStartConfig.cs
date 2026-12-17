using CommunityToolkit.Mvvm.ComponentModel;
using System;

namespace BetterGenshinImpact.Core.Config;

/// <summary>
///     Genshin Impact startup configuration
/// </summary>
[Serializable]
public partial class GenshinStartConfig : ObservableObject
{
    // /// <summary>
    // /// Automatically click on the monthly card
    // /// </summary>
    // [ObservableProperty]
    // private bool _autoClickBlessingOfTheWelkinMoonEnabled;

    /// <summary>
    ///     Automatically enter the game (open the door)
    /// </summary>
    [ObservableProperty]
    private bool _autoEnterGameEnabled = true;

    /// <summary>
    ///     Genshin Impact startup parameters
    /// </summary>
    [ObservableProperty]
    private string _genshinStartArgs = "";

    /// <summary>
    ///     After starting the game using startup parameters to specify the resolution and display mode, restore the display settings written to the registry to the values ​​before startup.
    /// </summary>
    [ObservableProperty]
    private bool _restoreDisplaySettingsAfterLaunch = true;

    /// <summary>
    ///     Genshin Impact installation path
    /// </summary>
    [ObservableProperty]
    private string _installPath = "";

    /// <summary>
    ///     Linkage to activate the original body of God
    /// </summary>
    [ObservableProperty]
    private bool _linkedStartEnabled = true;

    /// <summary>
    ///     Use Starward to synchronize time recording
    /// </summary>
    [ObservableProperty]
    private bool _recordGameTimeEnabled = false;

    [ObservableProperty]
    private bool _startGameWithCmd = false;

    /// <summary>
    ///     Automatically turn off Genshin Impact HDR before starting:
    ///     Turn off the in-game HDR registry setting; when the game is launched by BetterGI, Windows' "Auto HDR" for the game will also be temporarily turned off, and will be restored after the game exits
    /// </summary>
    [ObservableProperty]
    private bool _autoDisableGenshinHdrEnabled = true;
}
