namespace BetterGenshinImpact.Core.Plugins.Hosting;

/// <summary>
/// Check the plug-in installation package (.zip or .nupkg) and hand it over to <see cref="PluginManager.InstallAsync"/> for installation after confirmation.
/// </summary>
/// <param name="FilePath">Installation package path. </param>
/// <param name="Root">The root directory prefix of the plug-in file in the compressed package, such as "", "plugin/", and the separator is /. </param>
/// <param name="Manifest">Plug-in list. </param>
/// <param name="CompatibilityError">The reason for incompatibility; null if compatible. </param>
/// <param name="FileCount">The number of plug-in files. </param>
/// <param name="TotalBytes">The total size after decompression. </param>
public sealed record PluginPackage(
    string FilePath,
    string Root,
    PluginManifest Manifest,
    string? CompatibilityError,
    int FileCount,
    long TotalBytes);

/// <summary>
/// Installation results.
/// </summary>
/// <param name="Entry">Plugin entry after installation. </param>
/// <param name="RequiresRestart">The plug-in with the same identification has been loaded, and the new version will take effect the next time it is started. </param>
public sealed record PluginInstallResult(PluginEntry Entry, bool RequiresRestart);
