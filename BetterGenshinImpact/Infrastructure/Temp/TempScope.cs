using System;
using System.Threading;
using BetterGenshinImpact.Infrastructure.Storage;

namespace BetterGenshinImpact.Infrastructure.Temp;

/// <summary>
/// A one-time temporary directory, created by <see cref="ITempFileService.CreateScope"/> and deleted when released.
/// </summary>
public sealed class TempScope : IDisposable
{
    /// <summary>
    /// Callback when released, the directory is deleted and unregistered by the temporary file service
    /// </summary>
    private readonly Action<TempScope> _onDispose;

    /// <summary>
    /// Whether it has been released, ensuring that the callback is only executed once
    /// </summary>
    private int _disposed;

    /// <param name="directoryPath">Created temporary directory</param>
    /// <param name="onDispose">Callback when released </param>
    internal TempScope(string directoryPath, Action<TempScope> onDispose)
    {
        DirectoryPath = directoryPath;
        _onDispose = onDispose;
    }

    /// <summary>
    /// The full path to the temporary directory, which already exists when created
    /// </summary>
    public string DirectoryPath { get; }

    /// <summary>
    /// Returns the path within the directory
    /// </summary>
    /// <exception cref="ArgumentException">The relative path is an absolute path or exceeds the temporary directory</exception>
    public string GetPath(string relativePath) => SafePath.Combine(DirectoryPath, relativePath);

    /// <summary>
    /// Delete a directory (including read-only files). Failure will only record a warning and be recycled by the process exit or next startup.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _onDispose(this);
        }
    }
}
