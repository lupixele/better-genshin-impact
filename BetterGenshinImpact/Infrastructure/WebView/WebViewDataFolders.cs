using System.Collections.Generic;
using System.IO;
using System.Linq;
using BetterGenshinImpact.Infrastructure.Storage;

namespace BetterGenshinImpact.Infrastructure.WebView;

/// <summary>
/// The layout of the WebView2 data directory: Yuanshen instance directory, and the cache subdirectory under the Profile directory that can be safely deleted.
/// Login status (Network/Cookies) and web page storage (Local Storage, IndexedDB) are not included
/// </summary>
public static class WebViewDataFolders
{
    /// <summary>
    /// Cache subdirectories under the Profile directory: web page cache, script compilation cache and GPU shader cache (confirm according to the actual directory structure)
    /// </summary>
    private static readonly string[] ProfileCacheFolderNames =
        ["Cache", "Code Cache", "GPUCache", "DawnGraphiteCache", "DawnWebGPUCache"];

    /// <summary>
    /// The full path to the cache subdirectory under the Profile directory
    /// </summary>
    public static IReadOnlyList<string> GetCacheFolders(string profileFolder) =>
        ProfileCacheFolderNames.Select(name => Path.Combine(profileFolder, name)).ToList();

    /// <summary>
    /// User data directory of Yuanshen instance
    /// </summary>
    public static string GetCloudGameFolder(string instanceName) =>
        Path.Combine(AppPaths.WebViewCloudGame, instanceName.Trim());

    /// <summary>
    /// The default Profile directory, cache and login status of Yuanyuanshin instances are all here.
    /// </summary>
    public static string GetCloudGameProfileFolder(string instanceName) =>
        Path.Combine(GetCloudGameFolder(instanceName), "EBWebView", WebViewProfile.DefaultProfileName);
}
