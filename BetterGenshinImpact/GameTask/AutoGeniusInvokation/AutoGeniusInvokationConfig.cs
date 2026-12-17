using CommunityToolkit.Mvvm.ComponentModel;
using OpenCvSharp;
using System;
using System.Collections.Generic;

namespace BetterGenshinImpact.GameTask.AutoGeniusInvokation;

/// <summary>
/// Automatic card playing configuration
/// </summary>
[Serializable]
public partial class AutoGeniusInvokationConfig : ObservableObject
{
    [ObservableProperty] private string _strategyName = "1. Mona Sugar Piano";

    [ObservableProperty] private int _sleepDelay = 0;

    public List<Rect> DefaultCharacterCardRects { get; set; } =
    [
        new(667, 632, 165, 282),
        new(877, 632, 165, 282),
        new(1088, 632, 165, 282)
    ];


    /// <summary>
    /// Dice number text recognition area
    /// </summary>
    public Rect MyDiceCountRect { get; } = new(68, 642, 25, 31); // 42,47

    ///// <summary>
    /////The character card area extends to the left, including the HP area
    ///// </summary>
    //public int CharacterCardLeftExtend { get; } = 20;

    ///// <summary>
    /////The character card area extends to the right, including the charging area
    ///// </summary>
    //public int CharacterCardRightExtend { get; } = 14;

    /// <summary>
    /// The distance difference between the upward and downward distance of the playing character card area
    /// </summary>
    public int ActiveCharacterCardSpace { get; set; } = 41;

    /// <summary>
    /// The relative position of the HP area in the character card area
    /// </summary>
    public Rect CharacterCardExtendHpRect { get; } = new(-20, 0, 60, 55);
}