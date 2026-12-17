using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BetterGenshinImpact.Core.Config;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;

namespace BetterGenshinImpact.Infrastructure.Storage;

/// <summary>
/// Postpone cleanup until next startup. Used for directories that are long-term occupied by processes (inference compilation cache, web page data):
/// Only the path is registered when the user clicks Clean, and the contents will be deleted before the main instance is started next time and the user is loaded.
/// Records are saved in Data/pending-cleanup.json, and the path is saved relative to the program directory.
/// </summary>
/// <remarks>
/// The lock only takes effect within the process. The probability of multiple instances being registered at the same time is very low. When overwritten by a later writer, at most one registration will be lost. The user can click clean again.
/// </remarks>
public sealed class PendingCleanupStore(ILogger<PendingCleanupStore> logger)
{
    /// <summary>
    /// Serialize the reading and writing of record files within this process
    /// </summary>
    private readonly object _lock = new();

    /// <summary>
    /// Register the path and delete its contents the next time you start it.
    /// </summary>
    /// <exception cref="ArgumentException">The path is not in the program directory</exception>
    public void Add(IEnumerable<string> paths)
    {
        lock (_lock)
        {
            var pending = Load();
            foreach (var path in paths)
            {
                if (!SafePath.IsUnder(Global.StartUpPath, path))
                {
                    throw new ArgumentException($"Only the path within the program directory can be cleaned: {path}", nameof(paths));
                }

                pending.Add(Path.GetRelativePath(Global.StartUpPath, Path.GetFullPath(path)));
            }

            Save(pending);
        }
    }

    /// <summary>
    /// Determine whether all the given paths have been registered and wait for the next startup to clean up
    /// </summary>
    public bool ContainsAll(IEnumerable<string> paths)
    {
        lock (_lock)
        {
            var pending = Load();
            var relativePaths = paths
                .Where(path => SafePath.IsUnder(Global.StartUpPath, path))
                .Select(path => Path.GetRelativePath(Global.StartUpPath, Path.GetFullPath(path)))
                .ToList();
            return relativePaths.Count > 0 && relativePaths.All(pending.Contains);
        }
    }

    /// <summary>
    /// Perform a cleanup of all registrations. Should only be called early in startup by the master instance;
    /// All successfully deleted entries will be removed, and entries with files still occupied will be retained until the next startup.
    /// </summary>
    public void ExecutePending()
    {
        lock (_lock)
        {
            var pending = Load();
            if (pending.Count == 0)
            {
                return;
            }

            var remaining = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var relativePath in pending)
            {
                var fullPath = Path.GetFullPath(Path.Combine(Global.StartUpPath, relativePath));
                if (!SafePath.IsUnder(Global.StartUpPath, fullPath))
                {
                    // The record has been tampered with or corrupted, discard the entry
                    logger.LogWarning("Ignore paths to be cleaned outside the program directory: {Path}", relativePath);
                    continue;
                }

                var result = StorageFileOperations.Clear(fullPath);
                if (result.SkippedFiles > 0)
                {
                    remaining.Add(relativePath);
                }

                logger.LogInformation("Postponed cleanup performed {Path}: freed {FreedBytes} bytes, skipped {SkippedFiles} files",
                    relativePath, result.FreedBytes, result.SkippedFiles);
            }

            Save(remaining);
        }
    }

    /// <summary>
    /// Read registration records; return an empty collection if the file does not exist or is damaged
    /// </summary>
    private SortedSet<string> Load()
    {
        var result = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (File.Exists(AppPaths.PendingCleanupFile))
            {
                var paths = JsonConvert.DeserializeObject<List<string>>(File.ReadAllText(AppPaths.PendingCleanupFile));
                result.UnionWith(paths?.Where(path => !string.IsNullOrWhiteSpace(path)) ?? []);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            logger.LogWarning(e, "Failed to read records to be cleaned, ignored");
        }

        return result;
    }

    /// <summary>
    /// Save registration records; delete the record file when there are no entries
    /// </summary>
    private static void Save(SortedSet<string> pending)
    {
        if (pending.Count == 0)
        {
            if (File.Exists(AppPaths.PendingCleanupFile))
            {
                File.Delete(AppPaths.PendingCleanupFile);
            }

            return;
        }

        AtomicFile.WriteAllText(AppPaths.PendingCleanupFile, JsonConvert.SerializeObject(pending.ToList(), Formatting.Indented));
    }
}
