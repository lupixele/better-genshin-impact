using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Infrastructure.Storage;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Infrastructure.Temp;

/// <summary>
/// Temporary file service. Each process has a directory (instance type-process number) under Data/Temp, and the directory is divided by category;
/// During the lifetime of the process, the lease file in the directory is opened exclusively, and other processes use this to determine whether the directory is still in use.
/// When the process exits, its own directory is deleted; the directory left behind by the process ending abnormally will be recycled by any instance started later.
/// </summary>
public sealed class TempFileService : ITempFileService, IStorageAreaProvider, IHostedService, IDisposable
{
    /// <summary>
    /// lease file name
    /// </summary>
    private const string LeaseFileName = ".lease";

    /// <summary>
    /// How long after a directory without a lease file is created is considered legacy to avoid accidentally deleting directories that have just been created by other processes and have not yet been locked.
    /// </summary>
    private static readonly TimeSpan LeaselessGracePeriod = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Directory name of this process (instance type-process number)
    /// </summary>
    private readonly string _processDirectoryName;

    /// <summary>
    /// log
    /// </summary>
    private readonly ILogger<TempFileService> _logger;

    /// <summary>
    /// Initialization and release of protected process directories
    /// </summary>
    private readonly object _lock = new();

    /// <summary>
    /// The scope directory being used by this process, skipped when cleaning categories
    /// </summary>
    private readonly ConcurrentDictionary<string, byte> _activeScopes = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Cancel legacy directory recycling when stopping service
    /// </summary>
    private readonly CancellationTokenSource _recycleCts = new();

    /// <summary>
    /// Background task of recycling legacy directories
    /// </summary>
    private Task _recycleTask = Task.CompletedTask;

    /// <summary>
    /// The lease held by this process will be closed and deleted by the system when the process ends.
    /// </summary>
    private FileStream? _lease;

    /// <summary>
    /// Has the process directory been created?
    /// </summary>
    private bool _initialized;

    /// <summary>
    /// Whether it has been released (the program is exiting)
    /// </summary>
    private bool _released;

    /// <param name="processDirectoryName">The directory name of this process, such as primary-12345</param>
    /// <param name="logger">Log</param>
    public TempFileService(string processDirectoryName, ILogger<TempFileService> logger)
    {
        if (!SafePath.IsSafeRelativePath(processDirectoryName) || processDirectoryName.IndexOfAny(['/', '\\']) >= 0)
        {
            throw new ArgumentException($"The process temporary directory name is illegal: {processDirectoryName}", nameof(processDirectoryName));
        }

        _processDirectoryName = processDirectoryName;
        _logger = logger;
    }

    /// <summary>
    /// Temporary directory for this process
    /// </summary>
    private string ProcessDirectory => Path.Combine(AppPaths.Temp, _processDirectoryName);

    /// <inheritdoc />
    public TempScope CreateScope(TempCategory category)
    {
        var directory = Path.Combine(EnsureCategoryDirectory(category), $"{DateTime.Now:yyyyMMdd-HHmmss}-{ShortId.Create(null, 8)}");
        Directory.CreateDirectory(directory);
        _activeScopes[directory] = 0;
        return new TempScope(directory, ReleaseScope);
    }

    /// <inheritdoc />
    public string CreateFilePath(TempCategory category, string extension)
    {
        if (extension.Length > 0 && !extension.StartsWith('.'))
        {
            extension = "." + extension;
        }

        if (extension.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new ArgumentException($"Invalid extension: {extension}", nameof(extension));
        }

        return Path.Combine(EnsureCategoryDirectory(category), ShortId.Create(null) + extension);
    }

    /// <inheritdoc />
    public Task<StorageCleanupResult> CleanupAsync(TempCategory category, CancellationToken ct) =>
        Task.Run(() => CleanupCategory(category, ct), ct);

    /// <inheritdoc />
    public IEnumerable<StorageArea> GetAreas()
    {
        var processDirectories = ListProcessDirectories();
        return TempCategories.All.Select(category => new StorageArea(
            $"temp:{category.Id}",
            category.DisplayName,
            StorageGroup.Temp,
            processDirectories.Select(directory => Path.Combine(directory, category.Id)).Where(Directory.Exists).ToList())
        {
            Description = "Temporary files generated while the program is running are automatically deleted when exiting",
            CleanupEffect = "Files in use will be skipped",
            CleanupAsync = ct => CleanupAsync(category, ct),
        }).ToList();
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        // First, let the directory and lease of this process be ready, and then recycle the directories left by other terminated processes in the background.
        EnsureProcessDirectory();
        _recycleTask = Task.Run(() => RecycleAbandonedDirectories(_recycleCts.Token), CancellationToken.None);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _recycleCts.CancelAsync();
        try
        {
            await _recycleTask.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
        }

        Release();
    }

    /// <summary>
    /// When the host does not stop normally, the process directory is completely deleted during the container release phase.
    /// </summary>
    public void Dispose()
    {
        _recycleCts.Cancel();
        Release();
    }

    /// <summary>
    /// Ensures that the process directory exists and holds a lease; returns the directory path
    /// </summary>
    private string EnsureProcessDirectory()
    {
        lock (_lock)
        {
            var directory = ProcessDirectory;
            if (!_initialized && !_released)
            {
                // The directory with the same name can only come from a process with the same process number that has ended. Delete it as a whole first and then rebuild it.
                StorageFileOperations.DeletePath(directory);
                Directory.CreateDirectory(directory);
                try
                {
                    // Whether the process exits normally or is terminated, the system will close the handle and delete the lease file.
                    _lease = new FileStream(Path.Combine(directory, LeaseFileName), FileMode.OpenOrCreate,
                        FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // The directory can still be used when the lease is not obtained, but it may be reclaimed by other instances as a legacy directory after one minute.
                    _logger.LogWarning(e, "Unable to create temporary directory lease: {Directory}", directory);
                }

                _initialized = true;
            }

            // If there are still calls after exiting, only the directory will be created and no longer locked. It will be recycled next time it is started.
            return directory;
        }
    }

    /// <summary>
    /// Make sure the category directory exists; return the directory path
    /// </summary>
    private string EnsureCategoryDirectory(TempCategory category)
    {
        var directory = Path.Combine(EnsureProcessDirectory(), category.Id);
        Directory.CreateDirectory(directory);
        return directory;
    }

    /// <summary>
    /// Delete the directory and unregister it when the scope is released
    /// </summary>
    private void ReleaseScope(TempScope scope)
    {
        var result = StorageFileOperations.DeletePath(scope.DirectoryPath);
        _activeScopes.TryRemove(scope.DirectoryPath, out _);
        if (result.SkippedFiles > 0)
        {
            _logger.LogWarning("There are {SkippedFiles} files in the temporary directory {Directory} that cannot be deleted and will be recycled at exit or next startup.",
                scope.DirectoryPath, result.SkippedFiles);
        }
    }

    /// <summary>
    /// Release the lease and delete the process directory, only execute once
    /// </summary>
    private void Release()
    {
        lock (_lock)
        {
            if (_released)
            {
                return;
            }

            _released = true;
            _lease?.Dispose();
            _lease = null;
            if (!_initialized)
            {
                return;
            }

            var result = StorageFileOperations.DeletePath(ProcessDirectory);
            if (result.SkippedFiles > 0)
            {
                _logger.LogDebug("There are {SkippedFiles} temporary files that cannot be deleted when exiting. Recycling will be started next time.", result.SkippedFiles);
            }
        }
    }

    /// <summary>
    /// Clean up a category: this process skips the scope in use; the terminated process is directly deleted; other running instances are counted as skipped
    /// </summary>
    private StorageCleanupResult CleanupCategory(TempCategory category, CancellationToken ct)
    {
        var result = StorageCleanupResult.Empty;
        foreach (var processDirectory in ListProcessDirectories())
        {
            ct.ThrowIfCancellationRequested();
            var categoryDirectory = Path.Combine(processDirectory, category.Id);
            if (!Directory.Exists(categoryDirectory))
            {
                continue;
            }

            if (IsOwnDirectory(processDirectory))
            {
                foreach (var entry in ListEntries(categoryDirectory))
                {
                    result = result.Add(_activeScopes.ContainsKey(entry)
                        ? new StorageCleanupResult(0, 1, false)
                        : StorageFileOperations.DeletePath(entry, ct));
                }
            }
            else if (IsAbandoned(processDirectory))
            {
                result = result.Add(StorageFileOperations.DeletePath(categoryDirectory, ct));
            }
            else
            {
                // Files from other running instances may be in use
                result = result.Add(new StorageCleanupResult(0, ListEntries(categoryDirectory).Length, false));
            }
        }

        return result;
    }

    /// <summary>
    /// Recycle directories left behind by terminated processes
    /// </summary>
    private void RecycleAbandonedDirectories(CancellationToken ct)
    {
        try
        {
            foreach (var directory in ListProcessDirectories())
            {
                ct.ThrowIfCancellationRequested();
                if (IsOwnDirectory(directory) || !IsAbandoned(directory))
                {
                    continue;
                }

                var result = StorageFileOperations.DeletePath(directory, ct);
                _logger.LogDebug("Recycled legacy temporary directory {Directory}: freed {FreedBytes} bytes, skipped {SkippedFiles} files",
                    Path.GetFileName(directory), result.FreedBytes, result.SkippedFiles);
            }
        }
        catch (OperationCanceledException)
        {
            // Abort when the program exits and continue next time it is started.
        }
        catch (Exception e)
        {
            _logger.LogWarning(e, "Failed to recycle legacy temporary directory");
        }
    }

    /// <summary>
    /// Determine whether the directory of other processes is no longer in use: the lease file can be opened exclusively, or there is no lease and the grace period has expired
    /// </summary>
    private static bool IsAbandoned(string processDirectory)
    {
        var leasePath = Path.Combine(processDirectory, LeaseFileName);
        try
        {
            if (!File.Exists(leasePath))
            {
                return DateTime.UtcNow - Directory.GetCreationTimeUtc(processDirectory) > LeaselessGracePeriod;
            }

            using var probe = new FileStream(leasePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // If it cannot be opened, it means that the process still holds the lease.
            return false;
        }
    }

    /// <summary>
    /// Is it the directory of this process?
    /// </summary>
    private bool IsOwnDirectory(string processDirectory) =>
        string.Equals(Path.GetFileName(processDirectory), _processDirectoryName, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// List the process directories under Data/Temp; return empty if inaccessible
    /// </summary>
    private static string[] ListProcessDirectories()
    {
        try
        {
            return Directory.Exists(AppPaths.Temp) ? Directory.GetDirectories(AppPaths.Temp) : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>
    /// List files and subdirectories under a directory; returns empty if inaccessible
    /// </summary>
    private static string[] ListEntries(string directory)
    {
        try
        {
            return Directory.GetFileSystemEntries(directory);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
