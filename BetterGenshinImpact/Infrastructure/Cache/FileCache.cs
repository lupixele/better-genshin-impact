using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Helpers.Security;
using BetterGenshinImpact.Infrastructure.Storage;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace BetterGenshinImpact.Infrastructure.Cache;

/// <summary>
/// Implementation of file cache: The disk is {根目录}/{分区}/{MD5(key)}.bin, and the expiration is determined based on the last writing time;
/// Small items are placed simultaneously in a memory layer with a total upper limit. Multiple instances share disk directories, and files that are read as being occupied or damaged are treated as misses.
/// At the same time, register each cache partition as a storage area
/// </summary>
public sealed class FileCache : IFileCache, IStorageAreaProvider, IDisposable
{
    /// <summary>
    /// Only items smaller than this size are put into the memory layer. Large images only go to the disk to avoid permanent memory.
    /// </summary>
    internal const int MemoryEntryLimitBytes = 256 * 1024;

    /// <summary>
    /// Maximum total amount of memory layer
    /// </summary>
    private const long MemorySizeLimitBytes = 64L * 1024 * 1024;

    /// <summary>
    /// Sliding expiration time for memory layer entries
    /// </summary>
    private static readonly TimeSpan MemorySlidingExpiration = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Cache root directory
    /// </summary>
    private readonly string _root;

    /// <summary>
    /// Time source, replaceable during testing
    /// </summary>
    private readonly TimeProvider _time;

    /// <summary>
    /// log
    /// </summary>
    private readonly ILogger _logger;

    /// <summary>
    /// memory layer
    /// </summary>
    private readonly MemoryCache _memory = new(new MemoryCacheOptions { SizeLimit = MemorySizeLimitBytes });

    /// <summary>
    /// On-going reading, factory is called only once for the same item
    /// </summary>
    private readonly ConcurrentDictionary<string, Lazy<Task<byte[]?>>> _inflight = new(StringComparer.Ordinal);

    /// <summary>
    /// The token passed to the factory is canceled when the service is released; cancellation by a single caller will not interrupt downloads shared by other callers.
    /// </summary>
    private readonly CancellationTokenSource _lifetime = new();

    /// <param name="rootDirectory">Cache root directory, usually <see cref="AppPaths.FileCache"/></param>
    /// <param name="timeProvider">Time source</param>
    /// <param name="logger">Log</param>
    public FileCache(string rootDirectory, TimeProvider? timeProvider = null, ILogger<FileCache>? logger = null)
    {
        _root = Path.GetFullPath(rootDirectory);
        _time = timeProvider ?? TimeProvider.System;
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>
    /// Cache root directory
    /// </summary>
    public string RootDirectory => _root;

    /// <summary>
    /// Partitioned disk directory
    /// </summary>
    public string GetPartitionDirectory(CachePartition partition) => Path.Combine(_root, partition.Id);

    /// <summary>
    /// Disk file for entries. MD5 is only used to generate file names and is not used for security purposes.
    /// </summary>
    internal string GetFilePath(CachePartition partition, string key) =>
        Path.Combine(GetPartitionDirectory(partition), MD5Helper.ComputeMD5(key) + ".bin");

    /// <inheritdoc />
    public Task<byte[]?> GetOrAddBytesAsync(CachePartition partition, string key,
        Func<CancellationToken, Task<byte[]?>> factory, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var memoryKey = GetMemoryKey(partition, key);
        if (_memory.TryGetValue(memoryKey, out MemoryEntry? cached) && cached is not null)
        {
            if (cached.ExpiresAt > _time.GetUtcNow())
            {
                return Task.FromResult<byte[]?>(cached.Bytes);
            }

            _memory.Remove(memoryKey);
        }

        // Execute in the thread pool to prevent the caller on the interface thread from reading the disk synchronously
        var load = _inflight.GetOrAdd(memoryKey, _ => new Lazy<Task<byte[]?>>(
            () => Task.Run(() => LoadAsync(partition, key, memoryKey, factory))));
        return load.Value.WaitAsync(ct);
    }

    /// <inheritdoc />
    public void Remove(CachePartition partition, string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        _memory.Remove(GetMemoryKey(partition, key));
        TryDelete(GetFilePath(partition, key));
    }

    /// <inheritdoc />
    public void RetainOnly(CachePartition partition, IReadOnlyCollection<string> keys)
    {
        var directory = GetPartitionDirectory(partition);
        if (!Directory.Exists(directory))
        {
            return;
        }

        var keep = keys.Where(key => !string.IsNullOrWhiteSpace(key))
            .Select(key => MD5Helper.ComputeMD5(key) + ".bin")
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var file in Directory.EnumerateFiles(directory, "*.bin"))
            {
                if (!keep.Contains(Path.GetFileName(file)))
                {
                    TryDelete(file);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug(e, "Clean cache partition {Partition} failed", partition.Id);
        }

        // Deleted entries in the memory layer are retained at most until sliding expiration, and are not searched one by one here.
    }

    /// <summary>
    /// Clear the memory layer. Called after the partition is cleaned up in the storage space window, subsequent reads will go to the disk or factory again.
    /// </summary>
    public void ClearMemory() => _memory.Clear();

    /// <summary>
    /// Read the disk, call factory and write when there is a miss; the content is small enough and put into the memory layer
    /// </summary>
    private async Task<byte[]?> LoadAsync(CachePartition partition, string key, string memoryKey,
        Func<CancellationToken, Task<byte[]?>> factory)
    {
        try
        {
            var path = GetFilePath(partition, key);
            var bytes = TryRead(path, partition.Ttl, out var expiresAt);
            if (bytes is null)
            {
                bytes = await factory(_lifetime.Token).ConfigureAwait(false);
                if (bytes is not { Length: > 0 })
                {
                    return null;
                }

                TryWrite(path, bytes);
                expiresAt = _time.GetUtcNow() + partition.Ttl;
            }

            Remember(memoryKey, bytes, expiresAt);
            return bytes;
        }
        finally
        {
            _inflight.TryRemove(memoryKey, out _);
        }
    }

    /// <summary>
    /// Read unexpired disk entries; expired or damaged files are deleted and treated as misses when occupied.
    /// </summary>
    /// <param name="path">entry file</param>
    /// <param name="ttl">Validity period</param>
    /// <param name="expiresAt">Entry expiration time</param>
    private byte[]? TryRead(string path, TimeSpan ttl, out DateTimeOffset expiresAt)
    {
        expiresAt = default;
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var lastWrite = new DateTimeOffset(File.GetLastWriteTimeUtc(path), TimeSpan.Zero);
            expiresAt = lastWrite + ttl;
            if (expiresAt <= _time.GetUtcNow())
            {
                TryDelete(path);
                return null;
            }

            var bytes = File.ReadAllBytes(path);
            if (bytes.Length > 0)
            {
                return bytes;
            }

            TryDelete(path);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug(e, "Failed to read cache file: {Path}", path);
            return null;
        }
    }

    /// <summary>
    /// Atomic writing of disk entries, the last write time is taken from <see cref="_time"/>; failure is only logged, and the content is still returned to the caller
    /// </summary>
    private void TryWrite(string path, byte[] bytes)
    {
        try
        {
            AtomicFile.WriteAllBytes(path, bytes);
            File.SetLastWriteTimeUtc(path, _time.GetUtcNow().UtcDateTime);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug(e, "Failed to write cache file: {Path}", path);
        }
    }

    /// <summary>
    /// Small entries are put into the memory layer and expire at the same time as the disk entries.
    /// </summary>
    private void Remember(string memoryKey, byte[] bytes, DateTimeOffset expiresAt)
    {
        var remaining = expiresAt - _time.GetUtcNow();
        if (bytes.Length >= MemoryEntryLimitBytes || remaining <= TimeSpan.Zero)
        {
            return;
        }

        // The memory layer uses the system clock, and the expiration time is saved separately. When reading, it is judged by _time. The validity period of the two layers is the same.
        _memory.Set(memoryKey, new MemoryEntry(bytes, expiresAt), new MemoryCacheEntryOptions
        {
            Size = bytes.Length,
            SlidingExpiration = MemorySlidingExpiration,
            AbsoluteExpirationRelativeToNow = remaining,
        });
    }

    /// <summary>
    /// memory layer entry
    /// </summary>
    /// <param name="Bytes">Content</param>
    /// <param name="ExpiresAt">Same expiration time as disk entry </param>
    private sealed record MemoryEntry(byte[] Bytes, DateTimeOffset ExpiresAt);

    /// <summary>
    /// memory layer keys
    /// </summary>
    private static string GetMemoryKey(CachePartition partition, string key) => partition.Id + "\n" + key;

    /// <summary>
    /// Delete the file, ignored on failure (may be being read by another instance)
    /// </summary>
    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <inheritdoc />
    public IEnumerable<StorageArea> GetAreas()
    {
        var areas = CachePartitions.All.Select(partition => new StorageArea(
            $"cache:{partition.Id}", partition.DisplayName, StorageGroup.Cache, [GetPartitionDirectory(partition)])
        {
            Description = partition.Description,
            CleanupEffect = partition.CleanupEffect,
            CleanupAsync = ct => CleanupAsync(GetPartitionDirectory(partition), ct),
        }).ToList();

        // Partition directories that no longer exist in the code (remaining after the function was offline) will only be displayed when they exist; cache maintenance will also delete them regularly.
        var unused = ListUnusedEntries();
        if (unused.Count > 0)
        {
            areas.Add(new StorageArea("cache:unused", "Cache no longer in use", StorageGroup.Cache, unused)
            {
                Description = "Cache files left behind by old features",
                CleanupEffect = "Does not affect existing functionality",
            });
        }

        return areas;
    }

    /// <summary>
    /// Clean a partition: first clear the memory layer, then delete the disk files, skip the files in use
    /// </summary>
    private Task<StorageCleanupResult> CleanupAsync(string directory, CancellationToken ct) => Task.Run(() =>
    {
        ClearMemory();
        return StorageFileOperations.Clear(directory, ct);
    }, ct);

    /// <summary>
    /// Files and directories in the root directory that do not belong to any partition, excluding maintenance record files
    /// </summary>
    internal IReadOnlyList<string> ListUnusedEntries()
    {
        var known = CachePartitions.All.Select(partition => partition.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        known.Add(CacheMaintenanceService.StateFileName);
        try
        {
            return Directory.Exists(_root)
                ? Directory.GetFileSystemEntries(_root).Where(path => !known.Contains(Path.GetFileName(path))).ToList()
                : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _lifetime.Cancel();
        _lifetime.Dispose();
        _memory.Dispose();
    }
}
