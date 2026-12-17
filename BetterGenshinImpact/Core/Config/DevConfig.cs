using CommunityToolkit.Mvvm.ComponentModel;
using System;
using System.Collections.Generic;
using BetterGenshinImpact.GameTask.Common.Map.Maps.Base;

namespace BetterGenshinImpact.Core.Config;

/// <summary>
/// Script configuration
/// </summary>
[Serializable]
public partial class DevConfig : ObservableObject
{
    // Record map name
    [ObservableProperty]
    private string _recordMapName = MapTypes.Teyvat.ToString();

    // Recognition Template Maker recently used configuration files
    [ObservableProperty]
    private string _recognitionJsonPath = "";

    /// <summary>
    /// Recognition The history of configuration files recently used by the template making tool, saved in order of recent use, up to 10 items.
    /// </summary>
    [ObservableProperty]
    private List<string> _recognitionJsonPathHistory = [];

    // The Assets root directory recently used by Recognition Template Maker
    [ObservableProperty]
    private string _recognitionAssetsRootPath = "";

    /// <summary>
    /// Recognition The output folder history recently used by the template making tool, saved in order of recent use, up to 10 items.
    /// </summary>
    [ObservableProperty]
    private List<string> _recognitionAssetsRootPathHistory = [];
}
