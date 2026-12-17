using System;
using System.Collections.Generic;

namespace BetterGenshinImpact.Infrastructure.Cache;

/// <summary>
/// Cache partition: A type of cache for one function. Determines disk subdirectory, validity period, and name in the Storage Spaces window
/// </summary>
/// <param name="Id">Subdirectory name, use only lowercase letters, numbers and dashes </param>
/// <param name="DisplayName">Display name</param>
/// <param name="Ttl">Validity period, calculated based on the last writing time of the file </param>
public sealed record CachePartition(string Id, string DisplayName, TimeSpan Ttl)
{
    /// <summary>
    /// Description in the storage space window: What is stored here
    /// </summary>
    public string Description { get; init; } = "";

    /// <summary>
    /// The impact after cleaning is displayed in the storage space window
    /// </summary>
    public string CleanupEffect { get; init; } = "Redownload if needed";
}

/// <summary>
/// Defined cache partition. A new feature is added here and added <see cref="All"/>, you can use the cache and appear in the storage space window
/// </summary>
public static class CachePartitions
{
    /// <summary>
    /// Point icon on map mask
    /// </summary>
    public static readonly CachePartition MapIcons = new("map-icons", "Map point icon", TimeSpan.FromDays(20))
    {
        Description = "Point icon on map mask",
        CleanupEffect = "Redownload when opening map",
    };

    /// <summary>
    /// Detailed image displayed when clicking on a map point
    /// </summary>
    public static readonly CachePartition MapPointImages = new("map-point-images", "Point detailed pictures", TimeSpan.FromDays(7))
    {
        Description = "The picture displayed when you click on a map point",
        CleanupEffect = "Redownload when viewing again",
    };

    /// <summary>
    /// Kong Ying Tavern point data (cached by page, only the latest page is retained when loading)
    /// </summary>
    public static readonly CachePartition KongyingTavern = new("kongying-tavern", "Kong Ying Tavern location data", TimeSpan.FromDays(30))
    {
        Description = "The point data of the empty tavern used in the map mask",
        CleanupEffect = "Re-obtain the points the next time you load them",
    };

    /// <summary>
    /// Autoplay track cover
    /// </summary>
    public static readonly CachePartition MusicArtwork = new("music-artwork", "music cover", TimeSpan.FromDays(180))
    {
        Description = "Autoplay track cover image",
    };

    /// <summary>
    /// Update logs, script descriptions, and other network images in Markdown documents
    /// </summary>
    public static readonly CachePartition MarkdownImages = new("markdown-images", "Document picture", TimeSpan.FromDays(7))
    {
        Description = "Network images in update logs, script descriptions, and other documents",
        CleanupEffect = "Redownload when opening document again",
    };

    /// <summary>
    /// Plug-in store pictures and documentation
    /// </summary>
    public static readonly CachePartition PluginStore = new("plugin-store", "Plug-in store pictures and descriptions", TimeSpan.FromDays(30))
    {
        Description = "Covers, icons, screenshots and documentation in the plugin store",
        CleanupEffect = "Download again when browsing the plugin store again",
    };

    /// <summary>
    /// All partitions are used for storage area registration and cache maintenance.
    /// </summary>
    public static IReadOnlyList<CachePartition> All { get; } =
        [MapIcons, MapPointImages, KongyingTavern, MusicArtwork, MarkdownImages, PluginStore];
}
