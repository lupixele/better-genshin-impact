using CommunityToolkit.Mvvm.ComponentModel;
using System;

namespace BetterGenshinImpact.GameTask.AutoFishing;

/// <summary>
/// Automatic fishing configuration
/// </summary>
[Serializable]
public partial class AutoFishingConfig : ObservableObject
{
    /// <summary>
    /// Is the trigger enabled?
    /// After enabling:
    /// 1. Automatically determine whether to enter fishing state
    /// 2. Automatic lifting rod
    /// 3. Automatic pull bar
    /// </summary>
    [ObservableProperty] private bool _enabled = false;

    ///// <summary>
    ///// Fish hooked text recognition area
    ///// temporarily useless
    ///// </summary>
    //[ObservableProperty] private Rect _fishHookedRecognitionArea = Rect.Empty;

    /// <summary>
    /// Whether automatic pole throwing is enabled
    /// </summary>
    [ObservableProperty] private bool _autoThrowRodEnabled = false;

    /// <summary>
    /// Automatic throwing rod without hook timeout time (seconds)
    /// </summary>
    [ObservableProperty] private int _autoThrowRodTimeOut = 15;
    
    /// <summary>
    /// Task Timeout
    /// </summary>
    [ObservableProperty]
    private int _wholeProcessTimeoutSeconds = 300;

    /// <summary>
    /// Day/Night Strategy
    /// Fish all day long or just day or night fish?
    /// </summary>
    [ObservableProperty]
    private FishingTimePolicy _fishingTimePolicy = FishingTimePolicy.All;
}