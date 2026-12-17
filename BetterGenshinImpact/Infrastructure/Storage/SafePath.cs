using System;
using System.IO;
using System.Linq;

namespace BetterGenshinImpact.Infrastructure.Storage;

/// <summary>
/// Path security verification: Prevent externally input relative paths from going beyond the specified root directory with the help of absolute paths or ..
/// </summary>
public static class SafePath
{
    /// <summary>
    /// Determine whether it is a safe relative path: not empty, not an absolute path, does not contain drive letters and illegal characters, and any section is not ".."
    /// </summary>
    /// <param name="relativePath">The relative path to be checked, the delimiter can be / or \</param>
    public static bool IsSafeRelativePath(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath)
            || Path.IsPathRooted(relativePath)
            || relativePath.Contains(':')
            || relativePath.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
        {
            return false;
        }

        var segments = relativePath.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        return segments.Length > 0 && !segments.Any(IsParentSegment);
    }

    /// <summary>
    /// Windows will remove the dots and spaces at the end of the path segment. "..", "...", etc. may be parsed as upper-level directories and uniformly regarded as upper-level directory segments.
    /// </summary>
    private static bool IsParentSegment(string segment)
    {
        var trimmed = segment.Trim();
        return trimmed.Length >= 2 && trimmed.All(c => c == '.');
    }

    /// <summary>
    /// Determine whether path is within root. Both are normalized to full paths before comparison, case-insensitive
    /// </summary>
    /// <param name="root">Root Directory</param>
    /// <param name="path">Path to be checked</param>
    /// Whether <param name="allowRoot">path is considered to be located in </param> when it is equal to root itself
    public static bool IsUnder(string root, string path, bool allowRoot = false)
    {
        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (fullPath.Equals(fullRoot, StringComparison.OrdinalIgnoreCase))
        {
            return allowRoot;
        }

        return fullPath.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Splice the relative path to the root directory and return the full path
    /// </summary>
    /// <param name="root">Root Directory</param>
    /// <param name="relativePath">Externally provided relative path</param>
    /// <exception cref="ArgumentException">The relative path is unsafe, or the splicing result exceeds the root directory</exception>
    public static string Combine(string root, string relativePath)
    {
        if (!IsSafeRelativePath(relativePath))
        {
            throw new ArgumentException($"Unsafe relative path: {relativePath}", nameof(relativePath));
        }

        var fullPath = Path.GetFullPath(Path.Combine(root, relativePath));
        if (!IsUnder(root, fullPath))
        {
            throw new ArgumentException($"Path exceeds directory {root}: {relativePath}", nameof(relativePath));
        }

        return fullPath;
    }
}
