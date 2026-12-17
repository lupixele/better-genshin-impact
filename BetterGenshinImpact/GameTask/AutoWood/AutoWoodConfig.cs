using CommunityToolkit.Mvvm.ComponentModel;
using System;

namespace BetterGenshinImpact.GameTask.AutoWood;

/// <summary>
/// Automatic logging configuration
/// </summary>
[Serializable]
public partial class AutoWoodConfig : ObservableObject
{
    /// <summary>
    /// Extra Delay After Using Gadget (ms)
    /// </summary>
    [ObservableProperty]
    private int _afterZSleepDelay = 0;

    /// <summary>
    /// Is wood quantity OCR enabled?
    /// </summary>
    [ObservableProperty]
    private bool _woodCountOcrEnabled = false;

    /// <summary>
    /// Use Entering and Entering the Thousand Stars to Refresh the CD
    /// </summary>
    [ObservableProperty]
    private bool _useWonderlandRefresh = true;

    // /// <summary>
    // /// Press the ESC key twice, see the reason:
    // /// https://github.com/babalae/better-genshin-impact/issues/235
    // /// </summary>
    // [ObservableProperty]
    // private bool _pressTwoEscEnabled = false;
}
