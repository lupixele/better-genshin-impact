using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using BetterGenshinImpact.Helpers;
using LibGit2Sharp;

namespace BetterGenshinImpact.Core.Script.Repositories;

/// <summary>A fixed-version repository read session; Git and file-based repositories provide the same path semantics. </summary>
public sealed class ScriptRepositorySnapshot : IDisposable
{
    /// <summary>The current Git source, released with the read session. </summary>
    private readonly Repository? _repository;
    /// <summary>Fixed Git content tree, no longer reading the current HEAD. </summary>
    private readonly Tree? _tree;
    /// <summary>Git resources display submission time to avoid misleading users with epoch time. </summary>
    private readonly DateTime _commitTime;
    /// <summary>Immutable archives retained by resources, all released at the end of the session. </summary>
    private readonly List<ZipArchive> _scopeArchives = [];
    /// <summary>Archived file entries have been retained to avoid repeated scanning of the ZIP directory. </summary>
    private readonly Dictionary<string, ZipArchiveEntry> _retainedFiles = new(StringComparer.Ordinal);
    /// <summary>Archive explicitly reserved directories, including empty directories. </summary>
    private readonly HashSet<string> _retainedDirectories = new(StringComparer.Ordinal);
    /// <summary>Fixed list of current sources and content fingerprints in file format. </summary>
    private readonly IReadOnlyDictionary<string, (string PhysicalPath, string Hash, long Length, DateTime Modified)>? _sourceFiles;
    /// <summary>Read the text fingerprint on demand, and subsequent files read in the same session must be consistent. </summary>
    private readonly Dictionary<string, string> _observedFileHashes = new(StringComparer.Ordinal);
    /// <summary> Backfill the fingerprint of the read file to the origin service, without pre-reading the entire body for indexing. </summary>
    private readonly Action<string, long, long, string>? _recordFileHash;
    /// <summary>The current source session holds an update lock to avoid being reset or re-cloned when reading. </summary>
    private readonly IDisposable? _sourceAccess;
    /// <summary>The source commit or index file time to use when the time is missing from the list. </summary>
    public DateTime LastWriteTime => _commitTime;
    /// <summary>Source warehouse registration. </summary>
    public ScriptRepositoryRegistration Registration { get; }
    /// <summary>This is the fixed source version. </summary>
    public string Revision { get; }

    /// <summary>
    /// Open the retained source version: Find each range of the revision from retained.json in the warehouse archive directory, and open the corresponding archive block.
    /// Does not fall back to the latest version on failure.
    /// </summary>
    /// <param name="registration">Source warehouse registration</param>
    /// <param name="revision">Confirmed source revision</param>
    /// <param name="directory">Warehouse archive directory <c>Snapshots\&lt;Warehouse ID&gt;</c></param>
    internal ScriptRepositorySnapshot(ScriptRepositoryRegistration registration, string revision, string directory)
    {
        Registration = registration;
        Revision = revision;
        try
        {
            var index = ScriptRepositoryStore.ReadRetainedIndex(directory);
            if (!index.Revisions.TryGetValue(revision, out var scopes) || scopes.Count == 0)
                throw new IOException("The required repository version is not retained and cannot be replaced with the latest content.");
            foreach (var scope in scopes)
            {
                var root = NormalizePath(scope.Key);
                if (root.Length == 0 || root != scope.Key || !ShortId.IsMatch(scope.Value, "blk"))
                    throw new IOException("The resource archive index contains an invalid path or archive block.");
                var archive = ZipFile.OpenRead(System.IO.Path.Combine(directory, scope.Value + ".zip"));
                _scopeArchives.Add(archive);
                foreach (var entry in archive.Entries)
                {
                    var isDirectory = entry.FullName.EndsWith('/');
                    var path = NormalizePath(isDirectory ? entry.FullName.TrimEnd('/') : entry.FullName);
                    if (path != root && !path.StartsWith(root + "/", StringComparison.Ordinal))
                        throw new IOException("The archive exceeds the scope of the declared resource.");
                    if (isDirectory) _retainedDirectories.Add(path);
                    else _retainedFiles.TryAdd(path, entry);
                }
            }
        }
        catch { Dispose(); throw; }
    }

    /// <summary> Open a pinned commit directly; the source lock is taken over by the read session, and the Git object is not copied. </summary>
    internal ScriptRepositorySnapshot(ScriptRepositoryRegistration registration, Repository repository, Commit commit, IDisposable sourceAccess)
    {
        Registration = registration;
        Revision = commit.Sha;
        _repository = repository;
        _tree = commit.Tree;
        _commitTime = commit.Committer.When.UtcDateTime;
        _sourceAccess = sourceAccess;
    }

    /// <summary> Directly open a fixed list of file sources; the corresponding fingerprint will be reviewed each time the text is read. </summary>
    internal ScriptRepositorySnapshot(ScriptRepositoryRegistration registration, string revision,
        IReadOnlyDictionary<string, (string PhysicalPath, string Hash, long Length, DateTime Modified)> files,
        IDisposable sourceAccess, Action<string, long, long, string> recordFileHash)
    {
        Registration = registration;
        Revision = revision;
        _sourceFiles = files;
        _sourceAccess = sourceAccess;
        _recordFileHash = recordFileHash;
        _commitTime = files.TryGetValue("repo.json", out var index) ? index.Modified : DateTime.UnixEpoch;
    }

    /// <summary>Unify warehouse relative paths and reject Windows special paths, parent jumps and link escapes. </summary>
    public static string NormalizePath(string path)
    {
        if (path is null || path.Length > 2000 || System.IO.Path.IsPathRooted(path))
            throw new ArgumentException("The warehouse path must be a relative path.");
        path = path.Replace('\\', '/');
        while (path.StartsWith("./", StringComparison.Ordinal)) path = path[2..];
        if (path is "" or ".") return string.Empty;
        var segments = path.Split('/');
        if (segments.Any(part => part is "" or "." or ".." || part.EndsWith('.') || part.EndsWith(' ')
            || part.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0
            || System.Text.RegularExpressions.Regex.IsMatch(part, "^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\\.|$)",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase)))
            throw new ArgumentException("The repository path contains an unsafe or unextractable name.");
        return string.Join('/', segments);
    }

    /// <summary>Find paths in a fixed Git tree, disallowing reading content via symlinks. </summary>
    private TreeEntry? GetGitEntry(string path)
    {
        var entry = _tree?[path];
        if (entry?.Mode == Mode.SymbolicLink || entry?.Mode == Mode.GitLink)
            throw new IOException("Repository resources cannot be symbolic links or submodules.");
        return entry;
    }

    /// <summary> Check if a normal file in a fixed version exists. </summary>
    public bool FileExists(string path)
    {
        path = NormalizePath(path);
        if (_sourceFiles is not null) return _sourceFiles.ContainsKey(path);
        if (_scopeArchives.Count > 0) return _retainedFiles.ContainsKey(path);
        return GetGitEntry(path)?.TargetType == TreeEntryTargetType.Blob;
    }

    /// <summary>Check whether the resource directory in the fixed version exists. </summary>
    public bool DirectoryExists(string path)
    {
        path = NormalizePath(path);
        if (_sourceFiles is not null) return path.Length == 0 || _sourceFiles.Keys.Any(p => p.StartsWith(path + "/", StringComparison.Ordinal));
        if (_scopeArchives.Count > 0) return path.Length == 0 || _retainedDirectories.Contains(path)
            || _retainedFiles.Keys.Any(p => p.StartsWith(path + "/", StringComparison.Ordinal));
        return path.Length == 0 || GetGitEntry(path)?.TargetType == TreeEntryTargetType.Tree;
    }

    /// <summary>Read raw file bytes; missing files must fail explicitly. </summary>
    public byte[] ReadBytes(string path)
    {
        using var stream = OpenRead(path);
        using var output = new MemoryStream();
        stream.CopyTo(output);
        return output.ToArray();
    }

    /// <summary>Open the fixed version file stream, and the archiving process is directly stream-copied to avoid the entire resource resident in memory. </summary>
    internal Stream OpenRead(string path)
    {
        path = NormalizePath(path);
        if (_sourceFiles is not null)
        {
            var entry = _sourceFiles.TryGetValue(path, out var file) ? file : throw new FileNotFoundException("The warehouse resource does not exist:" + path);
            VerifySourceMetadata(entry);
            var bytes = File.ReadAllBytes(entry.PhysicalPath);
            VerifySourceMetadata(entry);
            var hash = ScriptRepositoryStore.Hash(bytes);
            // The text read between the two metadata checks is first backfilled into the cross-session cache; even if this read is rejected due to cache expiration,
            // The correct hash will also be used after reopening the session, and source changes will not always be reported.
            _recordFileHash?.Invoke(entry.PhysicalPath, entry.Length, entry.Modified.Ticks, hash);
            var expected = entry.Hash.Length > 0 ? entry.Hash : _observedFileHashes.GetValueOrDefault(path);
            if (expected is not null && expected != hash) throw new IOException("The file source changes during reading, please refresh the resource list.");
            _observedFileHashes[path] = hash;
            return new MemoryStream(bytes, false);
        }
        if (_scopeArchives.Count > 0)
            return (_retainedFiles.GetValueOrDefault(path) ?? throw new FileNotFoundException("The resource does not exist in the reserved version:" + path)).Open();
        return (GetGitEntry(path)?.Target as Blob ?? throw new FileNotFoundException("The warehouse resource does not exist:" + path)).GetContentStream();
    }

    /// <summary>Confirm that file-based sources still comply with the fixed metadata when the session was opened, and external writes must not mix in approved content. </summary>
    private static void VerifySourceMetadata((string PhysicalPath, string Hash, long Length, DateTime Modified) entry)
    {
        var info = new FileInfo(entry.PhysicalPath);
        if (!info.Exists || info.Length != entry.Length || info.LastWriteTimeUtc != entry.Modified
            || (info.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("The file source changes during reading, please refresh the resource list.");
    }

    /// <summary>Get the identity of a single content block, the Git read-only object ID, and the file source. Only hash the resource range reserved this time. </summary>
    internal string GetContentIdentity(string path)
    {
        path = NormalizePath(path);
        if (_tree is not null) return GetGitEntry(path)?.Target.Id.Sha ?? throw new FileNotFoundException("The warehouse resource does not exist:" + path);
        if (_sourceFiles is not null)
        {
            var values = _sourceFiles.Where(p => p.Key == path || p.Key.StartsWith(path + "/", StringComparison.Ordinal))
                .OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + "\0"
                    + (p.Value.Hash.Length > 0 ? p.Value.Hash : _observedFileHashes.GetValueOrDefault(p.Key)
                       ?? ScriptRepositoryStore.Hash(ReadBytes(p.Key))));
            return ScriptRepositoryStore.Hash(string.Join("\n", values));
        }
        throw new InvalidOperationException("Preserved archives do not require source block identity regeneration.");
    }

    /// <summary> Automatically recognize text by BOM, consistent with existing script file reading semantics. </summary>
    public string ReadText(string path)
    {
        using var stream = new MemoryStream(ReadBytes(path));
        using var reader = new StreamReader(stream, Encoding.UTF8, true);
        return reader.ReadToEnd();
    }

    /// <summary>Limited enumeration of ordinary files, without reading the text; refusing to return partial results when it is too deep or exceeds the upper limit. </summary>
    public IReadOnlyList<ScriptRepositoryEntry> EnumerateFiles(string path, int limit = 100000)
    {
        path = NormalizePath(path);
        var result = new List<ScriptRepositoryEntry>();
        if (_sourceFiles is not null)
        {
            foreach (var item in _sourceFiles.Where(p => path.Length == 0 || p.Key.StartsWith(path + "/", StringComparison.Ordinal)))
            {
                if (result.Count >= limit) throw new IOException("The number of warehouse files exceeds the safe limit.");
                result.Add(new ScriptRepositoryEntry(item.Key, item.Value.Length, item.Value.Modified));
            }
        }
        else if (_scopeArchives.Count > 0)
        {
            if (!DirectoryExists(path)) throw new DirectoryNotFoundException("Directory does not exist in reserved version:" + path);
            foreach (var item in _retainedFiles.Where(p => path.Length == 0 || p.Key.StartsWith(path + "/", StringComparison.Ordinal)))
            {
                if (result.Count >= limit) throw new IOException("The number of warehouse files exceeds the safe limit.");
                result.Add(new ScriptRepositoryEntry(item.Key, item.Value.Length, item.Value.LastWriteTime.UtcDateTime));
            }
        }
        else
        {
            var tree = path.Length == 0 ? _tree : GetGitEntry(path)?.Target as Tree;
            if (tree is null) throw new DirectoryNotFoundException("The warehouse directory does not exist:" + path);
            Visit(tree, path, 0);
        }
        return result.OrderBy(e => e.Path, StringComparer.Ordinal).ToArray();

        // Git objects are only used within the session, and the returned DTO cannot carry released native objects.
        void Visit(Tree tree, string prefix, int depth)
        {
            if (depth > 64) throw new IOException("The warehouse directory level exceeds the safety limit.");
            foreach (var entry in tree)
            {
                var name = NormalizePath((prefix.Length == 0 ? "" : prefix + "/") + entry.Name);
                if (entry.Mode is Mode.SymbolicLink or Mode.GitLink) continue;
                if (entry.Target is Tree child) Visit(child, name, depth + 1);
                else if (entry.Target is Blob blob)
                {
                    if (result.Count >= limit) throw new IOException("The number of warehouse files exceeds the safe limit.");
                    result.Add(new ScriptRepositoryEntry(name, blob.Size, _commitTime));
                }
            }
        }
    }

    /// <summary>Release Git or archive resources owned by the read session. </summary>
    public void Dispose()
    {
        foreach (var archive in _scopeArchives) archive.Dispose();
        _repository?.Dispose();
        _sourceAccess?.Dispose();
    }
}
