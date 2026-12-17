using CommunityToolkit.Mvvm.ComponentModel;
using System;

namespace BetterGenshinImpact.Core.Config;

[Serializable]
public partial class RecordConfig : ObservableObject
{
    /// <summary>
    /// Every time the perspective moves 1 degree, the distance required by MouseMoveBy
    /// Used as the converted mouse movement distance after the script records the degree.
    /// </summary>
    [ObservableProperty]
    private double _angle2MouseMoveByX = 1.0;

    /// <summary>
    /// Every time the viewing angle moves 1 degree, the unit that DirectInput needs to move
    /// </summary>
    [ObservableProperty]
    private double _angle2DirectInputX = 1.0;

    /// <summary>
    /// Image recognition records camera perspective orientation
    /// </summary>
    [ObservableProperty]
    private bool _isRecordCameraOrientation = false;
}
