using BetterGenshinImpact.Core.Config;
using CommunityToolkit.Mvvm.ComponentModel;
using System;

namespace BetterGenshinImpact.Core.Script.Group;

[Serializable]
public partial class ScriptGroupConfig : ObservableObject
{
    [ObservableProperty]
    private PathingPartyConfig _pathingConfig = new();

    /// <summary>
    /// Shell execution configuration
    /// </summary>
    [ObservableProperty]
    private ShellConfig _shellConfig = new();
    
    /// <summary>
    /// Whether to enable Shell execution configuration
    /// </summary>
    [ObservableProperty]
    private bool _enableShellConfig;
}
