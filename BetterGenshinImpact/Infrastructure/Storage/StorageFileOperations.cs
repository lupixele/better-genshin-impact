using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace BetterGenshinImpact.Infrastructure.Storage;

/// <summary>
/// File operations for storage cleaning: size statistics, best-effort deletion.
/// Files that are occupied or have no permissions are skipped and counted, and no IO exception is thrown; symbolic links and directory connections are not entered, and only the links themselves are deleted.
/// </summary>
internal static class StorageFileOperations
{
    /// <summary>
    /// Counts the number of bytes occupied by a file or directory; it is 0 if it does not exist, and the inaccessible parts are ignored.
    /// </summary>
    public static long Measure(string path, CancellationToken ct = default)
    {
        if (File.Exists(path))
        {
            return TryGetLength(new FileInfo(path));
        }

        if (!Directory.Exists(path))
        {
            return 0;
        }

        long total = 0;
        var pending = new Stack<DirectoryInfo>();
        pending.Push(new DirectoryInfo(path));
        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            foreach (var entry in TryGetEntries(pending.Pop()) ?? [])
            {
                // The content pointed to by the link does not belong to this area
                if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    continue;
                }

                if (entry is DirectoryInfo subDirectory)
                {
                    pending.Push(subDirectory);
                }
                else if (entry is FileInfo file)
                {
                    total += TryGetLength(file);
                }
            }
        }

        return total;
    }

    /// <summary>
    /// Clear the area path: files are deleted directly, directories are deleted but all contents are retained but the directory itself is retained.
    /// </summary>
    public static StorageCleanupResult Clear(string path, CancellationToken ct = default)
    {
        if (File.Exists(path))
        {
            return DeleteFile(new FileInfo(path));
        }

        return Directory.Exists(path)
            ? DeleteContents(new DirectoryInfo(path), ct)
            : StorageCleanupResult.Empty;
    }

    /// <summary>
    /// Delete a file or entire directory (including read-only files); considered successful if it does not exist
    /// </summary>
    public static StorageCleanupResult DeletePath(string path, CancellationToken ct = default)
    {
        if (File.Exists(path))
        {
            return DeleteFile(new FileInfo(path));
        }

        return Directory.Exists(path)
            ? DeleteDirectory(new DirectoryInfo(path), ct)
            : StorageCleanupResult.Empty;
    }

    /// <summary>
    /// Delete the directory and its contents; retain the directory if content deletion fails
    /// </summary>
    private static StorageCleanupResult DeleteDirectory(DirectoryInfo directory, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        // The link only deletes itself and does not enter the target directory.
        if (directory.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            return TryDelete(directory.Delete) ? StorageCleanupResult.Empty : new StorageCleanupResult(0, 1, false);
        }

        var result = DeleteContents(directory, ct);
        if (result.SkippedFiles > 0)
        {
            return result;
        }

        var deleted = TryDelete(() =>
        {
            if (directory.Attributes.HasFlag(FileAttributes.ReadOnly))
            {
                directory.Attributes &= ~FileAttributes.ReadOnly;
            }

            directory.Delete();
        });
        return deleted ? result : result with { SkippedFiles = 1 };
    }

    /// <summary>
    /// Delete the entire contents of the directory
    /// </summary>
    private static StorageCleanupResult DeleteContents(DirectoryInfo directory, CancellationToken ct)
    {
        var entries = TryGetEntries(directory);
        if (entries is null)
        {
            return new StorageCleanupResult(0, 1, false);
        }

        var result = StorageCleanupResult.Empty;
        foreach (var entry in entries)
        {
            result = result.Add(entry is DirectoryInfo subDirectory
                ? DeleteDirectory(subDirectory, ct)
                : DeleteFile((FileInfo)entry));
        }

        return result;
    }

    /// <summary>
    /// Delete a single file, remove the read-only attribute and then delete it
    /// </summary>
    private static StorageCleanupResult DeleteFile(FileInfo file)
    {
        var length = TryGetLength(file);
        var deleted = TryDelete(() =>
        {
            if (file.IsReadOnly)
            {
                file.IsReadOnly = false;
            }

            file.Delete();
        });
        return deleted ? new StorageCleanupResult(length, 0, false) : new StorageCleanupResult(0, 1, false);
    }

    /// <summary>
    /// Execute deletion; the target no longer exists is considered a success, and it is considered a failure if it is occupied or has no permissions.
    /// </summary>
    private static bool TryDelete(Action delete)
    {
        try
        {
            delete();
            return true;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// List directory contents; returns null if inaccessible
    /// </summary>
    private static FileSystemInfo[]? TryGetEntries(DirectoryInfo directory)
    {
        try
        {
            return directory.GetFileSystemInfos();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Read the file length; 0 if the file has disappeared or is inaccessible
    /// </summary>
    private static long TryGetLength(FileInfo file)
    {
        try
        {
            return file.Length;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }
}
