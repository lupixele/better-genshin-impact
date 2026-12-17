using System;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.Core.Config;

/// <summary>
/// Storage settings
/// </summary>
[Serializable]
public partial class StorageConfig : ObservableObject
{
    /// <summary>
    /// The total upper limit (MB) of the file cache (Data/Cache/Files). Once exceeded, the oldest cache will be automatically deleted and reduced to 80% of the upper limit.
    /// The inference compilation cache and download directory are not counted.
    /// </summary>
    [ObservableProperty]
    private int _fileCacheLimitMb = 1024;
}
