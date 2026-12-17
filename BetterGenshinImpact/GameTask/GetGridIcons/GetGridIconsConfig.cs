using BetterGenshinImpact.GameTask.Model.GameUI;
using CommunityToolkit.Mvvm.ComponentModel;
using System;

namespace BetterGenshinImpact.GameTask.GetGridIcons;

[Serializable]
public partial class GetGridIconsConfig : ObservableObject
{
    /// <summary>
    /// Grid interface name
    /// </summary>
    [ObservableProperty]
    private GridScreenName _gridName = GridScreenName.Weapons;

    // Use stars as suffix
    [ObservableProperty]
    private bool _starAsSuffix = false;

    // Use grade as suffix
    [ObservableProperty]
    private bool _lvAsSuffix = false;

    // How many icons can be obtained at most?
    [ObservableProperty]
    private int _maxNumToGet = int.MaxValue;
}