using BetterGenshinImpact.Infrastructure.Storage;
using BetterGenshinImpact.Infrastructure.WebView;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace BetterGenshinImpact.Service.Instance;

/// <summary>
/// Verification and storage of Yuanshen web version instance names.
/// <para>
/// Each instance corresponds to a directory with the same name under <see cref="Root"/>. The directory itself is the only storage for the instance name and serves as the WebView2 user data directory for the instance.
/// Only one instance with the same name can run at a time, guaranteed by a named mutex (the holder is the web version instance process, see InstanceBootstrap).
/// </para>
/// </summary>
public sealed class WebViewInstanceStore
{
    public const int MaxNameLength = 32;

    private static readonly char[] InvalidNameChars = ['\\', '/', ':', '*', '?', '"', '<', '>', '|'];

    private static readonly HashSet<string> ReservedNames = new(
        new[] { "CON", "PRN", "AUX", "NUL" }
            .Concat(Enumerable.Range(1, 9).Select(i => $"COM{i}"))
            .Concat(Enumerable.Range(1, 9).Select(i => $"LPT{i}")),
        StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The data root directory of all web version instances is <c>Data/WebView2/CloudGame</c>.
    /// It is separated from the environment directory <c>Data/WebView2/App</c> of the web page in the software, and the user data of each instance is independent of each other.
    /// </summary>
    public static string Root => AppPaths.WebViewCloudGame;

    /// <summary>
    /// Created instance names, sorted by name
    /// </summary>
    public IReadOnlyList<string> List()
    {
        if (!Directory.Exists(Root))
        {
            return [];
        }

        return Directory.EnumerateDirectories(Root)
            .Select(Path.GetFileName)
            .Where(name => name is not null && TryNormalizeName(name, out _, out _))
            .Cast<string>()
            .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public bool Exists(string name) =>
        List().Any(existing => string.Equals(existing, name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Create a new instance directory. Throws <see cref="ArgumentException"/> when the name is illegal or already exists, with the reason
    /// </summary>
    /// <returns>Normalized instance name</returns>
    public string Create(string name)
    {
        if (!TryNormalizeName(name, out var normalized, out var error))
        {
            throw new ArgumentException(error, nameof(name));
        }

        if (Exists(normalized))
        {
            throw new ArgumentException($"Instance '{normalized}' already exists", nameof(name));
        }

        Directory.CreateDirectory(GetDataFolder(normalized));
        return normalized;
    }

    /// <summary>
    /// Delete the instance directory (including all WebView data such as login status). Throws <see cref="InvalidOperationException"/> while the instance is running
    /// </summary>
    public void Delete(string name)
    {
        if (!TryNormalizeName(name, out var normalized, out var error))
        {
            throw new ArgumentException(error, nameof(name));
        }

        if (IsRunning(normalized))
        {
            throw new InvalidOperationException($"Instance '{normalized}' is running and cannot be deleted");
        }

        var folder = GetDataFolder(normalized);
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>
    /// Clears the instance's web cache, preserving cookies and login status. Throws <see cref="InvalidOperationException"/> while the instance is running
    /// </summary>
    /// <returns>The number of bytes released and the number of files skipped due to being occupied</returns>
    public StorageCleanupResult ClearCache(string name)
    {
        if (!TryNormalizeName(name, out var normalized, out var error))
        {
            throw new ArgumentException(error, nameof(name));
        }

        if (IsRunning(normalized))
        {
            throw new InvalidOperationException($"Instance '{normalized}' is running, please close the instance first");
        }

        return GetCacheFolders(normalized).Aggregate(StorageCleanupResult.Empty,
            (total, folder) => total.Add(StorageFileOperations.Clear(folder)));
    }

    /// <summary>
    /// The web page cache directory of the instance, excluding login status and web page storage
    /// </summary>
    public static IReadOnlyList<string> GetCacheFolders(string name) =>
        WebViewDataFolders.GetCacheFolders(WebViewDataFolders.GetCloudGameProfileFolder(name));

    /// <summary>
    /// Whether the instance is running: The web version instance process always holds the instance name mutex after it is started.
    /// </summary>
    public static bool IsRunning(string name)
    {
        if (!Mutex.TryOpenExisting(MutexName(name), out var mutex))
        {
            return false;
        }

        mutex.Dispose();
        return true;
    }

    /// <summary>
    /// WebView2 user data directory for this instance
    /// </summary>
    public static string GetDataFolder(string name) => WebViewDataFolders.GetCloudGameFolder(name);

    /// <summary>
    /// Instance name mutex. Use hashing to avoid illegal characters and case differences; the Local namespace is the same as the Primary Windows Session
    /// </summary>
    public static string MutexName(string name)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(name.Trim().ToLowerInvariant()));
        return $@"Local\BetterGI.WebView.{Convert.ToHexString(bytes, 0, 8)}";
    }

    /// <summary>
    /// Verify instance name: 1~32 characters after removing leading and trailing blanks, excluding illegal path characters and control characters, not ending with ., and not a Windows reserved name
    /// </summary>
    public static bool TryNormalizeName(string? name, out string normalized, out string error)
    {
        normalized = name?.Trim() ?? string.Empty;
        error = string.Empty;

        if (normalized.Length == 0)
        {
            error = "Instance name cannot be empty";
        }
        else if (normalized.Length > MaxNameLength)
        {
            error = $"Instance name cannot exceed {MaxNameLength} characters";
        }
        else if (normalized.IndexOfAny(InvalidNameChars) >= 0 || normalized.Any(char.IsControl))
        {
            error = "实例名不能包含 \\ / : * ? \" < > | 或控制字符";
        }
        else if (normalized.EndsWith('.'))
        {
            error = "Instance name cannot end with .";
        }
        else if (ReservedNames.Contains(normalized.Split('.')[0]))
        {
            error = $"'{normalized}' is a Windows reserved name and cannot be used as an instance name.";
        }

        return error.Length == 0;
    }
}
