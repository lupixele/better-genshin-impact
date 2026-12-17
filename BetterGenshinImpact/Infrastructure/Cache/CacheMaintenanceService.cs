using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Infrastructure.Storage;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Infrastructure.Cache;

/// <summary>
/// Background maintenance of the file cache (see section 5.3 of the design document), only runs on the main instance: 2 minutes after startup, at most once every 24 hours.
/// Delete expired entries, no longer existing partition directories and residual temporary files; when the total exceeds the upper limit, delete the oldest entries based on the last written time, down to 80% of the upper limit
/// </summary>
/// <param name="cache">File cache, providing directory and partition information</param>
/// <param name="config">Storage space setting, read upper limit </param> during each maintenance
/// <param name="isRoot"> Whether the current process is the main instance </param>
/// <param name="timeProvider">Time source</param>
/// <param name="logger">Log</param>
public sealed class CacheMaintenanceService(
    FileCache cache,
    StorageConfig config,
    bool isRoot,
    TimeProvider timeProvider,
    ILogger<CacheMaintenanceService> logger) : BackgroundService
{
    /// <summary>
    /// The record file name of the last maintenance time is located in the cache root directory; it is not written into config.json to avoid frequent saving of the configuration.
    /// </summary>
    internal const string StateFileName = ".maintenance";

    /// <summary>
    /// How long to wait after startup before executing to avoid startup peak
    /// </summary>
    private static readonly TimeSpan StartupDelay = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Minimum interval between maintenance
    /// </summary>
    private static readonly TimeSpan Interval = TimeSpan.FromHours(24);

    /// <summary>
    /// Temporary files that exceed this time are considered residual (write interruption)
    /// </summary>
    private static readonly TimeSpan TempFileAge = TimeSpan.FromHours(1);

    /// <summary>
    /// The minimum value of the upper limit to prevent the cache from being deleted when the configuration is abnormal.
    /// </summary>
    private const int MinLimitMb = 64;

    /// <summary>
    /// Maintain log files
    /// </summary>
    private string StateFile => Path.Combine(cache.RootDirectory, StateFileName);

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!isRoot)
        {
            return;
        }

        try
        {
            await Task.Delay(StartupDelay, timeProvider, stoppingToken).ConfigureAwait(false);
            // The last maintenance time of this process; if the recording file fails to be written, it will not be repeated immediately.
            DateTimeOffset? lastRunInProcess = null;
            while (!stoppingToken.IsCancellationRequested)
            {
                // If it is less than 24 hours since the last maintenance (including the records left by the last operation), wait until it expires before executing it.
                var lastRun = Max(ReadLastRun(), lastRunInProcess);
                var wait = lastRun is { } value ? value + Interval - timeProvider.GetUtcNow() : TimeSpan.Zero;
                // When the system time is adjusted back, the record may be in the future, waiting for at most one interval.
                wait = wait > Interval ? Interval : wait;
                if (wait > TimeSpan.Zero)
                {
                    await Task.Delay(wait, timeProvider, stoppingToken).ConfigureAwait(false);
                }

                RunOnce(stoppingToken);
                lastRunInProcess = timeProvider.GetUtcNow();
                WriteLastRun();
            }
        }
        catch (OperationCanceledException)
        {
            // Program exits
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "File cache maintenance failed");
        }
    }

    /// <summary>
    /// Perform a maintenance and return the number of bytes released
    /// </summary>
    internal long RunOnce(CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow();
        long freed = 0;
        var remaining = new List<FileInfo>();

        // 1. Delete the entire partition directory that no longer exists
        foreach (var path in cache.ListUnusedEntries())
        {
            ct.ThrowIfCancellationRequested();
            freed += StorageFileOperations.DeletePath(path, ct).FreedBytes;
        }

        // 2. Delete expired entries and remaining temporary files in each partition, and the remaining entries participate in total statistics
        foreach (var partition in CachePartitions.All)
        {
            foreach (var file in ListFiles(cache.GetPartitionDirectory(partition)))
            {
                ct.ThrowIfCancellationRequested();
                var lastWrite = new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero);
                var isEntry = file.Name.EndsWith(".bin", StringComparison.OrdinalIgnoreCase);
                // Temporary files being written (possibly from other instances) are retained and are not included in the total; other unknown files are deleted directly
                var expired = AtomicFile.IsTempFile(file.Name)
                    ? lastWrite + TempFileAge <= now
                    : !isEntry || lastWrite + partition.Ttl <= now;
                if (expired)
                {
                    // After deletion, FileInfo will re-read the disk status, and the length must be obtained before deletion.
                    var length = file.Length;
                    if (TryDelete(file))
                    {
                        freed += length;
                    }
                }
                else if (isEntry)
                {
                    remaining.Add(file);
                }
            }
        }

        // 3. When the total amount exceeds the upper limit, it will be deleted starting from the earliest written entries until it drops to 80% of the upper limit.
        var limit = Math.Max(config.FileCacheLimitMb, MinLimitMb) * 1024L * 1024;
        var total = remaining.Sum(file => file.Length);
        if (total > limit)
        {
            var target = limit * 8 / 10;
            foreach (var file in remaining.OrderBy(file => file.LastWriteTimeUtc))
            {
                ct.ThrowIfCancellationRequested();
                if (total <= target)
                {
                    break;
                }

                var length = file.Length;
                if (TryDelete(file))
                {
                    total -= length;
                    freed += length;
                }
            }

            // The memory layer may still store deleted entries and clear them together to avoid being inconsistent with the disk for too long.
            cache.ClearMemory();
        }

        logger.LogInformation("File cache maintenance completed, {FreedMegabytes:F1} MB released, current {TotalMegabytes:F1} MB",
            freed / 1048576d, total / 1048576d);
        return freed;
    }

    /// <summary>
    /// List files in a partition directory; empty if the directory does not exist or is inaccessible
    /// </summary>
    private static IEnumerable<FileInfo> ListFiles(string directory)
    {
        try
        {
            return Directory.Exists(directory) ? new DirectoryInfo(directory).GetFiles() : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>
    /// Delete file; skip if occupied (other instance is reading)
    /// </summary>
    private static bool TryDelete(FileInfo file)
    {
        try
        {
            file.Delete();
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// The later of two possible null times
    /// </summary>
    private static DateTimeOffset? Max(DateTimeOffset? a, DateTimeOffset? b) =>
        a is null ? b : b is null ? a : a > b ? a : b;

    /// <summary>
    /// Read the last maintenance time; null if there is no record or the record is corrupted
    /// </summary>
    private DateTimeOffset? ReadLastRun()
    {
        try
        {
            return File.Exists(StateFile)
                   && DateTimeOffset.TryParse(File.ReadAllText(StateFile).Trim(), CultureInfo.InvariantCulture,
                       DateTimeStyles.AssumeUniversal, out var value)
                ? value
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Record the maintenance time; if it fails, it will be executed again at the next startup, which will not affect the use.
    /// </summary>
    private void WriteLastRun()
    {
        try
        {
            AtomicFile.WriteAllText(StateFile, timeProvider.GetUtcNow().ToString("O", CultureInfo.InvariantCulture));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logger.LogDebug(e, "Failed to write file cache maintenance record");
        }
    }
}
