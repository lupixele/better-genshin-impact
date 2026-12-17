using CommunityToolkit.Mvvm.ComponentModel;
using System;

namespace BetterGenshinImpact.Core.Config;

/// <summary>
/// shell execution configuration
/// </summary>
[Serializable]
public partial class ShellConfig : ObservableObject
{
    // Disable Shell Tasks
    [ObservableProperty] private bool _disable;

    // The longest time to wait for the command to return, in seconds, <=0, no waiting, return directly.
    [ObservableProperty] private int _timeout = 60;

    // Hide Command Window
    [ObservableProperty] private bool _noWindow = true;

    // Execute output to log print command
    [ObservableProperty] private bool _output = true;
}
