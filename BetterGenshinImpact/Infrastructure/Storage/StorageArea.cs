using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace BetterGenshinImpact.Infrastructure.Storage;

/// <summary>
/// Storage area grouping, determines the grouping and icons in the storage space window
/// </summary>
public enum StorageGroup
{
    /// <summary>Reproducible cache</summary>
    Cache,

    /// <summary>Downloaded files</summary>
    Download,

    /// <summary>Web page data</summary>
    WebData,

    /// <summary>Temporary file</summary>
    Temp,

    /// <summary>Logs, screenshots and debugging pictures</summary>
    Diagnostics,

    /// <summary>User Data</summary>
    UserData,
}

/// <summary>
/// Cleanup time
/// </summary>
public enum StorageCleanupTiming
{
    /// <summary>Delete immediately, skip files in use</summary>
    Immediate,

    /// <summary>The file is occupied by the process for a long time (inference cache, web page data). After recording, it will be deleted before the next startup and user loading. </summary>
    NextStartup,

    /// <summary>Only displays occupancy and does not provide cleaning </summary>
    None,
}

/// <summary>
/// A disk area that can be displayed and cleaned in the Storage Space window. Each function is registered through <see cref="IStorageAreaProvider"/>
/// </summary>
/// <param name="Id">Region identification, globally unique </param>
/// <param name="DisplayName">Display name</param>
/// <param name="Group"> belongs to the group </param>
/// The files or directories contained in the <param name="Paths"> area must be located in the program directory </param>
public sealed record StorageArea(string Id, string DisplayName, StorageGroup Group, IReadOnlyList<string> Paths)
{
    /// <summary>
    /// What is stored in this space?
    /// </summary>
    public string Description { get; init; } = "";

    /// <summary>
    /// How users will feel after cleaning, such as "re-download the icon next time you open the map"
    /// </summary>
    public string CleanupEffect { get; init; } = "";

    /// <summary>
    /// Cleanup time
    /// </summary>
    public StorageCleanupTiming Timing { get; init; } = StorageCleanupTiming.Immediate;

    /// <summary>
    /// True when user-perceivable data (login status, script web page settings, screenshots) will be lost, and confirmation is required before cleaning.
    /// </summary>
    public bool RequiresConfirmation { get; init; }

    /// <summary>
    /// Whether it is included in "One-Click Cleanup". Areas requiring confirmation should not contain
    /// </summary>
    public bool IncludedInQuickCleanup { get; init; } = true;

    /// <summary>
    /// Returns a non-empty string indicating that the current cleaning cannot be performed and the reason, such as "the instance is running"
    /// </summary>
    public Func<string?>? GetBusyReason { get; init; }

    /// <summary>
    /// Custom cleanup; delete files in Paths and all contents in the directory when empty
    /// </summary>
    public Func<CancellationToken, Task<StorageCleanupResult>>? CleanupAsync { get; init; }
}

/// <summary>
/// Clean results
/// </summary>
/// <param name="FreedBytes">Number of bytes released</param>
/// <param name="SkippedFiles">The number of files skipped due to being occupied or without permission</param>
/// <param name="Deferred"> Whether to defer execution to the next startup </param>
public sealed record StorageCleanupResult(long FreedBytes, int SkippedFiles, bool Deferred)
{
    /// <summary>
    /// No results for deleting anything
    /// </summary>
    public static StorageCleanupResult Empty { get; } = new(0, 0, false);

    /// <summary>
    /// Merge the results of two cleanings
    /// </summary>
    public StorageCleanupResult Add(StorageCleanupResult other) =>
        new(FreedBytes + other.FreedBytes, SkippedFiles + other.SkippedFiles, Deferred || other.Deferred);
}
