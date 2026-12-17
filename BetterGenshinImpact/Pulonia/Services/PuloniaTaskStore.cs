using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Pulonia.Models;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// Minimal file storage of plans and presets; does not reference pages and is not responsible for execution or running status.
/// </summary>
public sealed partial class PuloniaTaskStore : IDisposable
{
    /// <summary>This process successfully saves or deletes the planned version, which is used to allow the scheduling host to refresh the configuration in time. </summary>
    private long _planChangeVersion;
    /// <summary>The read-only configuration change sequence number will not be incremented by reading or failed save or delete. </summary>
    public long PlanChangeVersion => Interlocked.Read(ref _planChangeVersion);
    /// <summary>
    /// UTF-8 has no BOM and will explicitly report an error when invalid bytes are encountered.
    /// </summary>
    private static readonly UTF8Encoding Utf8WithoutBom = new(false, true);

    /// <summary>
    /// Serialize writes to the current storage instance (as well as presets, accounts, etc. that are still read the old way).
    /// Reading of plans and running history does not wait for it: writing is atomic replacement of temporary files in the same directory plus <see cref="File.Replace(string, string, string?)"/>.
    /// Reading is opened with <see cref="FileShare.Read"/> | <see cref="FileShare.Delete"/>, replacement will not fail due to the reader handle, and the reader will only see the complete old or new version.
    /// </summary>
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>
    /// The official file is damaged during loading, and the status is taken from the backup instance running status file (full path); the next time these files are saved, the damaged official file cannot be moved to the backup to overwrite the valid backup.
    /// The state.json of each instance is recorded separately according to the path; it is only read and written within <see cref="_gate"/>, and the corresponding file is removed after being successfully saved.
    /// </summary>
    private readonly HashSet<string> _preserveStateBackups = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Cross-process write lock <c>.writer.lock</c> Retry interval (milliseconds) when occupied, used in sequence, repeat the last item after use.
    /// </summary>
    private static readonly int[] WriterLockRetryDelaysMilliseconds = [10, 20, 50, 100, 200, 400, 500];

    /// <summary>
    /// The upper limit of the total time waiting for the cross-process write lock; if it exceeds, the write will be abandoned and <see cref="IOException"/> will be thrown.
    /// </summary>
    private static readonly TimeSpan WriterLockTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// The storage root directory, which is located in User/Pulonia of the program by default.
    /// </summary>
    public string RootDirectory { get; }

    /// <summary>
    /// Creates the default storage object; the construction process does not create files or start the game.
    /// </summary>
    public PuloniaTaskStore() : this(Global.Absolute("User/Pulonia"))
    {
    }

    /// <summary>
    /// Use explicit directories to facilitate import tools and acceptance sample calls.
    /// </summary>
    public PuloniaTaskStore(string rootDirectory)
    {
        RootDirectory = Path.GetFullPath(rootDirectory);
    }

    /// <summary>
    /// Read the plan according to the stable ID; if the file is missing, null will be returned, and if the file is damaged, an error will be reported directly. Without waiting for the write gate, atomic replacement guarantees a complete version is read.
    /// </summary>
    public async Task<PuloniaTaskPlan?> LoadPlanAsync(string id, CancellationToken ct = default)
        => await ReadPlanAsync(GetPath("plans", id), id, ct).ConfigureAwait(false);

    /// <summary>
    /// Read the setting scheme; if missing, return null, do not replace it with an empty scheme.
    /// </summary>
    public async Task<PuloniaSettingsProfile?> LoadProfileAsync(string id, CancellationToken ct = default)
    {
        var path = GetPath("profiles", id);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await ReadProfileAsync(path, id, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Saves an independent copy and returns a new revision; the caller only replaces the edited model on success.
    /// </summary>
    public async Task<PuloniaTaskPlan> SavePlanAsync(PuloniaTaskPlan plan, CancellationToken ct = default)
    {
        var candidate = PuloniaTaskJson.ClonePlan(plan);
        var path = GetPath("plans", candidate.Id);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var writerLock = await AcquireWriterLockAsync(ct).ConfigureAwait(false);
            var current = await ReadPlanAsync(path, candidate.Id, ct).ConfigureAwait(false);
            CheckRevision(candidate.Revision, current?.Revision, candidate.Id);
            // The storage gate and file write lock have been held, the file is read directly, and the public read method that will re-enter _gate can no longer be called.
            await PuloniaTaskValidator.ValidatePlanReferencesAsync(candidate,
                (id, token) => ReadPlanAsync(GetPath("plans", id), id, token), ct).ConfigureAwait(false);
            candidate.Revision = checked(candidate.Revision + 1);
            await WriteAtomicallyAsync(path, PuloniaTaskJson.WritePlan(candidate), ct).ConfigureAwait(false);
            Interlocked.Increment(ref _planChangeVersion);
            return candidate;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Delete the plan and backup of the specified revision, refuse to destroy references to other saved plans, and retain the running status and history.
    /// </summary>
    public async Task DeletePlanAsync(string id, long expectedRevision, CancellationToken ct = default)
    {
        var path = GetPath("plans", id);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var writerLock = await AcquireWriterLockAsync(ct).ConfigureAwait(false);
            var current = await ReadPlanAsync(path, id, ct).ConfigureAwait(false);
            CheckRevision(expectedRevision, current?.Revision, id);

            // Check and delete shared write locks to prevent other storage instances from adding new references after checking.
            var directory = Path.GetDirectoryName(path)!;
            if (Directory.Exists(directory))
                foreach (var otherPath in Directory.EnumerateFiles(directory, "*.json"))
                {
                    var otherId = Path.GetFileNameWithoutExtension(otherPath);
                    if (otherId == id)
                        continue;
                    var other = await ReadPlanAsync(otherPath, otherId, ct).ConfigureAwait(false);
                    if (other is not null && ReferencesPlan(other.RootTask, id))
                        throw new PuloniaTaskValidationException(id,
                            $"Plan '{other.Name}' still references this plan. Please remove the reference before deleting it.");
                }

            ct.ThrowIfCancellationRequested();
            // Clean the backup first; if the cleanup fails, the official plan is still there, and the interface can retain the original editing session.
            File.Delete(path + ".bak");
            File.Delete(path);
            Interlocked.Increment(ref _planChangeVersion);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Check the plan references of all nodes, including disabling grouping to prevent invalid references when enabled later.
    /// </summary>
    private static bool ReferencesPlan(PuloniaTask task, string planId)
        => task.Source is { Kind: "plan" } source && source.PlanId == planId
           || task.Children.Any(child => ReferencesPlan(child, planId));

    /// <summary>
    /// Saves the setup scenario, using the same revision checking and full file replacement as planned; returns a copy of the new revision after saving.
    /// </summary>
    public async Task<PuloniaSettingsProfile> SaveProfileAsync(PuloniaSettingsProfile profile, CancellationToken ct = default)
    {
        var candidate = PuloniaTaskJson.CloneProfile(profile);
        var path = GetPath("profiles", candidate.Id);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var writerLock = await AcquireWriterLockAsync(ct).ConfigureAwait(false);
            var current = await ReadProfileAsync(path, candidate.Id, ct).ConfigureAwait(false);
            CheckRevision(candidate.Revision, current?.Revision, candidate.Id);
            candidate.Revision = checked(candidate.Revision + 1);
            await WriteAtomicallyAsync(path, PuloniaTaskJson.WriteProfile(candidate), ct).ConfigureAwait(false);
            return candidate;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Deletes the setup plan for the specified revision; rejects deletion if still referenced by a saved plan, and lists the referenced plans.
    /// </summary>
    public async Task DeleteProfileAsync(string id, long expectedRevision, CancellationToken ct = default)
    {
        var path = GetPath("profiles", id);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var writerLock = await AcquireWriterLockAsync(ct).ConfigureAwait(false);
            var current = await ReadProfileAsync(path, id, ct).ConfigureAwait(false);
            CheckRevision(expectedRevision, current?.Revision, id);

            // Check and delete the shared write lock; if the plan cannot be read, the reference cannot be confirmed. Click "Clearly report an error" to refuse deletion.
            var directory = Path.Combine(RootDirectory, "plans");
            if (Directory.Exists(directory))
            {
                var users = new List<string>();
                foreach (var planPath in Directory.EnumerateFiles(directory, "*.json"))
                {
                    var planId = Path.GetFileNameWithoutExtension(planPath);
                    var plan = await ReadPlanAsync(planPath, planId, ct).ConfigureAwait(false);
                    if (plan is not null && UsesProfile(plan.RootTask, id))
                        users.Add("“" + plan.Name + "”");
                }
                if (users.Count > 0)
                    throw new PuloniaTaskValidationException(id,
                        $"Plan {string.Join('、', users)} is still using this plan, please change these references before deleting them.");
            }

            ct.ThrowIfCancellationRequested();
            File.Delete(path);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Check whether all nodes (including disabled nodes) use the specified scheme.
    /// </summary>
    private static bool UsesProfile(PuloniaTask task, string profileId)
        => task.ProfileId == profileId || task.Children.Any(child => UsesProfile(child, profileId));

    /// <summary>
    /// The modification mark of the plan directory consists of the name, length and last writing time of each plan file; it will change after adding, deleting or replacing a plan.
    /// Only directory metadata is read for the scheduling host to determine whether the plan needs to be reread (including the plan saved by the child instance).
    /// </summary>
    public string GetPlanFilesStamp()
    {
        var directory = new DirectoryInfo(Path.Combine(RootDirectory, "plans"));
        if (!directory.Exists)
            return string.Empty;
        return string.Join("|", directory.EnumerateFiles("*.json")
            .Select(file => file.Name + ":" + file.Length + ":" + file.LastWriteTimeUtc.Ticks)
            .Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Lists independently edited copies of readable plans; corrupted plan files are skipped (not deleted), use <see cref="ListPlansWithFailuresAsync"/> instead when prompting the user is required.
    /// </summary>
    public async Task<IReadOnlyList<PuloniaTaskPlan>> ListPlansAsync(CancellationToken ct = default)
        => (await ListPlansWithFailuresAsync(ct).ConfigureAwait(false)).Items;

    /// <summary>
    /// Lists independently edited copies of readable plans and gives skipped corrupt files: a bad plan no longer blocks the display and scheduling of the rest of the plans.
    /// Corruption of the plan order file plan-order.json is also logged as a failure and sorted by ID. Does not wait for the write gate.
    /// </summary>
    /// <param name="ct">Cancel token. </param>
    /// <returns>The plans and files that failed to read are arranged in the display order; <see cref="PuloniaTaskFileLoadFailure.Id"/> of the failed item is the plan ID corresponding to the file name. </returns>
    public async Task<PuloniaTaskFileListResult<PuloniaTaskPlan>> ListPlansWithFailuresAsync(CancellationToken ct = default)
    {
        var directory = Path.Combine(RootDirectory, "plans");
        if (!Directory.Exists(directory))
            return PuloniaTaskFileListResult<PuloniaTaskPlan>.Empty;
        var result = new List<PuloniaTaskPlan>();
        var failures = new List<PuloniaTaskFileLoadFailure>();
        // 1. Read the plan files one by one. If any file fails, only the reason will be recorded.
        foreach (var path in Directory.EnumerateFiles(directory, "*.json"))
        {
            ct.ThrowIfCancellationRequested();
            var id = Path.GetFileNameWithoutExtension(path);
            try
            {
                PuloniaTaskValidator.ValidateId(id, path);
                // Files deleted after enumeration return null and are skipped directly.
                if (await ReadPlanAsync(path, id, ct).ConfigureAwait(false) is { } plan)
                    result.Add(plan);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failures.Add(new PuloniaTaskFileLoadFailure(path, AsValidId(id), ex.Message));
            }
        }
        // 2. The list order is editor layout metadata and does not write to any single plan and does not affect the execution of revisions; it falls back to sorting by ID when damaged.
        var catalogPath = Path.Combine(RootDirectory, "plan-order.json");
        PuloniaTaskPlanCatalog catalog;
        try { catalog = await ReadPlanCatalogAsync(ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            failures.Add(new PuloniaTaskFileLoadFailure(catalogPath, null, ex.Message));
            catalog = new PuloniaTaskPlanCatalog();
        }
        var positions = catalog.PlanOrder
            .Select((id, index) => (id, index))
            .ToDictionary(item => item.id, item => item.index, StringComparer.Ordinal);
        result.Sort((a, b) => ComparePlanOrder(a, b, positions));
        return new PuloniaTaskFileListResult<PuloniaTaskPlan>(result.AsReadOnly(), failures.AsReadOnly());
    }

    /// <summary>
    /// Saves the display order of the plan list; unknown or unsaved plan IDs can be staged and automatically ignored when reading the list.
    /// </summary>
    public async Task SavePlanOrderAsync(IReadOnlyList<string> planIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(planIds);
        var catalog = new PuloniaTaskPlanCatalog { PlanOrder = planIds.ToList() };
        ValidatePlanCatalog(catalog);

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var writerLock = await AcquireWriterLockAsync(ct).ConfigureAwait(false);
            var path = Path.Combine(RootDirectory, "plan-order.json");
            await WriteAtomicallyAsync(path, PuloniaTaskJson.Write(catalog), ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Lists independently edited copies of setup scenarios (sorted by name); corrupted scenario files are skipped and logged as failures, and the files remain on disk.
    /// </summary>
    public async Task<PuloniaTaskFileListResult<PuloniaSettingsProfile>> ListProfilesAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var directory = Path.Combine(RootDirectory, "profiles");
            if (!Directory.Exists(directory))
                return PuloniaTaskFileListResult<PuloniaSettingsProfile>.Empty;
            var result = new List<PuloniaSettingsProfile>();
            var failures = new List<PuloniaTaskFileLoadFailure>();
            foreach (var path in Directory.EnumerateFiles(directory, "*.json"))
            {
                ct.ThrowIfCancellationRequested();
                var id = Path.GetFileNameWithoutExtension(path);
                try
                {
                    PuloniaTaskValidator.ValidateId(id, path);
                    if (await ReadProfileAsync(path, id, ct).ConfigureAwait(false) is { } profile)
                        result.Add(profile);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    failures.Add(new PuloniaTaskFileLoadFailure(path, AsValidId(id), ex.Message));
                }
            }
            result.Sort((a, b) => StringComparer.CurrentCulture.Compare(a.Name, b.Name) is var byName and not 0
                ? byName
                : StringComparer.Ordinal.Compare(a.Id, b.Id));
            return new PuloniaTaskFileListResult<PuloniaSettingsProfile>(result.AsReadOnly(), failures.AsReadOnly());
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Read the running status of an instance <c>instances/&lt;Instance directory name&gt;/state.json</c>; only explicit recovery from valid backup is allowed when the official file is damaged.
    /// And remember to keep this backup the next time you save the file.
    /// </summary>
    /// <param name="instanceKey">Instance key; each instance only reads and writes its own running status </param>
    /// <param name="ct">Cancel token</param>
    public async Task<PuloniaTaskStateLoadResult> LoadStateAsync(string instanceKey, CancellationToken ct = default)
    {
        var path = GetStatePath(instanceKey);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _preserveStateBackups.Remove(path);
            var json = await ReadIfExistsAsync(path, ct).ConfigureAwait(false);
            if (json is null)
            {
                // When the official file is missing, save it and create a new official file directly. The backup remains unchanged and does not require marking.
                var backupOnlyJson = await ReadIfExistsAsync(path + ".bak", ct).ConfigureAwait(false);
                return backupOnlyJson is null
                    ? new PuloniaTaskStateLoadResult(new PuloniaTaskState(), false)
                    : new PuloniaTaskStateLoadResult(PuloniaTaskJson.ReadState(backupOnlyJson), true);
            }

            try
            {
                return new PuloniaTaskStateLoadResult(PuloniaTaskJson.ReadState(json), false);
            }
            catch (Exception primaryError) when (primaryError is Newtonsoft.Json.JsonException
                                                  or PuloniaTaskValidationException)
            {
                var backupJson = await ReadIfExistsAsync(path + ".bak", ct).ConfigureAwait(false);
                if (backupJson is null)
                    throw new PuloniaTaskValidationException(path,
                        "The official running state is corrupted and no backup is available, and automatic running has stopped.", primaryError);
                try
                {
                    var recovered = new PuloniaTaskStateLoadResult(PuloniaTaskJson.ReadState(backupJson), true);
                    // The official file is damaged: the next save will directly replace the official file. You cannot move it into a backup to overwrite this valid backup.
                    _preserveStateBackups.Add(path);
                    return recovered;
                }
                catch (Exception backupError) when (backupError is Newtonsoft.Json.JsonException
                                                     or PuloniaTaskValidationException)
                {
                    throw new PuloniaTaskValidationException(path,
                        $"Neither the official running status nor the backup can be read, and automatic operation has stopped. Backup error: {backupError.Message}",
                        primaryError);
                }
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Replace saving the running state of an instance with a complete file flushed to the underlying storage.
    /// Whether to keep existing backups is determined by the flag recorded in <see cref="LoadStateAsync"/>, and old files will no longer be read back;
    /// Therefore, when the official file is damaged, it must be loaded from this storage first (this is always the case when the task service is started), and then saved.
    /// </summary>
    /// <remarks>
    /// The instance running status is only written by this instance. The instance key has only one process under the same Windows user at the same time, so the cross-process <c>.writer.lock</c> is not taken.
    /// Only use in-process memory gate serialization; other instances will not wait for write locks because this instance frequently saves state.
    /// </remarks>
    /// <param name="instanceKey">Instance key; can only be this instance </param>
    /// <param name="state">Full state to save</param>
    /// <param name="ct">Cancel token</param>
    public async Task SaveStateAsync(string instanceKey, PuloniaTaskState state, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        var path = GetStatePath(instanceKey);
        // Only serialize once and verify the text according to the reading rules to ensure that the written file can be loaded next time.
        var json = PuloniaTaskJson.WriteState(state);
        _ = PuloniaTaskJson.ReadState(json);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await WriteAtomicallyAsync(path, json, ct, _preserveStateBackups.Contains(path)).ConfigureAwait(false);
            // The official document is now a valid version, and normal "previous version as backup" replacement will resume thereafter.
            _preserveStateBackups.Remove(path);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Writes a run history idempotently; existing runs for the same run will not be overwritten. The history directory is shared by all instances, and checking and writing are completed within <c>.writer.lock</c>.
    /// In case two instances generate the same run ID, the later writer will be rejected due to different content and the former will not be overwritten.
    /// </summary>
    public async Task ArchiveRunAsync(PuloniaTaskRunRecord record, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        PuloniaTaskValidator.ValidateId(record.Request.PlanId, "history/plan_id");
        PuloniaTaskValidator.ValidateId(record.RunId, "history/run_id");
        var candidateJson = PuloniaTaskJson.WriteRunRecord(record);
        var path = GetHistoryPath(record.Request.PlanId, record.RunId);

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var writerLock = await AcquireWriterLockAsync(ct).ConfigureAwait(false);
            var existingJson = await ReadIfExistsAsync(path, ct).ConfigureAwait(false);
            if (existingJson is not null)
            {
                var existing = PuloniaTaskJson.ReadRunRecord(existingJson);
                if (existing.RunId != record.RunId)
                    throw new PuloniaTaskValidationException(path, "The history file identity is inconsistent with the run to be archived.");
                if (!string.Equals(PuloniaTaskJson.WriteRunRecord(existing), candidateJson,
                        StringComparison.Ordinal))
                    throw new PuloniaTaskValidationException(path, "The historical content of the same run ID is inconsistent and silent overwriting is refused.");
                return;
            }
            await WriteAtomicallyAsync(path, candidateJson, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Lists all immutable run history that can be read (in reverse order by submission time); corrupt files are skipped, use <see cref="ListHistoryWithFailuresAsync"/> instead when prompting is needed.
    /// </summary>
    public async Task<IReadOnlyList<PuloniaTaskRunRecord>> ListHistoryAsync(CancellationToken ct = default)
        => (await ListHistoryWithFailuresAsync(ct).ConfigureAwait(false)).Items;

    /// <summary>
    /// Lists the entire immutable run history that can be read (in reverse order by commit time), and gives the corrupted files that were skipped.
    /// History does not participate in CD judgment. A bad file cannot make the rest of the history unviewable; bad files remain on the disk and are neither deleted nor overwritten. Does not wait for the write gate.
    /// </summary>
    /// <param name="ct">Cancel token. </param>
    /// <returns>Full history (including snapshots) and files that failed to read. </returns>
    public async Task<PuloniaTaskFileListResult<PuloniaTaskRunRecord>> ListHistoryWithFailuresAsync(CancellationToken ct = default)
    {
        var root = Path.Combine(RootDirectory, "history");
        if (!Directory.Exists(root))
            return PuloniaTaskFileListResult<PuloniaTaskRunRecord>.Empty;
        var records = new List<PuloniaTaskRunRecord>();
        var failures = new List<PuloniaTaskFileLoadFailure>();
        foreach (var path in Directory.EnumerateFiles(root, "*.json", SearchOption.AllDirectories))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                // Files that disappear after enumeration are not damaged and can be skipped directly.
                if (await ReadIfExistsAsync(path, ct).ConfigureAwait(false) is { } json)
                    records.Add(ReadHistoryJson(path, json));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failures.Add(new PuloniaTaskFileLoadFailure(path, AsValidId(Path.GetFileNameWithoutExtension(path)), ex.Message));
            }
        }
        return new PuloniaTaskFileListResult<PuloniaTaskRunRecord>(
            records.OrderByDescending(item => item.SubmittedAt).ToArray(), failures.AsReadOnly());
    }

    /// <summary>
    /// Read a complete history (including snapshots) according to the plan and run ID for on-demand reading such as continued running. Does not wait for the write gate.
    /// </summary>
    /// <param name="planId">Historical plan ID. </param>
    /// <param name="runId">Run ID. </param>
    /// <param name="ct">Cancel token. </param>
    /// <returns>History record; null if the file does not exist, thrown if it is damaged. </returns>
    public async Task<PuloniaTaskRunRecord?> LoadHistoryRecordAsync(string planId, string runId, CancellationToken ct = default)
    {
        var path = GetHistoryPath(planId, runId);
        return await ReadIfExistsAsync(path, ct).ConfigureAwait(false) is { } json ? ReadHistoryJson(path, json) : null;
    }

    /// <summary>
    /// Check whether this historical file <c>history/&lt;plan ID&gt;/&lt;run ID&gt;.json</c> already exists in the shared history directory; only checks whether the file exists, does not read the content, and does not wait for the write gate.
    /// When each instance generates a run ID, it uses this to avoid runs that have been written by other instances.
    /// </summary>
    /// <param name="planId">Historical plan ID. </param>
    /// <param name="runId">Run ID. </param>
    /// <returns>True if the file exists. </returns>
    public bool HistoryExists(string planId, string runId) => File.Exists(GetHistoryPath(planId, runId));

    /// <summary>
    /// Synchronously read a complete history for loading on demand when the running view first accesses the snapshot; reads the same file as <see cref="LoadHistoryRecordAsync"/>.
    /// </summary>
    /// <param name="planId">Historical plan ID. </param>
    /// <param name="runId">Run ID. </param>
    /// <returns>History record; null if the file does not exist, thrown if it is damaged. </returns>
    internal PuloniaTaskRunRecord? ReadHistoryRecord(string planId, string runId)
    {
        var path = GetHistoryPath(planId, runId);
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            using var reader = new StreamReader(stream, Utf8WithoutBom, detectEncodingFromByteOrderMarks: true);
            return ReadHistoryJson(path, reader.ReadToEnd());
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// Parse a history file and check that the file name matches the run ID.
    /// </summary>
    private static PuloniaTaskRunRecord ReadHistoryJson(string path, string json)
    {
        var record = PuloniaTaskJson.ReadRunRecord(json);
        if (!string.Equals(Path.GetFileNameWithoutExtension(path), record.RunId, StringComparison.Ordinal))
            throw new PuloniaTaskValidationException(path, "The history file name does not match the run ID.");
        return record;
    }

    /// <summary>
    /// Historical file path: The file name directly uses the readable run ID, <c>history\&lt;Plan ID&gt;\run_yyyyMMdd-HHmmss-xxxx.json</c>.
    /// </summary>
    private string GetHistoryPath(string planId, string runId)
    {
        PuloniaTaskValidator.ValidateId(planId, "history/plan_id");
        PuloniaTaskValidator.ValidateId(runId, "history/run_id");
        return Path.Combine(RootDirectory, "history", planId, runId + ".json");
    }

    /// <summary>
    /// If the file name is a legal stable ID, it is returned as is, otherwise it returns null; used to mark the corresponding plan or run in the read failure description.
    /// </summary>
    private static string? AsValidId(string id)
    {
        try
        {
            PuloniaTaskValidator.ValidateId(id, "file");
            return id;
        }
        catch (PuloniaTaskValidationException)
        {
            return null;
        }
    }

    /// <summary>
    /// Generate file path; name cannot participate in path calculation.
    /// </summary>
    private string GetPath(string folder, string id)
    {
        PuloniaTaskValidator.ValidateId(id, folder);
        return Path.Combine(RootDirectory, folder, id + ".json");
    }

    /// <summary>
    /// Exclude simultaneous writing to shared files (plans, setup plans, account directories and account progress, instance settings, run history, migrations) across storage objects or processes.
    /// Multiple instances may write at the same time. When the lock is occupied by other storage objects or processes, retries will be made in a short time at increasing intervals, and the total wait will not exceed <see cref="WriterLockTimeout"/>;
    /// <see cref="IOException"/> is thrown when the timeout is still occupied, and other open failures (permissions, disk errors, etc.) are thrown immediately.
    /// </summary>
    /// <remarks>
    /// The lock is opened with <see cref="FileShare.None"/> and cannot be reentrant within the same process: the caller cannot call a method that acquires the lock while holding the lock.
    /// Otherwise, it will fail after the time limit expires. While waiting, the caller usually still holds <see cref="_gate"/>, and other writes for this process are queued.
    /// </remarks>
    /// <param name="ct">Cancel token; stop waiting when canceling </param>
    /// <returns>The file stream holding the write lock will be unlocked when released</returns>
    internal async Task<FileStream> AcquireWriterLockAsync(CancellationToken ct = default)
    {
        Directory.CreateDirectory(RootDirectory);
        var path = Path.Combine(RootDirectory, ".writer.lock");
        var startedAt = Environment.TickCount64;
        for (var attempt = 0; ; attempt++)
        {
            // 1. Try to open exclusively; if successful, the write lock will be obtained
            IOException busy;
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException ex) when (IsSharingViolation(ex))
            {
                busy = ex;
            }

            // 2. Occupied: wait according to the increasing interval and then try again. If the remaining time is not enough, report the timeout when waiting next time.
            var delay = WriterLockRetryDelaysMilliseconds[Math.Min(attempt, WriterLockRetryDelaysMilliseconds.Length - 1)];
            if (Environment.TickCount64 - startedAt + delay > WriterLockTimeout.TotalMilliseconds)
                throw new IOException(
                    $"The Pulonia storage write lock has been occupied by other instances or programs for more than {WriterLockTimeout.TotalSeconds:0} seconds. This write was not executed. Please try again later.", busy);
            await Task.Delay(delay, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Determine whether the failure to open the file is because the file is being exclusively occupied by other handles (sharing conflict or lock conflict). Only such failures are worth retrying.
    /// </summary>
    /// <param name="exception">Exception when opening file</param>
    private static bool IsSharingViolation(IOException exception)
        => (exception.HResult & 0xFFFF) is ErrorSharingViolation or ErrorLockViolation;

    /// <summary>Win32 error code ERROR_SHARING_VIOLATION: The file is being used by another process. </summary>
    private const int ErrorSharingViolation = 32;

    /// <summary>Win32 Error Code ERROR_LOCK_VIOLATION: Part of the file has been locked by another process. </summary>
    private const int ErrorLockViolation = 33;

    /// <summary>
    /// Refuse to overwrite old revisions and mistake saved objects as new files.
    /// </summary>
    private static void CheckRevision(long expected, long? actual, string id)
    {
        if (expected != (actual ?? 0))
            throw new PuloniaTaskValidationException(id, $"Save conflict: Edit revision as{expected}, the document was revised to{actual?.ToString() ?? "does not exist"}. Please re-read and keep the current edits.");
    }

    /// <summary>
    /// Read and check whether the internal ID of the plan file is consistent with the file name.
    /// </summary>
    private static async Task<PuloniaTaskPlan?> ReadPlanAsync(string path, string id, CancellationToken ct)
    {
        var json = await ReadIfExistsAsync(path, ct).ConfigureAwait(false);
        if (json is null)
            return null;
        var plan = PuloniaTaskJson.ReadPlan(json);
        if (plan.Id != id)
            throw new PuloniaTaskValidationException(path, "File name does not match plan ID.");
        return plan;
    }

    /// <summary>
    /// Read and check the identity of the setup scheme file.
    /// </summary>
    private static async Task<PuloniaSettingsProfile?> ReadProfileAsync(string path, string id, CancellationToken ct)
    {
        var json = await ReadIfExistsAsync(path, ct).ConfigureAwait(false);
        if (json is null)
            return null;
        var profile = PuloniaTaskJson.ReadProfile(json);
        if (profile.Id != id)
            throw new PuloniaTaskValidationException(path, "File name does not match scheme ID.");
        return profile;
    }

    /// <summary>
    /// Read the plan list sequence; return an empty directory when the file has not been created, and explicitly report an error when an existing file is damaged.
    /// </summary>
    private async Task<PuloniaTaskPlanCatalog> ReadPlanCatalogAsync(CancellationToken ct)
    {
        var json = await ReadIfExistsAsync(Path.Combine(RootDirectory, "plan-order.json"), ct).ConfigureAwait(false);
        if (json is null)
            return new PuloniaTaskPlanCatalog();
        var catalog = PuloniaTaskJson.Read<PuloniaTaskPlanCatalog>(json);
        ValidatePlanCatalog(catalog);
        return catalog;
    }

    /// <summary>
    /// Verify plan directory version, quantity, ID format, and duplicates to avoid damaging metadata and causing unstable sorting.
    /// </summary>
    private static void ValidatePlanCatalog(PuloniaTaskPlanCatalog catalog)
    {
        if (catalog.SchemaVersion != PuloniaTaskPlanCatalog.CurrentSchemaVersion)
            throw new PuloniaTaskValidationException("plan-order.json", $"Plan directory format version {catalog.SchemaVersion} is not supported.");
        if (catalog.PlanOrder.Count > 10000)
            throw new PuloniaTaskValidationException("plan-order.json", "The number of planned directories exceeds the maximum number.");

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in catalog.PlanOrder)
        {
            PuloniaTaskValidator.ValidateId(id, "plan-order.json");
            if (!ids.Add(id))
                throw new PuloniaTaskValidationException("plan-order.json", $"Plan ID {id} is repeated in the display order.");
        }
    }

    /// <summary>
    /// Sort by directory position first, with undocumented plans sorted last by stable ID.
    /// </summary>
    private static int ComparePlanOrder(PuloniaTaskPlan left, PuloniaTaskPlan right,
        IReadOnlyDictionary<string, int> positions)
    {
        var leftKnown = positions.TryGetValue(left.Id, out var leftPosition);
        var rightKnown = positions.TryGetValue(right.Id, out var rightPosition);
        if (leftKnown && rightKnown)
            return leftPosition.CompareTo(rightPosition);
        if (leftKnown)
            return -1;
        if (rightKnown)
            return 1;
        return StringComparer.Ordinal.Compare(left.Id, right.Id);
    }

    /// <summary>
    /// If a regular file is missing, null will be returned directly; if the file disappears after checking, null will also be returned. The permissions or coding errors of the existing file must be retained.
    /// </summary>
    internal static async Task<string?> ReadIfExistsAsync(string path, CancellationToken ct)
    {
        // The file is allowed not to be created yet, and no exception check is performed first to avoid the normal process from triggering the debugger's first-chance exception breakpoint.
        if (!File.Exists(path))
            return null;
        try
        {
            // Allows official files to be completely replaced; open handles still read the original version.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 4096, FileOptions.Asynchronous);
            using var reader = new StreamReader(stream, Utf8WithoutBom, detectEncodingFromByteOrderMarks: true);
            return await reader.ReadToEndAsync(ct).ConfigureAwait(false);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// Write temporary files in the same directory, refresh them to the underlying storage, then replace and retain the previous version.
    /// </summary>
    internal static async Task WriteAtomicallyAsync(string path, string json, CancellationToken ct,
        bool preserveExistingBackup = false)
    {
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        // The temporary name has nothing to do with the target name to avoid superimposing a GUID on a long file name.
        var temporaryPath = Path.Combine(directory, ShortId.NewTemporaryName());
        try
        {
            var bytes = Utf8WithoutBom.GetBytes(json);
            using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous))
            {
                await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
                await stream.FlushAsync(ct).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }
            ct.ThrowIfCancellationRequested();

            // Replacement is the submission point; after submission, even if the token happens to be canceled, it should return a save success.
            // File.Replace is always used when the target already exists: the replacement can also be completed when the reader is opened with FileShare.Delete (the overwriting Move will fail due to the reader handle).
            if (File.Exists(path) && preserveExistingBackup)
                File.Replace(temporaryPath, path, null);
            else if (File.Exists(path))
                File.Replace(temporaryPath, path, path + ".bak");
            else
                File.Move(temporaryPath, path);
        }
        finally
        {
            // Only the temporary files created this time will be cleaned up, and the original save exception will not be overwritten in case of failure.
            try
            {
                File.Delete(temporaryPath);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// The synchronization resources are released after the host stops using the storage.
    /// </summary>
    public void Dispose() => _gate.Dispose();
}
