using CommunityToolkit.Mvvm.ComponentModel;
using System;
using System.Collections.Generic;

namespace BetterGenshinImpact.GameTask.AutoMusicGame;


/// <summary>
/// Qianyin Yaji configuration
/// </summary>
[Serializable]
public partial class AutoMusicGameConfig : ObservableObject
{
    // Automatically reach the level of great sounds and sounds of nature
    [ObservableProperty] 
    private bool _mustCanorusLevel = false;
    
    // Song level
    [ObservableProperty]
    private string _musicLevel = "";

    /// <summary>
    /// Use Snippet to detect notes (replaces GDI GetPixel; supports all capture modes including WGC V2)
    /// </summary>
    [ObservableProperty]
    private bool _useCapturePipeline = false;
}