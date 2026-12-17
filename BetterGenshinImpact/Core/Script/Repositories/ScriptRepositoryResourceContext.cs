using System;
using System.IO;
using System.Linq;

namespace BetterGenshinImpact.Core.Script.Repositories;

/// <summary>JS hosts internal resource reading context, and all route queries are fixed to the same warehouse version where the task has been confirmed. </summary>
public sealed class ScriptRepositoryResourceContext(ScriptRepositorySnapshot snapshot) : IDisposable
{
    /// <summary>The source read session owned by this execution. </summary>
    private readonly ScriptRepositorySnapshot _snapshot = snapshot;
    /// <summary>Serialize scripts to initiate native Git/Zip reads in parallel. </summary>
    private readonly object _gate = new();

    /// <summary>Map old User/AutoPathing relative paths to the pathing/ directory in the confirmed source. </summary>
    private static string Resolve(string path)
    {
        var relative = ScriptRepositorySnapshot.NormalizePath(path);
        return "repo/pathing" + (relative.Length == 0 ? "" : "/" + relative);
    }

    /// <summary>Read the route text from the confirmed source, explicitly fail if missing. </summary>
    public string ReadPathingText(string path) { lock (_gate) return _snapshot.ReadText(Resolve(path)); }
    /// <summary>Check the route file in the confirmed source. </summary>
    public bool IsPathingFile(string path) { lock (_gate) return _snapshot.FileExists(Resolve(path)); }
    /// <summary>Check the route directory in the confirmed source. </summary>
    public bool IsPathingDirectory(string path) { lock (_gate) return _snapshot.DirectoryExists(Resolve(path)); }
    /// <summary>Query the first-level files and directories of the directory and return the location relative to the pathing/ root directory. </summary>
    public string[] ReadPathingDirectory(string path)
    {
        lock (_gate)
        {
            var root = Resolve(path);
            if (!_snapshot.DirectoryExists(root)) throw new DirectoryNotFoundException("Route directory does not exist in source version:" + path);
            return _snapshot.EnumerateFiles(root).Select(entry =>
            {
                var suffix = entry.Path[(root.Length + 1)..];
                var slash = suffix.IndexOf('/');
                return (root + "/" + (slash < 0 ? suffix : suffix[..slash]))["repo/pathing/".Length..];
            }).Distinct(StringComparer.Ordinal).OrderBy(p => p, StringComparer.Ordinal).ToArray();
        }
    }

    /// <summary>The source session is released after all operations of the script exit. </summary>
    public void Dispose() { lock (_gate) _snapshot.Dispose(); }
}
