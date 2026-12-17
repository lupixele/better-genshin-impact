using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Core.Script.Repositories;
using Newtonsoft.Json.Linq;
using System.Globalization;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// Create pop-ups for tasks and maintain a lightweight local resource index classified by capabilities.
/// </summary>
public sealed class PuloniaTaskResourceCatalog
{
    /// <summary>Repository read storage shared by creation, preview and update check. </summary>
    public ScriptRepositoryStore Repositories { get; }

    /// <summary>Using a shared warehouse service, tests can be passed into independent version storage. </summary>
    public PuloniaTaskResourceCatalog(ScriptRepositoryStore? repositories = null)
        => Repositories = repositories ?? ScriptRepositoryStore.Shared;

    /// <summary>
    /// The maximum number of indexed items for a single type of resource.
    /// </summary>
    public const int MaxResourceCount = 10000;

    /// <summary>
    /// The maximum number of directories visited in a single scan.
    /// </summary>
    private const int MaxVisitedDirectoryCount = 20000;

    /// <summary>
    /// Protect index refresh and cache reading and writing; the cache is only accessed when the gate is held, and no additional lock is required.
    /// </summary>
    private readonly SemaphoreSlim _refreshGate = new(1, 1);

    /// <summary>
    /// In-process index cache keyed by task type and full root directory; only accessed while holding <see cref="_refreshGate"/>.
    /// </summary>
    private readonly Dictionary<(string TaskType, string Root), PuloniaTaskResourceIndex> _cache = [];

    /// <summary>
    /// Read ability resource index; common query multiplexing cache, explicit refresh only rescans the disk.
    /// </summary>
    public async Task<PuloniaTaskResourceIndex> GetIndexAsync(PuloniaTaskDefinition definition,
        bool forceRefresh = false, CancellationToken ct = default, string? repositoryId = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        // New routes and JS capabilities such as indexing and recording from pulled sources continue to use the original local resource directory.
        if (definition.TaskType is "pathing" or "javascript")
            return await GetRepositoryIndexAsync(definition.TaskType, forceRefresh, ct, repositoryId).ConfigureAwait(false);
        var root = string.IsNullOrWhiteSpace(definition.ResourceBaseDirectory)
            ? string.Empty
            : Path.GetFullPath(definition.ResourceBaseDirectory);
        var key = (definition.TaskType, root);

        await _refreshGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!forceRefresh && _cache.TryGetValue(key, out var cached))
                return cached;
            var index = await Task.Run(() => BuildIndex(definition, root, ct), ct).ConfigureAwait(false);
            _cache[key] = index;
            return index;
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    /// <summary>Create a lightweight manifest from a fixed version of repo.json without traversing the text or making snapshots. </summary>
    private async Task<PuloniaTaskResourceIndex> GetRepositoryIndexAsync(string taskType, bool forceRefresh,
        CancellationToken ct, string? repositoryId)
    {
        await _refreshGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var resources = new List<PuloniaTaskResourceDescriptor>();
            var retainedKeys = new HashSet<(string TaskType, string Root)>();
            var skipped = 0;
            var truncated = false;
            var repositories = await Repositories.GetRepositoriesAsync(ct).ConfigureAwait(false);
            if (repositoryId is not null && !repositories.Any(r => r.Id == repositoryId))
                throw new IOException("The selected warehouse has been removed, please refresh the warehouse list.");
            // Adding pages explicitly passes in the current repository and only reads the index for that source; unselected repositories will not be expanded or parsed.
            foreach (var repository in repositories.Where(r => repositoryId is null || r.Id == repositoryId))
            {
                try
                {
                    // The current read session holds the source lock, which must be used and released on a warehouse-by-warehouse basis. Multiple sessions cannot be held at the same time.
                    using var snapshot = await Repositories.OpenCurrentAsync(repository.Id, ct).ConfigureAwait(false);
                    var key = (taskType, repository.Id + "/" + snapshot.Revision + "/" + repository.Name);
                    retainedKeys.Add(key);
                    if (forceRefresh || !_cache.TryGetValue(key, out var index))
                    {
                        index = await Task.Run(() => BuildRepositoryIndex(snapshot, taskType, ct), ct).ConfigureAwait(false);
                        _cache[key] = index;
                    }
                    var room = MaxResourceCount - resources.Count;
                    resources.AddRange(index.Resources.Take(room));
                    truncated |= index.IsTruncated || index.Resources.Count > room;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                    or FormatException or Newtonsoft.Json.JsonException or LibGit2Sharp.LibGit2SharpException)
                {
                    if (repositoryId is not null) throw new IOException("Unable to read selected repository:" + ex.Message, ex);
                    skipped++;
                }
            }
            // The old index after the warehouse is updated is held by the currently opened pop-up window, and the cache only retains the latest version to avoid long-term accumulation.
            foreach (var old in _cache.Keys.Where(k => k.TaskType == taskType && !retainedKeys.Contains(k)
                         && (repositoryId is null || k.Root.StartsWith(repositoryId + "/", StringComparison.Ordinal))).ToArray())
                _cache.Remove(old);
            return new PuloniaTaskResourceIndex(resources, truncated, skipped);
        }
        finally { _refreshGate.Release(); }
    }

    /// <summary>Reuse the name/type/children protocol of the warehouse web index, and JS project metadata does not need to read the manifest body. </summary>
    private static PuloniaTaskResourceIndex BuildRepositoryIndex(ScriptRepositorySnapshot snapshot, string taskType, CancellationToken ct)
    {
        var prefix = taskType == "javascript" ? "js" : "pathing";
        var indexes = JObject.Parse(snapshot.ReadText("repo.json"))["indexes"] as JArray
                      ?? throw new IOException("The warehouse index is missing the indexes list.");
        var root = indexes.OfType<JObject>().FirstOrDefault(n => n.Value<string>("name") == prefix);
        if (root is null) return new PuloniaTaskResourceIndex([], false, 0);
        var projects = new List<(string Path, DateTime Time)>();
        var files = new List<(string Path, long Size, DateTime Time)>();
        var visited = 0;
        var truncated = false;
        Visit(root, "", 0);
        var resources = new List<PuloniaTaskResourceDescriptor>();
        if (taskType == "javascript")
        {
            foreach (var project in projects) AddResource(project.Path, true, false, 0, 0, project.Time);
        }
        else
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal) { [""] = files.Count };
            foreach (var file in files)
            {
                var parent = file.Path;
                while (parent.LastIndexOf('/') is var separator && separator >= 0)
                {
                    parent = parent[..separator];
                    counts[parent] = counts.GetValueOrDefault(parent) + 1;
                }
            }
            // Publish the parent directory first and then the files. When the index limit is reached, the warehouse root node is still visible.
            foreach (var item in counts.OrderBy(p => p.Key, StringComparer.Ordinal))
                AddResource(item.Key, true, item.Key.Length == 0, 0, item.Value, snapshot.LastWriteTime);
            foreach (var file in files) AddResource(file.Path, false, false, file.Size, 0, file.Time);
        }
        return new PuloniaTaskResourceIndex(resources, truncated, 0);

        // Only the index nodes of the current resource type are traversed; other resource bodies and hasUpdate tags do not participate in the planning state.
        void Visit(JObject node, string relative, int depth)
        {
            ct.ThrowIfCancellationRequested();
            if (depth > PuloniaTaskValidator.MaxTreeDepth || ++visited > 100000)
                throw new IOException("The warehouse index exceeds the maximum number of levels or nodes.");
            var children = node["children"] as JArray;
            var type = node.Value<string>("type");
            var time = DateTime.TryParse(node.Value<string>("lastUpdated"), CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var updated) ? updated : snapshot.LastWriteTime;
            if (taskType == "javascript" && depth > 0 && type == "directory"
                && (node["version"] is not null || children is null || children.Count == 0
                    || children.OfType<JObject>().Any(c => c.Value<string>("name") == "manifest.json")))
            {
                if (projects.Count >= MaxResourceCount) { truncated = true; return; }
                projects.Add((relative, time));
                return;
            }
            if (taskType == "pathing" && type == "file" && relative.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                if (files.Count >= MaxResourceCount) { truncated = true; return; }
                files.Add((relative, node.Value<long?>("size") ?? 0, time));
                return;
            }
            if (children is null) return;
            foreach (var child in children.OfType<JObject>())
            {
                var name = child.Value<string>("name") ?? throw new IOException("Index resource name is empty.");
                if (name.Contains('/') || ScriptRepositorySnapshot.NormalizePath(name) != name)
                    throw new IOException("The index resource name contains an invalid path.");
                Visit(child, relative.Length == 0 ? name : relative + "/" + name, depth + 1);
            }
        }

        // The display path contains the source prefix, and neither tree directories nor resources with the same name will be merged across warehouses.
        void AddResource(string relative, bool directory, bool rootDirectory, long size, int count, DateTime time)
        {
            if (resources.Count >= MaxResourceCount) { truncated = true; return; }
            var reference = new ScriptResourceReference
            {
                RepositoryId = snapshot.Registration.Id, ApprovedRevision = snapshot.Revision,
                RelativePath = prefix + (relative.Length == 0 ? "" : "/" + relative)
            };
            var display = rootDirectory ? snapshot.Registration.Name : directory ? Path.GetFileName(relative)
                : Path.GetFileNameWithoutExtension(relative);
            resources.Add(new PuloniaTaskResourceDescriptor(display,
                snapshot.Registration.Id + (relative.Length == 0 ? "" : "/" + relative), string.Empty,
                snapshot.Registration.Name + (relative.Length == 0 ? "" : " / " + relative),
                directory, rootDirectory, size, time, count, reference));
        }
    }

    /// <summary>
    /// Full enumeration of files for directory reference or expansion tasks; refuses to return to partial list if limit is exceeded or read fails.
    /// </summary>
    public Task<IReadOnlyList<string>> GetDirectoryFilesAsync(string directory, string pattern,
        bool recursive, CancellationToken ct = default)
        => Task.Run<IReadOnlyList<string>>(() => EnumerateDirectoryFiles(directory, pattern, recursive, ct), ct);

    /// <summary>
    /// Resource indexing by task type, route JSON body and JS README are not read.
    /// </summary>
    private static PuloniaTaskResourceIndex BuildIndex(PuloniaTaskDefinition definition, string root,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            return new PuloniaTaskResourceIndex([], false, 0);
        if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
            return new PuloniaTaskResourceIndex([], false, 1);
        return definition.TaskType == "javascript"
            ? BuildJavaScriptIndex(root, ct)
            : BuildJsonResourceIndex(definition.TaskType, root, ct);
    }

    /// <summary>
    /// Index JS projects containing manifest.json, and no longer delve into its internal dependency directory after finding the project.
    /// </summary>
    private static PuloniaTaskResourceIndex BuildJavaScriptIndex(string root, CancellationToken ct)
    {
        var projectPaths = new List<string>();
        var pending = new Stack<string>();
        pending.Push(root);
        var visitedDirectoryCount = 0;
        var skippedDirectoryCount = 0;
        var truncated = false;
        while (pending.TryPop(out var directory))
        {
            ct.ThrowIfCancellationRequested();
            if (++visitedDirectoryCount > MaxVisitedDirectoryCount || projectPaths.Count >= MaxResourceCount)
            {
                truncated = true;
                break;
            }
            if (directory != root && File.Exists(Path.Combine(directory, "manifest.json")))
            {
                projectPaths.Add(directory);
                continue;
            }
            foreach (var child in EnumerateChildDirectories(directory, ref skippedDirectoryCount)
                         .OrderByDescending(path => path, StringComparer.OrdinalIgnoreCase))
                pending.Push(child);
        }

        var resources = projectPaths.Select(path => new PuloniaTaskResourceDescriptor(
                Path.GetFileName(path), Path.GetRelativePath(root, path), path,
                Path.GetDirectoryName(Path.GetRelativePath(root, path)) ?? string.Empty,
                true, false, 0, Directory.GetLastWriteTime(path), 0))
            .OrderBy(resource => resource.RelativePath, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return new PuloniaTaskResourceIndex(resources, truncated, skippedDirectoryCount);
    }

    /// <summary>
    /// Index route or recording JSON files and their directories. The directory entry carries the number of files that can be added in batches.
    /// </summary>
    private static PuloniaTaskResourceIndex BuildJsonResourceIndex(string taskType, string root,
        CancellationToken ct)
    {
        var directoryPaths = new List<string> { root };
        var filePaths = new List<string>();
        var pending = new Stack<string>();
        pending.Push(root);
        var visitedDirectoryCount = 0;
        var skippedDirectoryCount = 0;
        var truncated = false;
        while (pending.TryPop(out var directory))
        {
            ct.ThrowIfCancellationRequested();
            if (++visitedDirectoryCount > MaxVisitedDirectoryCount)
            {
                truncated = true;
                break;
            }
            try
            {
                foreach (var file in Directory.EnumerateFiles(directory, "*.json", SearchOption.TopDirectoryOnly))
                {
                    ct.ThrowIfCancellationRequested();
                    if (filePaths.Count >= MaxResourceCount)
                    {
                        truncated = true;
                        break;
                    }
                    filePaths.Add(file);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                skippedDirectoryCount++;
                continue;
            }
            if (truncated)
                break;
            foreach (var child in EnumerateChildDirectories(directory, ref skippedDirectoryCount)
                         .OrderByDescending(path => path, StringComparer.OrdinalIgnoreCase))
            {
                directoryPaths.Add(child);
                pending.Push(child);
            }
        }

        var childCounts = BuildDirectoryChildCounts(root, directoryPaths, filePaths);
        var rootDisplayName = taskType == "pathing" ? "All routes" : "Record all";
        var resources = new List<PuloniaTaskResourceDescriptor>(directoryPaths.Count + filePaths.Count);
        foreach (var path in directoryPaths)
        {
            var isRoot = string.Equals(path, root, StringComparison.OrdinalIgnoreCase);
            var relative = isRoot ? "." : Path.GetRelativePath(root, path);
            resources.Add(new PuloniaTaskResourceDescriptor(
                isRoot ? rootDisplayName : Path.GetFileName(path), relative, path,
                isRoot ? "Resource root directory" : Path.GetDirectoryName(relative) ?? string.Empty,
                true, isRoot, 0, Directory.GetLastWriteTime(path), childCounts.GetValueOrDefault(path)));
        }
        foreach (var path in filePaths)
        {
            var relative = Path.GetRelativePath(root, path);
            var info = new FileInfo(path);
            resources.Add(new PuloniaTaskResourceDescriptor(Path.GetFileNameWithoutExtension(path), relative,
                path, Path.GetDirectoryName(relative) ?? string.Empty, false, false, info.Length,
                info.LastWriteTime, 0));
        }
        resources.Sort((left, right) =>
        {
            if (left.IsRootDirectory != right.IsRootDirectory)
                return left.IsRootDirectory ? -1 : 1;
            if (left.IsDirectory != right.IsDirectory)
                return left.IsDirectory ? -1 : 1;
            return StringComparer.OrdinalIgnoreCase.Compare(left.RelativePath, right.RelativePath);
        });
        return new PuloniaTaskResourceIndex(resources, truncated, skippedDirectoryCount);
    }

    /// <summary>
    /// Count the number of recursive JSON files in each indexed directory.
    /// </summary>
    private static Dictionary<string, int> BuildDirectoryChildCounts(string root,
        IReadOnlyList<string> directories, IReadOnlyList<string> files)
    {
        var counts = directories.ToDictionary(path => path, _ => 0, StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            var parent = Path.GetDirectoryName(file);
            while (parent is not null && IsWithinRoot(root, parent))
            {
                if (counts.ContainsKey(parent))
                    counts[parent]++;
                if (string.Equals(parent, root, StringComparison.OrdinalIgnoreCase))
                    break;
                parent = Path.GetDirectoryName(parent);
            }
        }
        return counts;
    }

    /// <summary>
    /// Enumerate accessible first-level subdirectories and skip reparse points.
    /// </summary>
    private static IEnumerable<string> EnumerateChildDirectories(string directory, ref int skippedDirectoryCount)
    {
        string[] children;
        try
        {
            children = Directory.GetDirectories(directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            skippedDirectoryCount++;
            return [];
        }

        var result = new List<string>(children.Length);
        foreach (var child in children)
        {
            try
            {
                if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) == 0)
                    result.Add(child);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                skippedDirectoryCount++;
            }
        }
        return result;
    }

    /// <summary>
    /// The judgment directory is still located inside the normalized resource root directory.
    /// </summary>
    private static bool IsWithinRoot(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        return relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar,
            StringComparison.Ordinal) && !Path.IsPathRooted(relative);
    }

    /// <summary>
    /// Completely enumerate a directory to be confirmed to ensure that batch additions will not be silently missing items due to the safety limit.
    /// </summary>
    private static IReadOnlyList<string> EnumerateDirectoryFiles(string directory, string pattern,
        bool recursive, CancellationToken ct)
    {
        var root = Path.GetFullPath(directory);
        if (!Directory.Exists(root))
            throw new DirectoryNotFoundException($"Resource directory does not exist: {root}");
        if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("The resource directory cannot point directly to the reparse point.");

        var files = new List<string>();
        var pending = new Stack<(string Directory, int Depth)>();
        pending.Push((root, 0));
        var directoryCount = 1;
        while (pending.TryPop(out var current))
        {
            ct.ThrowIfCancellationRequested();
            foreach (var file in Directory.EnumerateFiles(current.Directory, pattern, SearchOption.TopDirectoryOnly))
            {
                ct.ThrowIfCancellationRequested();
                if (files.Count >= MaxResourceCount)
                    throw new IOException($"The resource directory has more than {MaxResourceCount} items, so you cannot add only part of the content.");
                files.Add(file);
            }
            if (!recursive)
                continue;
            if (current.Depth >= PuloniaTaskValidator.MaxTreeDepth)
                throw new IOException("The resource directory level exceeds the upper limit of the task tree.");
            foreach (var child in Directory.EnumerateDirectories(current.Directory)
                         .OrderByDescending(path => path, StringComparer.OrdinalIgnoreCase))
            {
                ct.ThrowIfCancellationRequested();
                if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0)
                    continue;
                if (++directoryCount > MaxVisitedDirectoryCount)
                    throw new IOException("The number of resource directories exceeds the security scan limit.");
                pending.Push((child, current.Depth + 1));
            }
        }
        files.Sort(StringComparer.OrdinalIgnoreCase);
        return files;
    }
}
