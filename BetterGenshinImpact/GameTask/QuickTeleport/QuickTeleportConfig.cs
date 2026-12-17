using CommunityToolkit.Mvvm.ComponentModel;
using System;

namespace BetterGenshinImpact.GameTask.QuickTeleport;

/// <summary>
/// Quick transfer configuration
/// </summary>
[Serializable]
public partial class QuickTeleportConfig : ObservableObject
{
    /// <summary>
    /// Is fast delivery enabled?
    /// </summary>
    [ObservableProperty] private bool _enabled = false;

    /// <summary>
    /// Interval time between clicks on the candidate list teleport point (ms)
    /// </summary>
    [ObservableProperty] private int _teleportListClickDelay = 200;

    /// <summary>
    /// The time to wait for the transmission pop-up interface on the right (ms)
    /// After version 0.24, this value can be set to 0 because the image recognition time becomes longer. Before version 0.24, it is recommended to set it to 100
    /// </summary>
    [ObservableProperty] private int _waitTeleportPanelDelay = 50;

    /// <summary>
    /// Send using shortcut keys
    /// </summary>
    [ObservableProperty] private bool _hotkeyTpEnabled = false;
}