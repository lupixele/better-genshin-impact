using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Infrastructure.Storage;

/// <summary>
/// Summarize the storage area registered by each function, perform statistics and cleanup
/// </summary>
public sealed class StorageService(
    IEnumerable<IStorageAreaProvider> providers,
    PendingCleanupStore pendingCleanupStore,
    ILogger<StorageService> logger) : IStorageService
{
    /// <inheritdoc />
    public IReadOnlyList<StorageArea> GetAreas()
    {
        var areas = new List<StorageArea>();
        foreach (var provider in providers)
        {
            try
            {
                areas.AddRange(provider.GetAreas());
            }
            catch (Exception e)
            {
                // An error in a single function will not affect the display of other areas
                logger.LogWarning(e, "Failed to obtain storage area: {Provider}", provider.GetType().Name);
            }
        }

        return areas;
    }

    /// <inheritdoc />
    public Task<long> MeasureAsync(StorageArea area, CancellationToken ct) =>
        Task.Run(() => area.Paths.Sum(path => StorageFileOperations.Measure(path, ct)), ct);

    /// <inheritdoc />
    public bool IsCleanupPending(StorageArea area) =>
        area.Timing == StorageCleanupTiming.NextStartup && pendingCleanupStore.ContainsAll(area.Paths);

    /// <inheritdoc />
    public async Task<StorageCleanupResult> CleanupAsync(StorageArea area, CancellationToken ct)
    {
        if (area.GetBusyReason?.Invoke() is { } busyReason)
        {
            throw new InvalidOperationException(busyReason);
        }

        // Even if an error is registered, it cannot be deleted outside the program directory.
        var outside = area.Paths.FirstOrDefault(path => !SafePath.IsUnder(Global.StartUpPath, path));
        if (outside != null)
        {
            throw new InvalidOperationException($"Storage area {area.Id} contains paths outside the program directory: {outside}");
        }

        StorageCleanupResult result;
        switch (area.Timing)
        {
            case StorageCleanupTiming.None:
                return StorageCleanupResult.Empty;

            case StorageCleanupTiming.NextStartup:
                pendingCleanupStore.Add(area.Paths);
                result = new StorageCleanupResult(0, 0, true);
                break;

            default:
                result = area.CleanupAsync != null
                    ? await area.CleanupAsync(ct)
                    : await Task.Run(() => area.Paths.Aggregate(
                        StorageCleanupResult.Empty,
                        (total, path) => total.Add(StorageFileOperations.Clear(path, ct))), ct);
                break;
        }

        logger.LogInformation("Clean storage area {Area}: release {FreedBytes} bytes, skip {SkippedFiles} files, postpone until next startup {Deferred}",
            area.Id, result.FreedBytes, result.SkippedFiles, result.Deferred);
        return result;
    }
}
