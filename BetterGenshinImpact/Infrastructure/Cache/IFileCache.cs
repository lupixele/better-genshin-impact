using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace BetterGenshinImpact.Infrastructure.Cache;

/// <summary>
/// File cache: two levels of memory and disk, suitable for reproducible images and interface data (see Section 5 of the design document)
/// </summary>
public interface IFileCache
{
    /// <summary>
    /// Read the cache, call factory to get and write when it misses or expires. Do not cache when factory returns null or empty content.
    /// Concurrent requests for the same item only call factory once; factory receives the token of the cache service itself, and ct only cancels this wait.
    /// </summary>
    /// <param name="partition">Cache Partition</param>
    /// <param name="key">Item identification, such as image address </param>
    /// <param name="factory">Get content, such as downloading </param>
    /// <param name="ct">Cancel waiting</param>
    Task<byte[]?> GetOrAddBytesAsync(CachePartition partition, string key,
        Func<CancellationToken, Task<byte[]?>> factory, CancellationToken ct = default);

    /// <summary>
    /// Delete a cache
    /// </summary>
    void Remove(CachePartition partition, string key);

    /// <summary>
    /// Keep only the given entries, delete other entries in the partition
    /// </summary>
    void RetainOnly(CachePartition partition, IReadOnlyCollection<string> keys);
}
