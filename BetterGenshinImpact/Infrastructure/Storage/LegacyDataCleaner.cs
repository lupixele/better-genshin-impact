using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;

namespace BetterGenshinImpact.Infrastructure.Storage;

/// <summary>
/// Cleaning up old directories: Delete directories left over before reconstruction that are no longer used, and will not be migrated (see section 3.4 of the design document).
/// It is only executed by the main instance in the background after startup; each version is only executed once, and the version mark is written only if all are successful. If it fails, try again at the next startup.
/// </summary>
/// <param name="isRoot"> Whether the current process is the main instance </param>
/// <param name="logger">Log</param>
public sealed class LegacyDataCleaner(bool isRoot, ILogger<LegacyDataCleaner> logger) : IHostedService
{
    /// <summary>
    /// An old directory (relative to the program directory) that is no longer used.
    /// The entry must be added after the code using it has switched to the new path, otherwise the old code will recreate it on the next startup;
    /// Cleanup will be retriggered after the version number changes, and newly added entries will be executed when the new version is first started.
    /// </summary>
    private static readonly string[] LegacyPaths =
    [
        // Phase 1: Temporary files changed to Data/Temp
        @"User\Temp",
        @"Repos\Temp",
        // Stage 2: The inference compilation cache is changed to Data/Cache/Inference, and the empty directory Cache/{版本号}/Model according to the version number is no longer created.
        "Cache",
        // Stage 4: The runtime installation package is saved to Data/Downloads/onnxruntime by the download service.
        @"Plugins\OnnxRuntime\.downloads",
        // Phase 5: Universal cache and music cover changed to Data/Cache/Files
        @"User\Cache\MemoryFileCache",
        @"User\Music\Artwork",
        // Stage 6: Change the web page data to Data/WebView2 (the web page in the software is App, and the Yuanshen instance is CloudGame)
        "WebView2Data",
    ];

    /// <summary>
    /// After cleaning up the above directory, if it is empty, delete the parent directory (relative to the program directory) as well; if it is not empty, it means there are other uses, so keep it.
    /// </summary>
    private static readonly string[] LegacyParentsRemovedWhenEmpty =
    [
        @"User\Cache",
    ];

    /// <summary>
    /// Cancel cleanup when stopping service
    /// </summary>
    private readonly CancellationTokenSource _cts = new();

    /// <summary>
    /// Background cleanup tasks
    /// </summary>
    private Task _task = Task.CompletedTask;

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (isRoot)
        {
            // The old and new paths do not overlap each other, and background deletion does not affect startup and the use of the new directory.
            _task = Task.Run(() => Run(_cts.Token), CancellationToken.None);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _cts.CancelAsync();
        try
        {
            await _task.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>
    /// Delete the old directories one by one, and write the current version number after all successes
    /// </summary>
    private void Run(CancellationToken ct)
    {
        try
        {
            if (ReadCompletedVersion() == Global.Version)
            {
                return;
            }

            var allSucceeded = true;
            foreach (var relativePath in LegacyPaths)
            {
                ct.ThrowIfCancellationRequested();
                var fullPath = Path.GetFullPath(Path.Combine(Global.StartUpPath, relativePath));
                if (!SafePath.IsUnder(Global.StartUpPath, fullPath) || (!Directory.Exists(fullPath) && !File.Exists(fullPath)))
                {
                    continue;
                }

                var result = StorageFileOperations.DeletePath(fullPath, ct);
                if (result.SkippedFiles > 0)
                {
                    allSucceeded = false;
                    logger.LogWarning("There are {SkippedFiles} files in the old directory {Path} that cannot be deleted. Please try again next time.", relativePath, result.SkippedFiles);
                }
                else
                {
                    logger.LogInformation("Deleted old directory {Path}, freed {FreedMegabytes:F1} MB", relativePath, result.FreedBytes / 1024d / 1024d);
                }
            }

            foreach (var relativePath in LegacyParentsRemovedWhenEmpty)
            {
                var fullPath = Path.GetFullPath(Path.Combine(Global.StartUpPath, relativePath));
                try
                {
                    if (SafePath.IsUnder(Global.StartUpPath, fullPath) && Directory.Exists(fullPath)
                                                                     && !Directory.EnumerateFileSystemEntries(fullPath).Any())
                    {
                        Directory.Delete(fullPath);
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // Failure to delete an empty directory does not affect usage, nor does it prevent completion markers from being written.
                    logger.LogDebug(e, "Deleting empty old directory {Path} failed", relativePath);
                }
            }

            if (allSucceeded)
            {
                AtomicFile.WriteAllText(AppPaths.LegacyCleanupStateFile,
                    JsonConvert.SerializeObject(new LegacyCleanupState { Version = Global.Version }, Formatting.Indented));
            }
        }
        catch (OperationCanceledException)
        {
            // Abort when the program exits and continue next time it is started.
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "Failed to clean up the old directory, try again at next startup");
        }
    }

    /// <summary>
    /// Read the version number of the latest successful cleanup; return null if there is no record or the record is damaged
    /// </summary>
    private string? ReadCompletedVersion()
    {
        try
        {
            if (!File.Exists(AppPaths.LegacyCleanupStateFile))
            {
                return null;
            }

            return JsonConvert.DeserializeObject<LegacyCleanupState>(File.ReadAllText(AppPaths.LegacyCleanupStateFile))?.Version;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            logger.LogDebug(e, "Failed to read old directory cleanup mark, perform cleanup again");
            return null;
        }
    }

    /// <summary>
    /// Old directory cleanup marked file contents
    /// </summary>
    private sealed class LegacyCleanupState
    {
        /// <summary>
        /// The latest version number that was successfully cleaned
        /// </summary>
        public string? Version { get; set; }
    }
}
