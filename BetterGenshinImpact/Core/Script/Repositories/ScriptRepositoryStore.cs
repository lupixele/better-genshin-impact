using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Helpers;
using LibGit2Sharp;
using Newtonsoft.Json;

namespace BetterGenshinImpact.Core.Script.Repositories;

/// <summary>
/// Manage remote source registrations, per-resource version archives, JS working directories and previews; does not rely on task pages.
/// Directory and file names only use short IDs with readable names, hashes and source revisions are only saved in JSON to avoid long Windows paths.
/// </summary>
public sealed partial class ScriptRepositoryStore
{
    /// <summary>Pulonia shared resource storage, archives and script work data are centrally saved with the task system. </summary>
    public static ScriptRepositoryStore Shared { get; } = new(Global.Absolute("User/Pulonia/ScriptResources"), Global.Absolute("Repos"));
    /// <summary>The root directory of the resource area, separate from the Repos directory that the updater can reset. </summary>
    public string RootDirectory { get; }
    /// <summary>Host clone directory root location, the warehouse registration itself does not perform downloading or subscription. </summary>
    private readonly string _repositoriesDirectory;
    /// <summary>
    /// Single-file hash cache of file-based sources; reread after size, time, or import tag changes.
    /// The import tag comes from the writing time of repo_updated.json in the root directory of the warehouse. After other instances import the ZIP, the old cache of this instance will also become invalid.
    /// </summary>
    private readonly ConcurrentDictionary<string, (long Size, long Ticks, string Hash, long ImportStamp)> _fileHashes = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Notify resource consumers when the current source version is successfully published. </summary>
    public event EventHandler<ScriptRepositoryChangedEventArgs>? RepositoryChanged;
    /// <summary>All text configuration uses UTF-8 without BOM. </summary>
    private static readonly UTF8Encoding Utf8 = new(false, true);
    /// <summary>ZIP imports and Git updates rewrite the update tag file every time, located in the repository root directory. </summary>
    private const string ImportMarkerFileName = "repo_updated.json";
    /// <summary>
    /// The maximum waiting time for JS working directory lock. When another run (perhaps from another BetterGI instance) consumes the same script,
    /// Explicitly report an error after timeout, instead of polling infinitely and letting this run hang silently.
    /// </summary>
    internal TimeSpan WorkspaceLockTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Establish explicit resource area locations and do not scan or create directories during construction. </summary>
    public ScriptRepositoryStore(string rootDirectory, string repositoriesDirectory)
    {
        RootDirectory = Path.GetFullPath(rootDirectory);
        _repositoriesDirectory = Path.GetFullPath(repositoriesDirectory);
        if (IsWithin(RootDirectory, _repositoriesDirectory) || IsWithin(_repositoriesDirectory, RootDirectory))
            throw new ArgumentException("The resource version area and the resettable warehouse directory cannot contain each other.");
    }

    /// <summary>Clean up cross-process lock files left before startup and currently not held by other instances. </summary>
    public int CleanupStaleLockFiles()
    {
        var directory = Path.Combine(RootDirectory, "Locks");
        string[] paths;
        try
        {
            if (!Directory.Exists(directory)) return 0;
            paths = Directory.GetFiles(directory, "*.lock", SearchOption.TopDirectoryOnly);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Having the lock directory inaccessible should not prevent BetterGI from starting, real errors will still be reported on subsequent lock acquisitions.
            return 0;
        }

        var removed = 0;
        // The Locks directory is only written by this storage, and all *.locks in the directory are treated as readable lock names.
        foreach (var path in paths)
        {
            try
            {
                // Opened exclusively and deleted atomically when the handle is closed; two lock files are not formed while other instances hold or wait for the same-named lock.
                using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None, 1,
                           FileOptions.DeleteOnClose)) { }
                removed++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Active locks or transient file contentions must be preserved and cannot affect other BetterGI instances.
            }
        }
        return removed;
    }

    /// <summary>
    /// Obtains a cross-process lock on a source directory; the updater and read services use the same short-lived critical section per directory.
    /// The lock only covers the directory, synchronizing one repository does not block browsing or reading the other repository.
    /// </summary>
    /// <param name="directory">The local directory of the source warehouse</param>
    /// <param name="ct">Cancellation token while waiting </param>
    public Task<FileStream> EnterSourceAccessAsync(string directory, CancellationToken ct = default)
        => AcquireLockAsync(GetSourceLockName(directory), ct);

    /// <summary>The source lock name is derived from the normalized full directory <c>sources.&lt;16 bits &gt;</c>, Windows paths are not case sensitive. </summary>
    private static string GetSourceLockName(string directory)
        => "sources." + ShortId.FromText(string.Empty,
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)).ToUpperInvariant());

    /// <summary>
    /// Obtain <c>Locks\&lt;name&gt;.lock</c> cross-process lock. The name is sources.&lt;Directory key&gt;, registry or retain.&lt;Repository ID&gt;.
    /// The registry only protects the reading and modification of the registration list, and no lock is taken when reading the registration.
    /// The lock sequence is fixed as: working directory lock → retain → sources → registry. When the latter is held, the former will no longer be obtained.
    /// </summary>
    private Task<FileStream> AcquireLockAsync(string name, CancellationToken ct)
    {
        var directory = Path.Combine(RootDirectory, "Locks");
        Directory.CreateDirectory(directory);
        return AcquireFileLockAsync(Path.Combine(directory, name + ".lock"), ct);
    }

    /// <summary>
    /// Exclusively opens the specified lock file, does not rely on thread affinity Mutex, and supports cancellation during waiting.
    /// After specifying the timeout, the timeout throws <see cref="IOException"/> with description; if not specified, it waits until the lock is acquired or canceled.
    /// </summary>
    /// <param name="path">Lock file path</param>
    /// <param name="ct">Cancellation token while waiting </param>
    /// <param name="timeout">Maximum waiting time; if null, no time limit</param>
    /// <param name="timeoutMessage">Explanation text for timeout exception</param>
    private static async Task<FileStream> AcquireFileLockAsync(string path, CancellationToken ct,
        TimeSpan? timeout = null, string? timeoutMessage = null)
    {
        var deadline = timeout is { } limit ? Environment.TickCount64 + (long)limit.TotalMilliseconds : (long?)null;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException ex) when ((ex.HResult & 0xffff) is 32 or 33)
            {
                if (deadline is { } end && Environment.TickCount64 >= end)
                    throw new IOException(timeoutMessage ?? "Waiting for the resource lock to time out.", ex);
                await Task.Delay(50, ct).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Atomic writing of configuration without overwriting old files on failure.
    /// Use <see cref="File.Replace(string, string, string?)"/> to replace when the target already exists: the replacement can also be completed when the reader opens it with FileShare.Delete.
    /// The reader continues to read the old version; the configuration data is divided between multiple writers according to the last writer.
    /// </summary>
    private static void WriteJson(string path, object value)
    {
        // The temporary name has nothing to do with the target name, and long file names are not allowed to have a random suffix superimposed on them.
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, ShortId.NewTemporaryName());
        try
        {
            File.WriteAllText(temporary, JsonConvert.SerializeObject(value, Formatting.Indented), Utf8);
            if (File.Exists(path)) File.Replace(temporary, path, null);
            else File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    /// <summary>Reads a copy of the configuration text; allows writers to replace the file during reading, with open handles still reading the original version. </summary>
    /// <param name="path">Configuration file path</param>
    internal static string ReadText(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        using var reader = new StreamReader(stream, Utf8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    /// <summary>Read the registration list; damaged registration files cannot be overwritten as empty lists. Reads do not acquire locks, and writes are released with atomic replacement. </summary>
    private List<ScriptRepositoryRegistration> ReadRegistrations()
    {
        var path = Path.Combine(RootDirectory, "repositories.json");
        return File.Exists(path)
            ? JsonConvert.DeserializeObject<List<ScriptRepositoryRegistration>>(ReadText(path))
              ?? throw new IOException("The warehouse registration file is empty.") : [];
    }

    /// <summary>Generate a warehouse ID that is not occupied by an existing registration (<c>rep_</c> + 16 bits); the caller must hold the registry lock. </summary>
    private static string NewRepositoryId(IReadOnlyCollection<ScriptRepositoryRegistration> registrations)
    {
        while (true)
        {
            var id = ShortId.Create("rep");
            if (registrations.All(r => r.Id != id)) return id;
        }
    }

    /// <summary>Register or explicitly relocate the source; the stable ID is not inferred from the folder name. </summary>
    public async Task<ScriptRepositoryRegistration> RegisterAsync(string directory, string? name = null,
        string? repositoryId = null, CancellationToken ct = default, bool reactivate = true)
    {
        directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        if (!Directory.Exists(directory) || (File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("The warehouse location must be an existing normal directory.");
        using var gate = await AcquireLockAsync("registry", ct).ConfigureAwait(false);
        var registrations = ReadRegistrations();
        var existing = registrations.FirstOrDefault(r => repositoryId is not null ? r.Id == repositoryId
            : string.Equals(r.Directory, directory, StringComparison.OrdinalIgnoreCase));
        if (existing?.IsOfficial == true)
        {
            if (!string.Equals(directory, OfficialDirectory, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The official warehouse directory is fixed and cannot be relocated.");
            return existing;
        }
        if (existing?.Kind == "remote" && !string.Equals(existing.Directory, directory, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The clone directory of the remote warehouse is fixed and cannot be relocated.");
        if (string.Equals(directory, OfficialDirectory, StringComparison.OrdinalIgnoreCase))
        {
            var official = CreateOfficialRegistration();
            registrations.RemoveAll(r => r.Id == OfficialRepositoryId);
            registrations.Add(official);
            WriteJson(Path.Combine(RootDirectory, "repositories.json"), registrations);
            return official;
        }
        var registration = new ScriptRepositoryRegistration
        {
            Id = existing?.Id ?? NewRepositoryId(registrations), Directory = directory,
            Name = name ?? existing?.Name ?? Path.GetFileName(directory),
            IsEnabled = reactivate || existing?.IsEnabled != false,
            Kind = existing?.Kind ?? "local", Remotes = existing?.Remotes ?? [],
            ActiveRemoteId = existing?.ActiveRemoteId, Branch = existing?.Branch ?? "release"
        };
        if (existing is not null && existing.Directory == registration.Directory && existing.Name == registration.Name
            && existing.IsEnabled == registration.IsEnabled)
            return existing;
        if (existing is not null) registrations.Remove(existing);
        registrations.Add(registration);
        WriteJson(Path.Combine(RootDirectory, "repositories.json"), registrations);
        return registration;
    }

    /// <summary>Verify that the pulled directory added by the user can provide the repository index, and then register or restore the source. </summary>
    public async Task<ScriptRepositoryRegistration> AddRepositoryAsync(string directory, CancellationToken ct = default)
    {
        directory = Path.GetFullPath(directory);
        using var sourceGate = await EnterSourceAccessAsync(directory, ct).ConfigureAwait(false);
        await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            if (!Directory.Exists(directory) || (File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Please select the root directory of the pulled warehouse.");
            string index;
            if (Repository.IsValid(directory))
            {
                using var repository = new Repository(directory);
                var entry = repository.Head.Tip?.Tree["repo.json"];
                if (entry?.Mode == Mode.SymbolicLink || entry?.Target is not Blob blob)
                    throw new IOException("The current commit for this Git repository does not have a repo.json index.");
                index = blob.GetContentText();
            }
            else
            {
                var indexPath = Path.Combine(directory, "repo.json");
                if (!File.Exists(indexPath) || !Directory.Exists(Path.Combine(directory, "repo")))
                    throw new IOException("The root directory of the file-based repository must contain repo.json and the repo folder.");
                index = File.ReadAllText(indexPath);
            }
            // Add a check-only index protocol, which does not traverse the body or take a content snapshot for the repository.
            if (Newtonsoft.Json.Linq.JObject.Parse(index)["indexes"] is not Newtonsoft.Json.Linq.JArray)
                throw new IOException("repo.json is missing the indexes resource list.");
        }, ct).ConfigureAwait(false);
        return await RegisterAsync(directory, ct: ct).ConfigureAwait(false);
    }

    /// <summary>List explicitly registered repositories and fill in built-in official sources; subscribed User script directories will not be read. </summary>
    public async Task<IReadOnlyList<ScriptRepositoryRegistration>> GetRepositoriesAsync(CancellationToken ct = default)
    {
        await EnsureOfficialRepositoryAsync(ct).ConfigureAwait(false);
        return ReadRegistrations().Where(r => r.IsEnabled).OrderByDescending(r => r.IsOfficial).ToArray();
    }

    /// <summary>Remove sources from optional repositories without deleting local files, retained versions, or registries used by older tasks. </summary>
    public async Task RemoveRepositoryAsync(string repositoryId, CancellationToken ct = default)
    {
        using var gate = await AcquireLockAsync("registry", ct).ConfigureAwait(false);
        var registrations = ReadRegistrations();
        var index = registrations.FindIndex(r => r.Id == repositoryId);
        if (index < 0) throw new IOException("Unregistered script repository:" + repositoryId);
        var registration = registrations[index];
        if (registration.IsOfficial) throw new InvalidOperationException("Official repositories cannot be removed or disabled.");
        registrations[index] = new ScriptRepositoryRegistration
        {
            Id = registration.Id, Name = registration.Name, Directory = registration.Directory, IsEnabled = false,
            Kind = registration.Kind, Remotes = registration.Remotes,
            ActiveRemoteId = registration.ActiveRemoteId, Branch = registration.Branch
        };
        // Automatic discovery will not rejoin after disabling mark persistence; it will only be restored if the user explicitly adds the same directory.
        WriteJson(Path.Combine(RootDirectory, "repositories.json"), registrations);
    }

    /// <summary>Read the last selected warehouse of the resource type, only save the identity, and do not read the warehouse index or text. </summary>
    public Task<string?> GetSelectedRepositoryIdAsync(string taskType, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(ReadSelections().GetValueOrDefault(taskType));
    }

    /// <summary>
    /// Remember that JS or map tracks the currently selected warehouse and will be used next time it is opened; the resource references of old tasks will not change.
    /// Preferences belong to configuration data. When multiple instances are modified at the same time, the last writer wins and no lock is taken.
    /// </summary>
    public Task SelectRepositoryAsync(string taskType, string repositoryId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var selections = ReadSelections();
        if (selections.GetValueOrDefault(taskType) == repositoryId) return Task.CompletedTask;
        selections[taskType] = repositoryId;
        Directory.CreateDirectory(RootDirectory);
        WriteJson(Path.Combine(RootDirectory, "selection.json"), selections);
        return Task.CompletedTask;
    }

    /// <summary>Read the warehouse selection saved by resource type; return an empty table if the file does not exist, and fail explicitly if it is damaged. </summary>
    private Dictionary<string, string> ReadSelections()
    {
        var path = Path.Combine(RootDirectory, "selection.json");
        return File.Exists(path)
            ? JsonConvert.DeserializeObject<Dictionary<string, string>>(ReadText(path))
              ?? throw new IOException("Warehouse selection configuration is empty.") : new();
    }

    /// <summary>Read source registration by stable identity; old cache does not require the source directory to still exist. Reading does not take the registry lock. </summary>
    private ScriptRepositoryRegistration GetRegistration(string id)
        => ReadRegistrations().FirstOrDefault(r => r.Id == id) ?? throw new IOException("Unregistered script repository:" + id);

    /// <summary> Pin the current source for indexing and inspection reading, without copying content or retaining the entire version while browsing. </summary>
    public Task<ScriptRepositorySnapshot> OpenCurrentAsync(string repositoryId, CancellationToken ct = default)
        => OpenSourceAsync(GetRegistration(repositoryId), null, ct);

    /// <summary>Only open the confirmed version; the current HEAD cannot be read when the cache or object is missing. </summary>
    public Task<ScriptRepositorySnapshot> OpenApprovedAsync(ScriptResourceReference reference, CancellationToken ct = default)
    {
        reference.Validate();
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(OpenSnapshot(GetRegistration(reference.RepositoryId), reference.ApprovedRevision));
    }

    /// <summary>Opens a separate resource read session for a reserved version from the archive block in the repository's archive directory. </summary>
    private ScriptRepositorySnapshot OpenSnapshot(ScriptRepositoryRegistration registration, string revision)
        => new(registration, revision, Path.Combine(RootDirectory, "Snapshots", registration.Id));

    /// <summary>Preview allows reading the exact version of the source that has not yet been retained, and cannot read the latest commit when the source is unavailable. </summary>
    public async Task<ScriptRepositorySnapshot> OpenResourceReadAsync(ScriptResourceReference reference, CancellationToken ct = default)
    {
        reference.Validate();
        var registration = GetRegistration(reference.RepositoryId);
        if (HasRetainedResource(registration.Id, reference.ApprovedRevision, "repo/" + reference.RelativePath))
            return OpenSnapshot(registration, reference.ApprovedRevision);
        return await OpenSourceAsync(registration, reference.ApprovedRevision, ct).ConfigureAwait(false);
    }

    /// <summary>The read session takes over the lock on the source directory; the full content tree is read directly from the Git object, without importing the object or copying history. </summary>
    private async Task<ScriptRepositorySnapshot> OpenSourceAsync(ScriptRepositoryRegistration registration,
        string? revision, CancellationToken ct)
    {
        var gate = await EnterSourceAccessAsync(registration.Directory, ct).ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                var sourcePath = registration.Directory;
                if (Repository.IsValid(sourcePath))
                {
                    var repository = new Repository(sourcePath);
                    try
                    {
                        var commit = revision is null ? repository.Head.Tip : repository.Lookup<Commit>(revision);
                        if (commit is null) throw new IOException("Source submission is no longer available, please refresh the resource list; it cannot be replaced with the latest content.");
                        return new ScriptRepositorySnapshot(registration, repository, commit, gate);
                    }
                    catch { repository.Dispose(); throw; }
                }
                var inventory = ReadFileSourceInventory(sourcePath, ct);
                if (revision is not null && revision != inventory.Revision)
                    throw new IOException("The file warehouse has been updated, please refresh the resource list; it cannot be replaced with the latest content.");
                return new ScriptRepositorySnapshot(registration, inventory.Revision, inventory.Files, gate,
                    (path, length, ticks, hash) => _fileHashes[path] = (length, ticks, hash, inventory.ImportStamp));
            }, ct).ConfigureAwait(false);
        }
        catch { gate.Dispose(); throw; }
    }

    /// <summary>
    /// File-based sources only read the index text and file metadata, and the content fingerprint is calculated when previewing or extracting the corresponding resource.
    /// The revision is determined by the size and time of the import tag, the index body, and all files, and each instance gets the same revision for the same disk state.
    /// Not processed yet: Manual edits that have not been re-imported and whose size and time remain unchanged after replacement will inherit the old revision.
    /// </summary>
    /// <param name="sourcePath">The root directory of the file source</param>
    /// <param name="ct">Cancellation token during scan </param>
    private (string Revision, long ImportStamp, IReadOnlyDictionary<string, (string PhysicalPath, string Hash, long Length, DateTime Modified)> Files)
        ReadFileSourceInventory(string sourcePath, CancellationToken ct)
    {
        if (!File.Exists(Path.Combine(sourcePath, "repo.json")) || !Directory.Exists(Path.Combine(sourcePath, "repo")))
            throw new IOException("文件式仓库必须包含 repo.json 和 repo/ 目录。");
        var files = EnumerateSourceFiles(sourcePath, ct);
        // ZIP import will rewrite the update mark of the root directory every time; use its writing time as the import mark,
        // Replacements of the same size and time after decompression will also get the new revision and invalidate the hash cache of other instances, without the need to save the import generation.
        var marker = new FileInfo(Path.Combine(sourcePath, ImportMarkerFileName));
        var importStamp = marker.Exists ? marker.LastWriteTimeUtc.Ticks : 0;
        var indexHash = Hash(File.ReadAllBytes(Path.Combine(sourcePath, "repo.json")));
        var entries = new Dictionary<string, (string PhysicalPath, string Hash, long Length, DateTime Modified)>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            var info = new FileInfo(file);
            var expectedHash = _fileHashes.TryGetValue(file, out var cached)
                               && cached.Size == info.Length && cached.Ticks == info.LastWriteTimeUtc.Ticks
                               && cached.ImportStamp == importStamp ? cached.Hash : string.Empty;
            var relative = Path.GetRelativePath(sourcePath, file).Replace('\\', '/');
            if (relative == "repo.json") expectedHash = indexHash;
            entries.Add(relative,
                (file, expectedHash, info.Length, info.LastWriteTimeUtc));
        }
        // The import tag covers the replacement of the same size and time during decompression; the metadata covers ordinary local editing, and browsing does not hash the entire warehouse text.
        var revision = Hash("file-v3\0" + importStamp + "\0" + indexHash + "\n"
            + string.Join("\n", entries.Select(f => f.Key + "\0" + f.Value.Length + "\0" + f.Value.Modified.Ticks)));
        // When reading the selected resource, double-check the fixed metadata and the obtained content fingerprint, and refuse to publish mixed content.
        return (revision, importStamp, entries);
    }

    /// <summary>Limited scanning of file-based sources; Git metadata and interface update flags are not archived. </summary>
    private static string[] EnumerateSourceFiles(string root, CancellationToken ct)
    {
        var files = new List<string>();
        var pending = new Stack<(string Path, int Depth)>();
        pending.Push((root, 0));
        while (pending.TryPop(out var item))
        {
            ct.ThrowIfCancellationRequested();
            if (item.Depth > 64) throw new IOException("The warehouse directory level exceeds the safety limit.");
            foreach (var path in Directory.EnumerateFileSystemEntries(item.Path))
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new IOException("The repository cannot contain reparse points.");
                var name = Path.GetFileName(path);
                if (name is ".git" or ImportMarkerFileName) continue;
                if (Directory.Exists(path)) pending.Push((path, item.Depth + 1));
                else
                {
                    if (files.Count >= 100000) throw new IOException("The number of warehouse files exceeds the safe limit.");
                    ScriptRepositorySnapshot.NormalizePath(Path.GetRelativePath(root, path));
                    files.Add(path);
                }
            }
        }
        return files.OrderBy(p => Path.GetRelativePath(root, p).Replace('\\', '/'), StringComparer.Ordinal).ToArray();
    }

    /// <summary>
    /// Publish notifications after a successful update, ZIP import, or local directory refresh; consumer errors cannot turn successful repository updates into failures.
    /// At the same time, the single file hash cache of this instance is cleared, and subsequent reads must be recalculated according to the new text.
    /// </summary>
    public void NotifyUpdated(string directory)
    {
        try
        {
            directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
            _fileHashes.Clear();
            foreach (var registration in ReadRegistrations().Where(r => string.Equals(r.Directory, directory, StringComparison.OrdinalIgnoreCase)))
            {
                // The caller holds the source lock; the event only carries the version and does not take a snapshot of the entire position at the end of the update.
                string revision;
                if (Repository.IsValid(directory))
                {
                    using var repository = new Repository(directory);
                    revision = repository.Head.Tip?.Sha ?? throw new IOException("There are no commits available for the repository.");
                }
                else revision = ReadFileSourceInventory(registration.Directory, CancellationToken.None).Revision;
                if (RepositoryChanged is not { } changed) continue;
                foreach (EventHandler<ScriptRepositoryChangedEventArgs> handler in changed.GetInvocationList())
                    try { handler(this, new ScriptRepositoryChangedEventArgs(registration.Id, revision)); }
                    catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
            }
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
    }

    /// <summary>Generate standardized, case-fixed content identifiers. </summary>
    internal static string Hash(string value) => Hash(Encoding.UTF8.GetBytes(value));
    /// <summary> Generate SHA-256 for original content; used for source revision, archive block identity, and read verification, not task resource fingerprinting. </summary>
    internal static string Hash(byte[] value) => Convert.ToHexString(SHA256.HashData(value)).ToLowerInvariant();
    /// <summary>Check whether the full path is within the specified root directory and reject adjacent prefix directories with the same name. </summary>
    private static bool IsWithin(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        return !Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }
}
