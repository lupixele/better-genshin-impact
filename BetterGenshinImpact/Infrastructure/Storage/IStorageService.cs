using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace BetterGenshinImpact.Infrastructure.Storage;

/// <summary>
/// Statistics and cleans storage areas for storage space windows and automatic maintenance
/// </summary>
public interface IStorageService
{
    /// <summary>
    /// Summarize all <see cref="IStorageAreaProvider"/> registered areas
    /// </summary>
    IReadOnlyList<StorageArea> GetAreas();

    /// <summary>
    /// The number of bytes occupied by the statistical area is executed in the background thread.
    /// </summary>
    Task<long> MeasureAsync(StorageArea area, CancellationToken ct);

    /// <summary>
    /// Whether the area has been registered and is waiting for the next cleanup start
    /// </summary>
    bool IsCleanupPending(StorageArea area);

    /// <summary>
    /// Clean immediately according to the cleaning time of the area, or register to start cleaning next time
    /// </summary>
    /// The <exception cref="System.InvalidOperationException"> area cannot be cleaned currently, the exception message is the reason </exception>
    Task<StorageCleanupResult> CleanupAsync(StorageArea area, CancellationToken ct);
}
