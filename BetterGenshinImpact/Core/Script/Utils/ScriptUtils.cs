using System;
using System.IO;
using System.Linq;

namespace BetterGenshinImpact.Core.Script.Utils;

public class ScriptUtils
{
    /// <summary>
    /// Normalize and validate a path.
    /// </summary>
    public static string NormalizePath(string root, string path)
    {
        // Check for empty string
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("File path cannot be empty");

        // Check for illegal filename characters
        var invalidChars = Path.GetInvalidFileNameChars();
        string fileName = Path.GetFileName(path);
        if (fileName.Any(c => invalidChars.Contains(c)))
        {
            throw new ArgumentException($"File path '{path}' contains illegal characters");
        }

        // replace separator
        path = path.Replace('\\', '/');

        // Combine and get absolute path
        var fullPath = Path.GetFullPath(Path.Combine(root, path));

        // Prevent cross-border access
        var normalizedRoot = Path.TrimEndingDirectorySeparator(root);
        if (!fullPath.Equals(normalizedRoot, StringComparison.OrdinalIgnoreCase)
            && !fullPath.StartsWith(normalizedRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"File path '{path}' is out of bounds access!");
        }

        return fullPath;
    }
}
