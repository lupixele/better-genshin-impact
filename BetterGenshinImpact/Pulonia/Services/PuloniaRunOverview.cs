using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Pulonia.Models;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// Cross-instance run view of execution records (Coordinated Design 6.5): merges runs in memory of this instance (real-time), queued, active and pending archived runs in other instances <c>state.json</c> (read-only),
/// And the history directory shared by all instances; for the same running ID, the history shall prevail. The shared history and running status of each instance are cached according to modification tags, and the last read result is reused when the tags remain unchanged.
/// Do not change <see cref="IPuloniaTaskService.ListRunsAsync"/> Only look at the semantics of this instance; use this class for execution record pages, new one-stop pages and the title bar of the main instance.
/// </summary>
/// <remarks>
/// Activity runs left after other instances crash will still be displayed as state.json before it starts next time; online judgment (online.lock) belongs to the subsequent stage.
/// </remarks>
public sealed class PuloniaRunOverview
{
    /// <summary>The task service of this instance provides real-time operation in the memory of this instance. </summary>
    private readonly IPuloniaTaskService _taskService;

    /// <summary>Shared Pulonia storage, read-only access to the running status and shared history of other instances. </summary>
    private readonly PuloniaTaskStore _store;

    /// <summary>Serialize cached reads and replacements; multiple pages may be refreshed simultaneously. </summary>
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>The modification mark when the shared history was last read; empty means it has not been read yet. </summary>
    private string? _historyStamp;

    /// <summary>The last read shared history view; the record has the snapshot body removed and the snapshot was read from the history file on first access. </summary>
    private IReadOnlyList<PuloniaTaskRunView> _history = [];

    /// <summary>Cache of running status of other instances, the key is the instance directory name. </summary>
    private readonly Dictionary<string, CachedState> _states = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The instance key for this instance; its running status is not read from the file. </summary>
    public string CurrentInstanceKey { get; }

    /// <summary>
    /// Creates a cross-instance run view; no files are read during construction.
    /// </summary>
    /// <param name="taskService">Task service for this instance</param>
    /// <param name="store">Shared Pulonia Storage</param>
    /// <param name="currentInstanceKey">The instance key of this instance</param>
    public PuloniaRunOverview(IPuloniaTaskService taskService, PuloniaTaskStore store, string currentInstanceKey)
    {
        PuloniaInstanceKey.Validate(currentInstanceKey);
        _taskService = taskService;
        _store = store;
        CurrentInstanceKey = currentInstanceKey;
    }

    /// <summary>
    /// The running status of other instances and the modification marks of the shared history, only file and directory metadata are read; and the last result
    /// When <see cref="PuloniaRunOverviewResult.ChangeStamp"/> is different, it needs to be read again. Changes to this instance are notified by <see cref="IPuloniaTaskService.RunChanged"/> and do not count towards marking.
    /// </summary>
    /// <returns>Modify mark</returns>
    public string GetChangeStamp()
        => CombineStamp(_store.ListOtherInstanceStateFiles(CurrentInstanceKey), _store.GetHistoryStamp());

    /// <summary>
    /// Read all merged runs: runs for this instance are taken from memory (live), unarchived runs of other instances are taken from their state.json, and archived ones are taken from shared history.
    /// Shared history and running status reuse cache that are marked unchanged; running status files that cannot be read are skipped and explained in the results.
    /// </summary>
    /// <param name="ct">Cancel token</param>
    /// <returns>Run in reverse order of submission time, unreadable running status file and modification mark based on this time</returns>
    public async Task<PuloniaRunOverviewResult> ListAsync(CancellationToken ct = default)
    {
        // 1. Running of this instance: The current running in the memory is in real-time state
        var local = await _taskService.ListRunsAsync(ct).ConfigureAwait(false);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // 2. Get the mark first and then read: the writing of other instances during the reading will make the changes found in the next comparison and will not be missed.
            var stateFiles = _store.ListOtherInstanceStateFiles(CurrentInstanceKey);
            var historyStamp = _store.GetHistoryStamp();
            if (historyStamp != _historyStamp)
            {
                _history = await LoadHistoryAsync(ct).ConfigureAwait(false);
                _historyStamp = historyStamp;
            }

            // 3. Unarchived runs of other instances are reused file by file and by mark.
            var (others, failures) = await ReadOtherStatesAsync(stateFiles, ct).ConfigureAwait(false);
            return new PuloniaRunOverviewResult(Merge(local, others), failures, CombineStamp(stateFiles, historyStamp));
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Runs that other instances are executing (either running or stopped), are taken from their state.json's active runs; the keys are execution instance keys. The title bar of the main instance shows the running schedule of the sub-instance.
    /// </summary>
    /// <param name="ct">Cancel token</param>
    /// <returns>Execute instance key → Activity run</returns>
    public async Task<IReadOnlyDictionary<string, PuloniaTaskRunView>> ListOtherActiveRunsAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var (others, _) = await ReadOtherStatesAsync(_store.ListOtherInstanceStateFiles(CurrentInstanceKey), ct)
                .ConfigureAwait(false);
            var active = new Dictionary<string, PuloniaTaskRunView>(StringComparer.Ordinal);
            foreach (var run in others.Where(run => run.Status is PuloniaTaskRunStatus.Running or PuloniaTaskRunStatus.Cancelling))
                active.TryAdd(run.Instance, run);
            return active;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// The key is the instance key in the scheduled trigger cursor in state.json of other instances (Coordinated Design 9.5): the trigger settings page accordingly displays that the part responsible for other instances has been "processed until 04:30".
    /// A cache marked by modification is shared with the run; there is no cursor for files that cannot be read.
    /// </summary>
    /// <param name="ct">Cancel token</param>
    /// <returns>InstanceKey → Cursor</returns>
    public async Task<IReadOnlyDictionary<string, IReadOnlyList<PuloniaTaskTriggerState>>> ListOtherTriggerCursorsAsync(
        CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await ReadOtherStatesAsync(_store.ListOtherInstanceStateFiles(CurrentInstanceKey), ct).ConfigureAwait(false);
            var cursors = new Dictionary<string, IReadOnlyList<PuloniaTaskTriggerState>>(StringComparer.Ordinal);
            foreach (var (directoryName, cached) in _states)
            {
                if (PuloniaInstanceKey.TryFromDirectoryName(directoryName) is { } instanceKey)
                    cursors[instanceKey] = cached.Cursors;
            }
            return cursors;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Merge three parts of the run: shared history takes priority (once the run is archived, the history is the final result); the run of this instance supplements the run that is not yet in the history (including those that have just been archived and have not yet been reread);
    /// Finally there are unarchived runs of other instances.
    /// </summary>
    /// <param name="local">The operation of this instance (the current operation in memory and the known history of this instance) </param>
    /// <param name="others">Other instances running </param> in state.json
    /// <returns>Run in reverse order of submission time and with non-duplicate run IDs</returns>
    private IReadOnlyList<PuloniaTaskRunView> Merge(IReadOnlyList<PuloniaTaskRunView> local, IReadOnlyList<PuloniaTaskRunView> others)
    {
        var runs = new Dictionary<string, PuloniaTaskRunView>(StringComparer.Ordinal);
        foreach (var run in _history)
            runs[run.RunId] = run;
        foreach (var run in local)
            runs.TryAdd(run.RunId, run);
        foreach (var run in others)
            runs.TryAdd(run.RunId, run);
        return runs.Values.OrderByDescending(run => run.SubmittedAt).ToArray();
    }

    /// <summary>
    /// The shared history is re-read; bad files are skipped by storage (the recovery prompt at startup is explained), the snapshot body is removed from the resident record, and the snapshot is read on demand.
    /// </summary>
    /// <param name="ct">Cancel token</param>
    /// <returns>Historical View</returns>
    private async Task<IReadOnlyList<PuloniaTaskRunView>> LoadHistoryAsync(CancellationToken ct)
    {
        var history = await _store.ListHistoryWithFailuresAsync(ct).ConfigureAwait(false);
        return history.Items.Select(record =>
        {
            var planId = record.Request.PlanId;
            var runId = record.RunId;
            return new PuloniaTaskRunView(record.WithSnapshotJson(string.Empty), isHistorical: true,
                () => LoadHistorySnapshotJson(planId, runId));
        }).ToArray();
    }

    /// <summary>
    /// Read a historical snapshot JSON on demand; when the file is no longer readable, an empty string is returned and the page is displayed as "Snapshot Unavailable".
    /// </summary>
    /// <param name="planId">Plan ID</param>
    /// <param name="runId">Run ID</param>
    private string LoadHistorySnapshotJson(string planId, string runId)
    {
        try
        {
            return _store.ReadHistoryRecord(planId, runId)?.SnapshotJson ?? string.Empty;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            return string.Empty;
        }
    }

    /// <summary>
    /// Read the running status of other instances: files with the same mark as the cache are directly reused, changed files can only be read and re-read; files that cannot be read are remembered with the same mark and fail, and try again after the file changes.
    /// Instance directories that no longer exist are removed from the cache. The caller must hold <see cref="_gate"/>.
    /// </summary>
    /// <param name="files">Running status files of other instances</param>
    /// <param name="ct">Cancel token</param>
    /// <returns>Running of other instances and unreadable files</returns>
    private async Task<(IReadOnlyList<PuloniaTaskRunView> Runs, IReadOnlyList<PuloniaTaskFileLoadFailure> Failures)>
        ReadOtherStatesAsync(IReadOnlyList<PuloniaInstanceStateFile> files, CancellationToken ct)
    {
        var runs = new List<PuloniaTaskRunView>();
        var failures = new List<PuloniaTaskFileLoadFailure>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            seen.Add(file.DirectoryName);
            if (!_states.TryGetValue(file.DirectoryName, out var cached) || cached.Stamp != file.Stamp)
            {
                cached = await ReadStateAsync(file, ct).ConfigureAwait(false);
                _states[file.DirectoryName] = cached;
            }
            runs.AddRange(cached.Runs);
            if (cached.Failure is { } failure)
                failures.Add(failure);
        }
        foreach (var removed in _states.Keys.Where(key => !seen.Contains(key)).ToArray())
            _states.Remove(removed);
        return (runs, failures);
    }

    /// <summary>
    /// Read-only access to the running status of an instance into an immutable view: queued requests, active runs, and pending archived runs.
    /// </summary>
    /// <param name="file">Run status file</param>
    /// <param name="ct">Cancel token</param>
    /// <returns>Cache item; when it cannot be read, only the failure reason </returns> is recorded
    private static async Task<CachedState> ReadStateAsync(PuloniaInstanceStateFile file, CancellationToken ct)
    {
        try
        {
            var state = await PuloniaTaskStore.ReadInstanceStateAsync(file.Path, ct).ConfigureAwait(false);
            if (state is null)
                return new CachedState(file.Stamp, [], [], null);
            var records = new List<PuloniaTaskRunRecord>(state.PendingRequests);
            if (state.ActiveRun is { } active)
                records.Add(active);
            records.AddRange(state.PendingArchives);
            // The record is not modified after being read, and the view is packaged directly; the snapshot text is read out together with state.json
            return new CachedState(file.Stamp,
                records.Select(record => new PuloniaTaskRunView(record, isHistorical: false)).ToArray(),
                state.TriggerStates.Select(cursor => cursor.Clone()).ToArray(), null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new CachedState(file.Stamp, [], [],
                new PuloniaTaskFileLoadFailure(file.Path, null, ex.Message));
        }
    }

    /// <summary>
    /// Combined modification mark: the directory name and mark of each instance's running status file, plus the shared history mark.
    /// </summary>
    /// <param name="files">Running status files of other instances</param>
    /// <param name="historyStamp">Shared history mark</param>
    private static string CombineStamp(IEnumerable<PuloniaInstanceStateFile> files, string historyStamp)
        => string.Join("|", files.Select(file => file.DirectoryName + "=" + file.Stamp)) + "#" + historyStamp;

    /// <summary>
    /// A cache entry of the running status of an instance.
    /// </summary>
    /// <param name="Stamp">File modification mark when reading</param>
    /// Run </param> in file <param name="Runs">
    /// <param name="Cursors">The scheduled trigger cursor in the file (the time at which the scheduled trigger is processed by this instance) </param>
    /// <param name="Failure">The reason when the reading cannot be made; it is empty when the reading is successful</param>
    private sealed record CachedState(string Stamp, IReadOnlyList<PuloniaTaskRunView> Runs,
        IReadOnlyList<PuloniaTaskTriggerState> Cursors, PuloniaTaskFileLoadFailure? Failure);
}
