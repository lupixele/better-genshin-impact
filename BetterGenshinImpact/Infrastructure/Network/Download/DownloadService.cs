using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Infrastructure.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace BetterGenshinImpact.Infrastructure.Network.Download;

/// <summary>
/// Implementation of download service. At the same time, it is the task list of the download center (<see cref="IDownloadMonitor"/>),
/// And register each download category as a storage area (see Section 7 of the design document). See DownloadService.Transfer.cs for transfer details
/// </summary>
public sealed partial class DownloadService : IDownloadService, IDownloadMonitor, IStorageAreaProvider
{
    /// <summary>
    /// The maximum number of tasks to be downloaded at the same time, and the rest will be queued
    /// </summary>
    private const int MaxConcurrentDownloads = 3;

    /// <summary>
    /// Download the dedicated client: no limit on total time, no automatic decompression
    /// </summary>
    private readonly HttpClient _client;

    /// <summary>
    /// Download root directory, subdirectory by category
    /// </summary>
    private readonly string _root;

    /// <summary>
    /// log
    /// </summary>
    private readonly ILogger _logger;

    /// <summary>
    /// Global download location
    /// </summary>
    private readonly SemaphoreSlim _slots = new(MaxConcurrentDownloads, MaxConcurrentDownloads);

    /// <summary>
    /// Mutex lock by file path: Multiple tasks at the same address are executed sequentially, and subsequent tasks reuse or resume the file of the previous task.
    /// </summary>
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _fileLocks = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Protect <see cref="_tasks"/>
    /// </summary>
    private readonly object _tasksLock = new();

    /// <summary>
    /// Tasks displayed in Download Center
    /// </summary>
    private readonly List<DownloadTask> _tasks = [];

    /// <param name="client">Download the client, usually <see cref="HttpClientNames.Download"/></param>
    /// <param name="rootDirectory">Download root directory, usually <see cref="AppPaths.Downloads"/></param>
    /// <param name="logger">Log</param>
    public DownloadService(HttpClient client, string rootDirectory, ILogger<DownloadService>? logger = null)
    {
        _client = client;
        _root = Path.GetFullPath(rootDirectory);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>
    /// The retry interval for retryable errors, the number of times is equal to the number of elements. Can be changed to zero interval during testing
    /// </summary>
    internal IReadOnlyList<TimeSpan> RetryDelays { get; init; } =
        [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15)];

    /// <inheritdoc />
    public event EventHandler? Changed;

    /// <inheritdoc />
    public IReadOnlyList<DownloadTask> Tasks
    {
        get
        {
            lock (_tasksLock)
            {
                return _tasks.ToArray();
            }
        }
    }

    /// <inheritdoc />
    public string GetDirectory(DownloadCategory category) => Path.Combine(_root, category.Id);

    /// <inheritdoc />
    public DownloadTask Start(DownloadRequest request, CancellationToken ct = default)
    {
        Validate(request);
        var task = new DownloadTask(request, ct);
        if (request.ShowInDownloadCenter)
        {
            lock (_tasksLock)
            {
                _tasks.Add(task);
            }
        }

        Launch(task);
        return task;
    }

    /// <inheritdoc />
    public DownloadTask Retry(Guid id)
    {
        DownloadTask task;
        lock (_tasksLock)
        {
            var index = _tasks.FindIndex(item => item.Id == id);
            if (index < 0)
            {
                throw new InvalidOperationException("The download task does not exist.");
            }

            var previous = _tasks[index];
            if (!previous.Progress.IsFinished || previous.Request.Origin is not null)
            {
                throw new InvalidOperationException("The download cannot be retried in Download Center.");
            }

            // Retried tasks no longer follow the cancellation token of the original caller and can only be canceled in the Download Center
            task = new DownloadTask(previous.Request, CancellationToken.None);
            _tasks[index] = task;
        }

        Launch(task);
        return task;
    }

    /// <inheritdoc />
    public void ClearFinished()
    {
        lock (_tasksLock)
        {
            _tasks.RemoveAll(task => task.Progress.IsFinished);
        }

        RaiseChanged();
    }

    /// <summary>
    /// Execute tasks in the background and notify the download center
    /// </summary>
    private void Launch(DownloadTask task)
    {
        _ = Task.Run(() => RunAsync(task));
        if (task.Request.ShowInDownloadCenter)
        {
            RaiseChanged();
        }
    }

    /// <summary>
    /// Notify the download center to refresh; subscriber exceptions cannot affect downloads
    /// </summary>
    private void RaiseChanged()
    {
        try
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception e)
        {
            _logger.LogWarning(e, "Download center refresh failed");
        }
    }

    /// <summary>
    /// Perform a task: wait for the file lock and download location, download and verify, and finally move to the target location
    /// </summary>
    private async Task RunAsync(DownloadTask task)
    {
        var request = task.Request;
        var ct = task.Token;
        var directory = GetDirectory(request.Category);
        var filePath = Path.Combine(directory, GetFileName(request.Url));
        var fileLock = _fileLocks.GetOrAdd(filePath, _ => new SemaphoreSlim(1, 1));
        var fileLockTaken = false;
        var slotTaken = false;
        try
        {
            // Get the file lock first and then the download location to avoid waiting for tasks for the same file to occupy the download location.
            await fileLock.WaitAsync(ct).ConfigureAwait(false);
            fileLockTaken = true;
            await _slots.WaitAsync(ct).ConfigureAwait(false);
            slotTaken = true;

            Directory.CreateDirectory(directory);
            var downloaded = await DownloadToFileAsync(task, filePath, ct).ConfigureAwait(false);
            var result = MoveToDestination(downloaded, request.DestinationPath);
            var size = new FileInfo(result).Length;
            task.Complete(result, new DownloadProgress(DownloadState.Completed, size, size, 0));
            _logger.LogInformation("Download completed: {Name} ({Host}), {Megabytes:F1} MB", request.DisplayName, request.Url.Host, size / 1048576d);
        }
        catch (OperationCanceledException e) when (ct.IsCancellationRequested)
        {
            var last = task.Progress;
            task.Fail(e, new DownloadProgress(DownloadState.Canceled, last.ReceivedBytes, last.TotalBytes, 0));
            _logger.LogInformation("Download canceled: {Name}", request.DisplayName);
        }
        catch (Exception e)
        {
            var last = task.Progress;
            var reason = e.Message;
            task.Fail(WithDisplayName(e, request.DisplayName),
                new DownloadProgress(DownloadState.Failed, last.ReceivedBytes, last.TotalBytes, 0, reason));
            _logger.LogWarning(e, "Download failed: {Name} ({Host})", request.DisplayName, request.Url.Host);
        }
        finally
        {
            if (slotTaken)
            {
                _slots.Release();
            }

            if (fileLockTaken)
            {
                fileLock.Release();
            }
        }

        if (request.ShowInDownloadCenter)
        {
            RaiseChanged();
        }
    }

    /// <summary>
    /// Update task progress; notify the download center when status changes
    /// </summary>
    private void Report(DownloadTask task, DownloadProgress progress)
    {
        var stateChanged = task.Progress.State != progress.State;
        task.Report(progress);
        if (stateChanged && task.Request.ShowInDownloadCenter)
        {
            RaiseChanged();
        }
    }

    /// <summary>
    /// Add the download name to the exception seen by the caller and retain the exception type (the runtime installation deletes the damaged package based on InvalidDataException)
    /// </summary>
    private static Exception WithDisplayName(Exception e, string displayName)
    {
        var message = $"{displayName}：{e.Message}";
        return e switch
        {
            InvalidDataException => new InvalidDataException(message, e),
            HttpRequestException http => new HttpRequestException(message, e, http.StatusCode),
            UnauthorizedAccessException => new UnauthorizedAccessException(message, e),
            IOException => new IOException(message, e),
            _ => new InvalidOperationException(message, e),
        };
    }

    /// <summary>
    /// Download file name: SHA256 of the address, plus the extension from the address path. Do not use the file name returned by the server
    /// </summary>
    internal static string GetFileName(Uri url)
    {
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url.AbsoluteUri)));
        var extension = Path.GetExtension(url.AbsolutePath);
        var safeExtension = extension.Length is >= 2 and <= 9 && extension.Skip(1).All(char.IsAsciiLetterOrDigit);
        return safeExtension ? key + extension.ToLowerInvariant() : key;
    }

    /// <summary>
    /// Move to the target path if specified, otherwise stay in the download directory. File.Move allows cross-partition (copy then delete) on Windows
    /// </summary>
    private static string MoveToDestination(string path, string? destination)
    {
        if (destination is null)
        {
            return path;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.Move(path, destination, true);
        return destination;
    }

    /// <summary>
    /// Verification request: address, directory name, target path and hash format
    /// </summary>
    private static void Validate(DownloadRequest request)
    {
        if (!request.Url.IsAbsoluteUri || request.Url.Scheme is not ("http" or "https")
            || request.Mirrors.Any(mirror => !mirror.IsAbsoluteUri || mirror.Scheme is not ("http" or "https")))
        {
            throw new ArgumentException("The download address only supports http and https.", nameof(request));
        }

        if (!SafePath.IsSafeRelativePath(request.Category.Id) || request.Category.Id.IndexOfAny(['/', '\\']) >= 0)
        {
            throw new ArgumentException($"Invalid download category name: {request.Category.Id}", nameof(request));
        }

        if (request.DestinationPath is { } destination
            && (!Path.IsPathFullyQualified(destination) || !SafePath.IsUnder(Global.StartUpPath, destination)))
        {
            throw new ArgumentException($"The download target path must be located in the program directory: {destination}", nameof(request));
        }

        if (request.MaxBytes <= 0)
        {
            throw new ArgumentException("Maximum download size must be greater than 0.", nameof(request));
        }

        if (request.ExpectedHash is { } hash)
        {
            _ = DecodeHash(hash);
        }
    }

    /// <summary>
    /// Parse expected hash: parse in hexadecimal if the length matches hexadecimal, otherwise parse in Base64 (NuGet uses Base64)
    /// </summary>
    /// <exception cref="ArgumentException">The algorithm is not supported or the hash value cannot be parsed</exception>
    private static (HashAlgorithmName Algorithm, byte[] Value) DecodeHash(DownloadHash hash)
    {
        var (algorithm, size) = hash.Algorithm.ToUpperInvariant() switch
        {
            "SHA256" => (HashAlgorithmName.SHA256, 32),
            "SHA512" => (HashAlgorithmName.SHA512, 64),
            _ => throw new ArgumentException($"Unsupported hash algorithm: {hash.Algorithm}", nameof(hash)),
        };
        try
        {
            var value = hash.Value.Length == size * 2 && hash.Value.All(Uri.IsHexDigit)
                ? Convert.FromHexString(hash.Value)
                : Convert.FromBase64String(hash.Value);
            return value.Length == size ? (algorithm, value) : throw new FormatException();
        }
        catch (FormatException e)
        {
            throw new ArgumentException($"Invalid hash format: {hash.Value}", nameof(hash), e);
        }
    }

    /// <inheritdoc />
    public IEnumerable<StorageArea> GetAreas()
    {
        var areas = new List<StorageArea>();
        foreach (var category in DownloadCategories.All)
        {
            var directory = GetDirectory(category);
            var partialCount = CountPartialFiles(directory);
            areas.Add(new StorageArea($"download:{category.Id}", category.DisplayName, StorageGroup.Download, [directory])
            {
                Description = partialCount > 0
                    ? $"Contains {partialCount} incomplete downloads, ready to continue. {category.Description}"
                    : category.Description,
                CleanupEffect = partialCount > 0
                    ? "Unfinished downloads need to be downloaded again from the beginning, and files being downloaded will be skipped."
                    : "Redownload if needed",
            });
        }

        // Category directories that no longer exist in the code (remaining after the function was offline) will only be displayed when they exist.
        var known = DownloadCategories.All.Select(category => category.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unused = ListEntries(_root).Where(path => !known.Contains(Path.GetFileName(path))).ToList();
        if (unused.Count > 0)
        {
            areas.Add(new StorageArea("download:unused", "Downloads no longer in use", StorageGroup.Download, unused)
            {
                Description = "Download files left behind by old features",
                CleanupEffect = "Does not affect existing functionality",
            });
        }

        return areas;
    }

    /// <summary>
    /// Counts the number of outstanding downloads in the directory; 0 if the directory does not exist or is inaccessible
    /// </summary>
    private static int CountPartialFiles(string directory)
    {
        try
        {
            return Directory.Exists(directory) ? Directory.EnumerateFiles(directory, "*.part").Count() : 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    /// <summary>
    /// List files and subdirectories under a directory; empty if the directory does not exist or is inaccessible
    /// </summary>
    private static IEnumerable<string> ListEntries(string directory)
    {
        try
        {
            return Directory.Exists(directory) ? Directory.GetFileSystemEntries(directory) : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
