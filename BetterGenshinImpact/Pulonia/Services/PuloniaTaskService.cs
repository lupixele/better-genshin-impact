using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Pulonia.Executors;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Service;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// Pulonia coordinator for this instance: one for each instance (main instance, desktop clone, Yuanyuanshin instance), the snapshot is fixed when submitting,
/// The running of this instance enters the serial queue of this instance, only one run is executed at a time, the running status of this instance is updated and canceled in coordination; different instances are parallelized.
/// The running state exists <c>instances/&lt;Instance directory name&gt;/state.json</c>, which is only written by this instance; the history directory is shared by all instances.
/// The run always submits its instances for execution; the runs of the main instance that are "run on" the entire delivery (<c>pulonia.run.submit</c>) are submitted locally and queued by the coordinator of the child instance.
/// The source is recorded as <see cref="PuloniaTaskRequest.DispatchSource"/>, and subsequent arrangement and placement are completed in the sub-instance.
/// </summary>
public sealed partial class PuloniaTaskService : IPuloniaTaskService, IAsyncDisposable
{
    /// <summary>
    /// Prevent exception calls from setting up an excessively long total running timer for the coordinator.
    /// </summary>
    private const double MaxRunTimeoutSeconds = 7 * 24 * 60 * 60;

    /// <summary>
    /// The maximum number of corrupt history files listed in the recovery prompt.
    /// </summary>
    private const int MaxListedHistoryFailures = 3;

    /// <summary>
    /// Read the storage entry of the saved plan.
    /// </summary>
    private readonly PuloniaTaskStore _store;

    /// <summary>
    /// Preparation entry for fixed references, parameters and resource versions.
    /// </summary>
    private readonly PuloniaTaskBuilder _builder;

    /// <summary>
    /// Find unique executors by task type.
    /// </summary>
    private readonly IReadOnlyDictionary<string, IPuloniaTaskExecutor> _executors;

    /// <summary>
    /// Capability definitions found by task type to determine whether a game session is required.
    /// </summary>
    private readonly IReadOnlyDictionary<string, PuloniaTaskDefinition> _definitions;

    /// <inheritdoc />
    public IReadOnlyList<PuloniaTaskDefinition> Definitions { get; }

    /// <inheritdoc />
    public string? RecoveryNotice { get; private set; }

    /// <summary>
    /// Node execution, account preparation and UID reading in this process game; all operations are executed in the game of this instance.
    /// </summary>
    private readonly PuloniaLocalNodeRunner _localNodes;

    /// <summary>
    /// Forward external stop signals received during the run to this Pulonia run.
    /// </summary>
    private readonly TaskStopService _taskStopService;

    /// <summary>
    /// Records skipped corruption history, unarchivable runs, and other issues that do not block runs.
    /// </summary>
    private readonly ILogger<PuloniaTaskService> _logger;

    /// <summary>
    /// The signal that wakes up the only consumption loop: the commit is only responsible for notification, and the consumer picks the queued requests that are still valid from <see cref="_runs"/> every time it wakes up.
    /// No release: A late notification will be thrown after release, and it has no waiting handle that needs to be released.
    /// </summary>
    private readonly SemaphoreSlim _queueSignal = new(0);

    /// <summary>
    /// Runs within the current process that have not yet been archived: queued, executing, and runs that failed to be written to history after completion.
    /// </summary>
    private readonly Dictionary<string, RunState> _runs = new(StringComparer.Ordinal);

    /// <summary>
    /// Read-only index of archived history by run ID; records have the snapshot body removed, and snapshots are read from the history file on demand.
    /// </summary>
    private readonly Dictionary<string, PuloniaTaskRunRecord> _history = new(StringComparer.Ordinal);

    /// <summary>
    /// Protect <see cref="_runs"/>, <see cref="_history"/> and the variable fields of each run; the number of runs is only single digits, one lock is enough, no other locks are nested.
    /// </summary>
    private readonly object _runsGate = new();

    /// <summary>
    /// In this example, the memory copy of state.json and the only write entry include fusing on write failure.
    /// </summary>
    private readonly PuloniaTaskRunStateStore _runState;

    /// <summary>
    /// Signaling the completion of state and history restoration; all public operations stop progressing on failure.
    /// </summary>
    private readonly Task _initialization;

    /// <summary>
    /// Queue reads and current runs are terminated when the app is closed.
    /// </summary>
    private readonly CancellationTokenSource _shutdown = new();

    /// <summary>
    /// The only consumption cycle of this instance's queue.
    /// </summary>
    private readonly Task _worker;

    /// <summary>
    /// Prevent repeated asynchronous releases.
    /// </summary>
    private int _disposeStarted;

    /// <inheritdoc />
    public event EventHandler<PuloniaTaskRunChangedEventArgs>? RunChanged;

    /// <summary>
    /// Establish the coordinator of this instance, verify the executor registration, load the running status and shared history of this instance, and start a consumption cycle that does not touch the game environment.
    /// </summary>
    /// <param name="store">Planning and Status Storage</param>
    /// <param name="builder">Run snapshot preparation</param>
    /// <param name="executors">Executor of this process</param>
    /// <param name="gameTaskCoordinator">Game Node Coordinator</param>
    /// <param name="taskStopService">Local Stop Signal</param>
    /// <param name="timeProvider">Clock</param>
    /// <param name="accountSwitcher">Account switching and verification</param>
    /// <param name="logger">Log; no record if empty </param>
    /// <param name="accountService">The account directory is the current account of the instance, and its instance key determines which instance's running status is read and written; if it is empty, use the same storage as the main instance to create </param>
    public PuloniaTaskService(PuloniaTaskStore store, PuloniaTaskBuilder builder,
        IEnumerable<IPuloniaTaskExecutor> executors, PuloniaGameTaskCoordinator gameTaskCoordinator,
        TaskStopService taskStopService, TimeProvider? timeProvider = null,
        IPuloniaGenshinAccountSwitcher? accountSwitcher = null,
        ILogger<PuloniaTaskService>? logger = null, IPuloniaAccountService? accountService = null)
    {
        _store = store;
        _builder = builder;
        _accounts = accountService ?? new PuloniaAccountService(store, new PuloniaInstanceKeyProvider(PuloniaInstanceKey.Primary));
        // Each instance only reads and writes its own instances/<实例目录名>/state.json
        _runState = new PuloniaTaskRunStateStore(store, _accounts.CurrentInstanceKey);
        _localNodes = new PuloniaLocalNodeRunner(gameTaskCoordinator, accountSwitcher);
        _taskStopService = taskStopService;
        _logger = logger ?? NullLogger<PuloniaTaskService>.Instance;
        _timeProvider = timeProvider ?? TimeProvider.System;
        var executorMap = new Dictionary<string, IPuloniaTaskExecutor>(StringComparer.Ordinal);
        var definitionMap = new Dictionary<string, PuloniaTaskDefinition>(StringComparer.Ordinal);
        foreach (var executor in executors)
        {
            foreach (var definition in executor.Definitions)
            {
                if (!executorMap.TryAdd(definition.TaskType, executor)
                    || !definitionMap.TryAdd(definition.TaskType, definition))
                    throw new InvalidOperationException($"Pulonia task type {definition.TaskType} Duplicate registration of executor.");
            }
        }
        _executors = executorMap;
        _definitions = definitionMap;
        Definitions = definitionMap.Values.ToList().AsReadOnly();
        // All instances are coordinators: restore the running status and shared history of this instance, and then consume the queue of this instance
        _initialization = InitializePersistentStateAsync();
        _worker = ProcessQueueAsync();
    }

    /// <inheritdoc />
    public Task<string> EnqueueAsync(PuloniaTaskRequest request, CancellationToken ct = default)
        => EnqueueCoreAsync(request, null, ct);

    /// <inheritdoc />
    public Task<string> EnqueueDispatchedAsync(string planId, long planRevision, string? targetTaskId,
        CancellationToken ct = default)
        // Go through the same entrance as local submission: the revision number is checked at the same step of reading the plan and fixing the snapshot. The same plan is used for verification and snapshot.
        => EnqueueCoreAsync(new PuloniaTaskRequest
        {
            PlanId = planId,
            TargetTaskId = targetTaskId,
            Source = PuloniaTaskRequest.DispatchSource
        }, null, ct, planRevision);

    /// <summary>After preparation is completed, submit the request and trigger cursor as the same durable state. </summary>
    /// <param name="request">Caller request</param>
    /// <param name="updateTrigger">Trigger cursor modification for the same write as the request; manual submission is empty</param>
    /// <param name="ct">Cancel token</param>
    /// <param name="expectedPlanRevision">The plan revision number required when delivering the master instance; if it is empty, it will not be checked</param>
    private async Task<string> EnqueueCoreAsync(PuloniaTaskRequest request,
        Action<PuloniaTaskState, string>? updateTrigger, CancellationToken ct, long? expectedPlanRevision = null)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposeStarted) != 0, this);
        await _initialization.WaitAsync(ct).ConfigureAwait(false);
        _runState.ThrowIfFailed();
        // When the server offset is added to the queue, it is first filled in according to the general configuration (UI, timing, hotkeys, command line, and main instance delivery all pass here), and the value of the caller is overwritten;
        // After the running account is determined at the start of the run, it is changed to the server time zone of the account. Runs that do not include game nodes and do not have a running account retain this value. Continue running using the original request.
        var validatedRequest = CloneAndValidateRequest(request, serverUtcOffsetMinutes: PuloniaServerTime.GetUtcOffsetMinutes());
        var (plan, fixedRequest, snapshot) = await PrepareRunAsync(validatedRequest, ct, expectedPlanRevision).ConfigureAwait(false);

        // The execution instance is always this instance: the run is executed only on the instance that submitted it
        var state = new RunState(CreateRunId(fixedRequest.PlanId), fixedRequest, plan.Name, snapshot)
        {
            Instance = _accounts.CurrentInstanceKey
        };
        var stopCurrent = fixedRequest.TriggerId is not null && fixedRequest.BusyPolicy == PuloniaTaskBusyPolicy.StopCurrent;
        try
        {
            // The request is only added to the running collection after the durable write is successful, and will not be brought into state.json by other writes when it fails.
            await PersistStateAsync(ct, candidate => updateTrigger?.Invoke(candidate, state.RunId), state, () =>
            {
                // Stop the current run before making new requests visible to consumers: new requests will not be picked up before StopAll and be canceled by their own stop signal.
                // At this time, the status gate is still held, and the stopped operation cannot be completed until the end of this submission. Therefore, the consumer must see the new request first.
                if (stopCurrent)
                    _taskStopService.StopAll(TaskStopReason.UserRequested);
                lock (_runsGate)
                    _runs.Add(state.RunId, state);
            }).ConfigureAwait(false);
        }
        catch
        {
            state.Cancellation.Dispose();
            throw;
        }
        _queueSignal.Release();
        RaiseRunChanged(state.RunId);
        return state.RunId;
    }

    /// <summary>
    /// Read the saved plan and fix the running snapshot; submission and running preview are shared to ensure that the preview and actual running use the same snapshot rules.
    /// When the plan specifies an account, the snapshot fixes the account when preparing (the same as the normal plan and one-stop); when following the current account, the running account is determined when the run starts.
    /// </summary>
    /// <param name="fixedRequest">Verified and fixed server time zone request. </param>
    /// <param name="ct">Cancel token. </param>
    /// <param name="expectedPlanRevision">The plan revision number required when delivering the master instance; if it is empty, it will not be checked. </param>
    /// <returns>Plans, requests and snapshots. </returns>
    /// <exception cref="InvalidOperationException">The plan revision number is inconsistent with the one when it was issued. </exception>
    private async Task<(PuloniaTaskPlan Plan, PuloniaTaskRequest Request, PuloniaTaskSnapshot Snapshot)> PrepareRunAsync(
        PuloniaTaskRequest fixedRequest, CancellationToken ct, long? expectedPlanRevision = null)
    {
        var plan = await _store.LoadPlanAsync(fixedRequest.PlanId, ct).ConfigureAwait(false)
                   ?? throw new PuloniaTaskValidationException(fixedRequest.PlanId, "The plan to run does not exist.");
        // Delivered by the main instance: The shared plan is rejected when it is modified after being saved by the main instance to avoid running according to content that the user has not seen.
        if (expectedPlanRevision is { } revision && plan.Revision != revision)
            throw new InvalidOperationException("Plan has changed, please run again.");

        // Snapshots are fixed before being queued; subsequent edits to plans, settings, account directories, or call parameters will not change queued runs.
        var snapshot = await _builder.BuildAsync(plan, new PuloniaTaskBuildOptions
        {
            Definitions = _definitions.Values.ToList(),
            BaseDirectory = AppContext.BaseDirectory,
            TargetTaskId = fixedRequest.TargetTaskId,
            ParameterOverrides = fixedRequest.ParameterOverrides
        }, ct).ConfigureAwait(false);
        return (plan, fixedRequest, snapshot);
    }

    /// <summary>
    /// Entry to generate candidate run IDs; generated by local time and random suffix by default, unit tests can be replaced with a fixed sequence to verify duplication checking.
    /// </summary>
    internal Func<DateTimeOffset, string> RunIdGenerator { get; init; } = PuloniaId.NewRunId;

    /// <summary>
    /// Generate an unused run ID: compare it with the run and loaded history of this instance, and check whether there is already a history file with the same name for the plan in the shared history directory
    /// (History written by other instances after this instance is started is not in memory); regenerated when any is repeated.
    /// </summary>
    /// <param name="planId">The plan ID of the new run, and the historical files are stored in different directories according to the plan. </param>
    private string CreateRunId(string planId)
    {
        while (true)
        {
            string runId;
            lock (_runsGate)
            {
                runId = RunIdGenerator(_timeProvider.GetLocalNow());
                if (_runs.ContainsKey(runId) || _history.ContainsKey(runId))
                    continue;
            }
            // File checking is performed outside the lock, and disk access is not performed within the running set lock.
            if (!_store.HistoryExists(planId, runId))
                return runId;
        }
    }

    /// <inheritdoc />
    public async Task<PuloniaTaskRunView> GetRunAsync(string runId, CancellationToken ct = default)
    {
        await _initialization.WaitAsync(ct).ConfigureAwait(false);
        lock (_runsGate)
        {
            if (_runs.TryGetValue(runId, out var state))
                return state.CreateView();
            if (_history.TryGetValue(runId, out var record))
                return CreateHistoryView(record);
        }
        throw new KeyNotFoundException($"Pulonia run {runId} does not exist.");
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PuloniaTaskRunView>> ListRunsAsync(CancellationToken ct = default)
    {
        await _initialization.WaitAsync(ct).ConfigureAwait(false);
        var views = new List<PuloniaTaskRunView>();
        lock (_runsGate)
        {
            views.AddRange(_runs.Values.Select(state => state.CreateView()));
            views.AddRange(_history.Values.Select(CreateHistoryView));
        }
        return views.OrderByDescending(view => view.SubmittedAt).ToArray();
    }

    /// <inheritdoc />
    public async Task<PuloniaTaskRunView> WaitForCompletionAsync(string runId, CancellationToken ct = default)
    {
        await _initialization.WaitAsync(ct).ConfigureAwait(false);
        RunState? state;
        PuloniaTaskRunRecord? record;
        lock (_runsGate)
        {
            _runs.TryGetValue(runId, out state);
            _history.TryGetValue(runId, out record);
        }
        if (state is not null)
            return await state.Completion.Task.WaitAsync(ct).ConfigureAwait(false);
        return record is not null
            ? CreateHistoryView(record)
            : throw new KeyNotFoundException($"Pulonia run {runId} does not exist.");
    }

    /// <inheritdoc />
    public async Task CancelAsync(string runId, CancellationToken ct = default)
    {
        if (await RequestCancelCoreAsync(runId, ct).ConfigureAwait(false) is { } state)
            await state.Completion.Task.WaitAsync(ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task RequestCancelAsync(string runId, CancellationToken ct = default)
        // Only cancellations are issued: the queued request becomes canceled here and archived, the executing run is subsequently exited by the executor without waiting for it to finish
        => await RequestCancelCoreAsync(runId, ct).ConfigureAwait(false);

    /// <summary>
    /// Issue a cancellation: Queued requests are directly converted to canceled and archived; running cancellation tokens in execution are subsequently exited by the executor.
    /// </summary>
    /// <param name="runId">Run ID</param>
    /// <param name="ct"> Waiting for initialized cancellation token </param>
    /// <returns>A run that still needs to be completed; null if it has been completed or archived</returns>
    /// <exception cref="KeyNotFoundException">Run does not exist </exception>
    private async Task<RunState?> RequestCancelCoreAsync(string runId, CancellationToken ct)
    {
        await _initialization.WaitAsync(ct).ConfigureAwait(false);
        RunState? state;
        var completeQueuedCancellation = false;
        lock (_runsGate)
        {
            if (!_runs.TryGetValue(runId, out state))
            {
                // The archived history has long since ended and there is no need to cancel it.
                if (_history.ContainsKey(runId))
                    return null;
                throw new KeyNotFoundException($"Pulonia run {runId} does not exist.");
            }
            if (IsTerminal(state.Status))
                return null;
            if (state.Status == PuloniaTaskRunStatus.Queued)
            {
                state.Status = PuloniaTaskRunStatus.Cancelled;
                state.Message = "The queued request was canceled and no executors were started.";
                state.FinishedAt = DateTimeOffset.UtcNow;
                completeQueuedCancellation = true;
            }
        }

        if (completeQueuedCancellation)
            await CompleteStateAsync(state).ConfigureAwait(false);
        else
            RequestCancellation(state, TaskStopReason.UserRequested);
        return state;
    }

    /// <inheritdoc />
    public async Task<string> ResumeAsync(string runId, string? startTaskAddress = null,
        bool allowUncertainReplay = false, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposeStarted) != 0, this);
        await _initialization.WaitAsync(ct).ConfigureAwait(false);
        _runState.ThrowIfFailed();
        PuloniaTaskRunRecord? summary;
        lock (_runsGate)
            _history.TryGetValue(runId, out summary);
        // The resident history does not include snapshots, and the complete history file can be read on demand during continued operations.
        // The history directory is shared by all instances: runs archived by other instances after this instance was started are not in the resident index and are looked up in the shared history by run ID.
        var source = summary is not null
            ? await _store.LoadHistoryRecordAsync(summary.Request.PlanId, runId, ct).ConfigureAwait(false)
              ?? throw new KeyNotFoundException($"The history file for Pulonia history run {runId} no longer exists.")
            : await _store.FindHistoryRecordAsync(runId, ct).ConfigureAwait(false)
              ?? throw new KeyNotFoundException($"Pulonia historical run {runId} does not exist.");

        var snapshot = PuloniaTaskJson.ReadSnapshot(source.SnapshotJson);
        await ValidateSnapshotResourcesAsync(snapshot.RootTask, ct).ConfigureAwait(false);
        var allAddresses = EnumerateLeafTasks(snapshot.RootTask).Select(task => task.TaskAddress)
            .ToHashSet(StringComparer.Ordinal);
        if (startTaskAddress is not null && !allAddresses.Contains(startTaskAddress))
            throw new PuloniaTaskValidationException(startTaskAddress, "The selected node is not in the historical running snapshot.");

        // It shares the same judgment as the confirmation prompt on the history page: the operation is pending, or the result of the last attempt on any node is uncertain.
        if (PuloniaTaskRunClassifier.RequiresReplayConfirmation(source.Status, source.NodeResults) && !allowUncertainReplay)
            throw new PuloniaTaskValidationException(source.RunId,
                "Historical runs contain unverified results and cannot be automatically replayed; please clearly select the starting node after verifying the game status.");

        var completed = source.NodeResults
            .Where(item => item.Status == PuloniaTaskNodeStatus.Succeeded
                           && item.OutcomeKind == PuloniaTaskOutcomeKind.Succeeded)
            .Select(item => item.TaskAddress)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (startTaskAddress is not null)
        {
            completed.Clear();
            foreach (var task in EnumerateLeafTasks(snapshot.RootTask))
            {
                if (task.TaskAddress == startTaskAddress)
                    break;
                completed.Add(task.TaskAddress);
            }
        }

        // Manual continuation is a new authorization and cannot inherit the old trigger window, configuration version or "stop current" policy.
        var resumeRequest = CloneAndValidateRequest(new PuloniaTaskRequest
        {
            PlanId = source.Request.PlanId, TargetTaskId = source.Request.TargetTaskId,
            // The continued run uses the server offset of the original run (the server time zone of the original running account), and the CD period is consistent with the original run.
            ServerUtcOffsetMinutes = source.Request.ServerUtcOffsetMinutes,
            TimeoutSeconds = source.Request.TimeoutSeconds, ParameterOverrides = source.Request.ParameterOverrides,
            Source = "resume"
        });
        // The continuation is executed on the instance that initiated the continuation (the original run may come from any instance), and the execution instance is recorded as this instance;
        // The original running account will be used for continued running: the specified account will be verified according to the original verification UID; when following the current account, the current account of the instance will be verified to be the same as the original running account before starting to run.
        var state = new RunState(CreateRunId(resumeRequest.PlanId), resumeRequest, source.PlanName, snapshot, source.SnapshotJson,
            completed, startTaskAddress, source.RunId)
        {
            Instance = _accounts.CurrentInstanceKey,
            VerifiedUid = IsSwitchedAccount(snapshot) ? source.VerifiedUid : null,
            AccountId = source.AccountId
        };
        try
        {
            await PersistStateAsync(ct, addition: state, committed: () =>
            {
                lock (_runsGate)
                    _runs.Add(state.RunId, state);
            }).ConfigureAwait(false);
        }
        catch
        {
            state.Cancellation.Dispose();
            throw;
        }
        _queueSignal.Release();
        RaiseRunChanged(state.RunId);
        return state.RunId;
    }

    /// <summary>
    /// Restore this instance's running state, outstanding queue, and shared immutable history; legacy activity runs are not automatically replayed.
    /// Corrupted history files and unarchivable runs are only skipped and prompted, but do not prevent startup.
    /// </summary>
    private async Task InitializePersistentStateAsync()
    {
        var ct = _shutdown.Token;
        var notices = new List<string>();
        // Each prompt takes effect immediately: the page may read the recovery prompt before initialization is complete.
        void Notify(string notice)
        {
            notices.Add(notice);
            RecoveryNotice = string.Join(" ", notices);
        }

        // 1. Current status: roll back from backup when official file is damaged
        if (await _runState.LoadAsync(ct).ConfigureAwait(false))
            Notify("The running status has been rolled back from backup; game operations during the rollback period need to be verified.");

        // 2. History: Read one by one, skip bad files and prompt; remove the snapshot text from the resident memory record, and read the snapshot on demand
        var history = await _store.ListHistoryWithFailuresAsync(ct).ConfigureAwait(false);
        lock (_runsGate)
        {
            foreach (var record in history.Items)
                _history[record.RunId] = record.WithSnapshotJson(string.Empty);
        }
        if (history.Failures.Count > 0)
        {
            foreach (var failure in history.Failures)
                _logger.LogWarning("Skip unreadable Pulonia run history {Path}: {Message}", failure.Path, failure.Message);
            Notify($"There are {history.Failures.Count} pieces of running history that cannot be read and have been skipped (the files are still retained and can be viewed after repairing and restarting):"
                        + string.Join("；", history.Failures.Take(MaxListedHistoryFailures))
                        + (history.Failures.Count > MaxListedHistoryFailures ? "……" : "。"));
        }

        // 3. Queued requests are restored to the running set; subsequent writes will rebuild the queue according to the running set.
        var loaded = _runState.Current;
        lock (_runsGate)
        {
            foreach (var queuedRecord in loaded.PendingRequests)
                _runs[queuedRecord.RunId] = RunState.FromRecord(queuedRecord);
        }

        // 4. The active runs left by the last process in this instance can only be converted to interruptions and will never be inferred as successful or not executed.
        // First run the file as a file to be archived. If the archive fails or crashes again and is retried, the content will remain unchanged and will not conflict with the written history.
        if (loaded.ActiveRun is { } active)
        {
            var interrupted = active.WithSnapshotJson(active.SnapshotJson);
            interrupted.Status = PuloniaTaskRunStatus.Interrupted;
            interrupted.Message = "If the application is interrupted during operation, the original snapshot can be used to continue the unfinished node.";
            interrupted.FinishedAt = DateTimeOffset.UtcNow;
            // The current address is only updated in the memory, and the value placed in the disk may be out of date and is not displayed as the interrupt location.
            interrupted.CurrentTaskAddress = null;
            await PersistStateAsync(ct, candidate => candidate.PendingArchives.Add(interrupted)).ConfigureAwait(false);
        }
        // Interrupted operations that have not been archived before are still waiting to be archived, and are notified here.
        if (_runState.Current.PendingArchives.Any(item => item.Status == PuloniaTaskRunStatus.Interrupted))
            Notify("The last run that did not end normally was detected and has been retained as a resumable history.");

        // 5. Archive to be archived and run; a single failure is retained in the archive to be archived and will be retried next time.
        var archived = new HashSet<string>(StringComparer.Ordinal);
        foreach (var record in _runState.Current.PendingArchives)
        {
            try
            {
                await _store.ArchiveRunAsync(record, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Pulonia run {RunId} failed to archive and remains in pending archive state", record.RunId);
                Notify($"Run {record.RunId} Unable to write history, it has been kept in the running state, try again next time: {ex.Message}");
                continue;
            }
            archived.Add(record.RunId);
            lock (_runsGate)
                _history[record.RunId] = record.WithSnapshotJson(string.Empty);
        }

        // 6. Write once: remove archived items; when rolling back from backup, write the valid status back to the official file at the same time
        await PersistStateAsync(ct, candidate => candidate.PendingArchives.RemoveAll(item => archived.Contains(item.RunId)))
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Write the running collection of this instance together with optional modifications to the state.json of this instance; all state writes in the service pass here and are submitted serially by the running state store.
    /// </summary>
    /// <param name="ct">Waiting and saving token </param>
    /// <param name="update">Additional modifications to candidate status (cursor, pending archive) </param>
    /// <param name="addition"> New requests that have not been added to the running collection and will be placed with this write </param>
    /// <param name="committed">Callback </param> executed in the status gate after successful writing
    private Task PersistStateAsync(CancellationToken ct, Action<PuloniaTaskState>? update = null,
        RunState? addition = null, Action? committed = null)
        => _runState.MutateAsync(candidate =>
        {
            update?.Invoke(candidate);
            ProjectRuns(candidate, addition);
        }, ct, committed);

    /// <summary>
    /// Queued requests and unique active runs in the candidate state are reconstructed by run set; ended runs are managed separately by the to-be-archived list.
    /// </summary>
    /// <param name="candidate">Candidate state, its set is the new copy </param> written this time
    /// <param name="addition">Requests added with this write that have not yet been added to the running collection</param>
    private void ProjectRuns(PuloniaTaskState candidate, RunState? addition)
    {
        candidate.PendingRequests.Clear();
        candidate.ActiveRun = null;
        lock (_runsGate)
        {
            var states = addition is null ? _runs.Values : _runs.Values.Append(addition);
            foreach (var state in states.OrderBy(item => item.SubmittedAt))
            {
                if (state.Status == PuloniaTaskRunStatus.Queued)
                    candidate.PendingRequests.Add(state.ToRecord());
                // In this example, only one run of the serial queue is executing or stopped at the same time.
                else if (state.Status is PuloniaTaskRunStatus.Running or PuloniaTaskRunStatus.Cancelling)
                    candidate.ActiveRun = state.ToRecord();
            }
        }
    }

    /// <summary>
    /// Use an independent limited time limit to save key progress and do not reuse canceled business tokens.
    /// </summary>
    private async Task PersistCriticalStateAsync()
    {
        using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await PersistStateAsync(cleanup.Token).ConfigureAwait(false);
    }

    /// <summary>
    /// The only consumption loop of this instance's queue: each time it is awakened, the currently executable queued requests are executed in order according to priority; the failure of any run will not terminate the subsequent queue.
    /// </summary>
    private async Task ProcessQueueAsync()
    {
        try
        {
            await _initialization.ConfigureAwait(false);
            while (true)
            {
                // The queue of this instance: only one run is executed at a time, and the next one is picked after the end; other instances have their own queues, running in parallel with this instance.
                // The runs sent by the master instance to this instance and the runs submitted locally are queued in the same queue.
                // Requests with invalid or expired configurations are archived first during admission, and then subsequent requests are processed.
                while (!_shutdown.IsCancellationRequested && PickNextQueuedRun() is { } state)
                {
                    if (await AdmitQueuedRunAsync(state).ConfigureAwait(false))
                        await ExecuteRunAsync(state).ConfigureAwait(false);
                    if (_runState.Failure is not null) return;
                }
                await _queueSignal.WaitAsync(_shutdown.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
        {
            // The application is closed by DisposeAsync to uniformly converge the unfinished requests to the final state.
        }
    }

    /// <summary>
    /// Select the next executable queued request: the request triggered by "Stop Current" is given priority, and the others are in order of submission time.
    /// Admission review will move invalid requests to a closed state, so the loop will not pick the same request over and over again.
    /// </summary>
    /// <returns>The next queued request; null if none. </returns>
    private RunState? PickNextQueuedRun()
    {
        lock (_runsGate)
            return _runs.Values.Where(item => item.Status == PuloniaTaskRunStatus.Queued)
                .OrderByDescending(item => item.Request.BusyPolicy == PuloniaTaskBusyPolicy.StopCurrent)
                .ThenBy(item => item.SubmittedAt).FirstOrDefault();
    }

    /// <summary>
    /// The snapshot tree is executed sequentially within the total request time limit, and the final status is determined uniformly after the executor completes cleanup.
    /// </summary>
    private async Task ExecuteRunAsync(RunState state)
    {
        lock (_runsGate)
        {
            if (IsTerminal(state.Status))
                return;
            state.Status = PuloniaTaskRunStatus.Running;
            state.StartedAt = DateTimeOffset.UtcNow;
            state.Message = "Execution is starting.";
        }
        try
        {
            await PersistCriticalStateAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _runState.ReportFailure(ex);
            lock (_runsGate)
            {
                state.Status = PuloniaTaskRunStatus.NeedsAttention;
                state.Message = "Unable to persist activity run, task executor not started:" + ex.Message;
                state.FinishedAt = DateTimeOffset.UtcNow;
            }
            await CompleteStateAsync(state).ConfigureAwait(false);
            return;
        }
        RaiseRunChanged(state.RunId);

        // The stop hotkey, screenshot stop, and application close of this instance apply to all runs of this instance (including runs issued by the main instance)
        using var stopRegistration = _taskStopService.Register(reason => RequestCancellation(state, reason));
        // When the total time limit is not configured, the scheduled cancellation signal is not created; user stop, game exit, and host shutdown are still canceled normally.
        using var timeoutCancellation = state.Request.TimeoutSeconds is { } runTimeout
            ? new CancellationTokenSource(TimeSpan.FromSeconds(runTimeout))
            : new CancellationTokenSource();
        using var runCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            state.Cancellation.Token, timeoutCancellation.Token, _shutdown.Token);
        Exception? error = null;
        try
        {
            // When running a game node, determine the running account before executing the first node (follow the current account or specify the account)
            await PrepareRunAccountAsync(state, runCancellation.Token).ConfigureAwait(false);
            // The conclusion of node failure is recorded in the running status, and the orchestration signal returned by the root node no longer participates in the final decision.
            await ExecuteTaskAsync(state, state.Snapshot.RootTask, runCancellation.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            error = ex;
        }
        finally
        {
            // The executors have all exited: the running account is released and the next run (any instance) of the same account can start
            state.AccountOccupancy?.Dispose();
            state.AccountOccupancy = null;
        }

        var (status, message) = ResolveFinalStatus(state, error, runCancellation.IsCancellationRequested,
            timeoutCancellation.IsCancellationRequested);
        lock (_runsGate)
        {
            state.CurrentTaskAddress = null;
            state.Status = status;
            state.Message = message;
            state.FinishedAt = DateTimeOffset.UtcNow;
        }
        await CompleteStateAsync(state).ConfigureAwait(false);
    }

    /// <summary>
    /// After all the executors exit, the final status and cause of the operation will be determined at one time based on the execution results; the progress text will not be read for judgment.
    /// </summary>
    /// <param name="state">This run</param>
    /// <param name="error">Exception thrown by the execution process; when the plan is completed normally, it is empty</param>
    /// <param name="runCancelled"> Whether the running token (user stopped, total time limit, application closed) has been canceled </param>
    /// <param name="timedOut"> Has the total time limit expired </param>
    /// <returns>Final state and user-facing reasons</returns>
    private (PuloniaTaskRunStatus Status, string Message) ResolveFinalStatus(RunState state, Exception? error,
        bool runCancelled, bool timedOut)
    {
        // 1. The running token has been canceled and the process ends with cancellation (or the cancellation is discovered just after the completion): When the total time limit expires and there is no explicit stop, it is recorded as a timeout.
        if (runCancelled && error is null or OperationCanceledException)
            return timedOut && !state.Cancellation.IsCancellationRequested
                ? (PuloniaTaskRunStatus.TimedOut,
                    $"The schedule exceeded the total runtime limit by {state.Request.TimeoutSeconds:0.###} seconds and the current executor has exited.")
                : (PuloniaTaskRunStatus.Cancelled, "The plan has been cancelled, the current executor has exited and resources have been released.");
        // 2. The running account cannot be determined (the current account is not determined and the continued account does not match): the game has not been touched, and the user is prompted to handle it as is.
        if (error is PuloniaRunAccountException)
            return (PuloniaTaskRunStatus.NeedsAttention, error.Message);
        // 3. Account preparation or verification failed: business is not continued on the wrong account and manual processing is required.
        if (error is PuloniaGenshinAccountException)
            return (PuloniaTaskRunStatus.NeedsAttention, "Account preparation or verification failed and execution did not continue:" + error.Message);
        // 4. Other exceptions: stop automatic operation after failure to write key status and wait for manual processing, otherwise the execution infrastructure failure will be terminated.
        if (error is not null)
            return _runState.Failure is not null
                ? (PuloniaTaskRunStatus.NeedsAttention, "Execution status persistence failed and automatic operation has stopped:" + error.Message)
                : (PuloniaTaskRunStatus.Failed, "Execution infrastructure failed:" + error.Message);
        // 5. The plan is completed: When a node fails after exhausting retries, the latest failure description will be used as the reason.
        string? failure;
        lock (_runsGate)
            failure = state.FailureMessage;
        return failure is null
            ? (PuloniaTaskRunStatus.Succeeded, "The plan run is completed.")
            : (PuloniaTaskRunStatus.Failed, failure);
    }

    /// <summary>
    /// Record the external stop source to the running status, and then cancel the token source owned by this run.
    /// </summary>
    /// <param name="state">Run to be canceled</param>
    /// <param name="reason">Stop source </param>
    /// <param name="message">Customized status summary; generated by source when empty </param>
    private void RequestCancellation(RunState state, TaskStopReason reason, string? message = null)
    {
        lock (_runsGate)
        {
            if (IsTerminal(state.Status))
                return;

            state.Status = PuloniaTaskRunStatus.Cancelling;
            state.Message = message ?? reason switch
            {
                TaskStopReason.ApplicationShutdown => "The application is shutting down, waiting for the current executor to exit and release resources.",
                TaskStopReason.RuntimeStopped => "The game running environment has stopped and is waiting for the current executor to exit and release resources.",
                _ => "Cancellation requested, waiting for the current executor to exit and release resources."
            };
        }

        // Cancellation outside the lock: The token callback may synchronously continue the executor's closing code.
        try
        {
            state.Cancellation.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // When the run completes concurrently with the stop signal, the token source may have been released by the shutdown process.
        }

        RaiseRunChanged(state.RunId);
    }

    /// <summary>
    /// Depth-first execution preparation tree; grouping is only responsible for orchestration and does not create additional executors.
    /// </summary>
    private async Task<ExecutionSignal> ExecuteTaskAsync(RunState state,
        PuloniaTaskPreparedTask task, CancellationToken runToken)
    {
        runToken.ThrowIfCancellationRequested();
        if (task.TaskType == "group")
        {
            foreach (var child in task.Children)
            {
                var childSignal = await ExecuteTaskAsync(state, child, runToken).ConfigureAwait(false);
                if (childSignal == ExecutionSignal.StopPlan)
                    return childSignal;
                if (childSignal == ExecutionSignal.SkipGroup)
                    break;
            }
            return ExecutionSignal.Continue;
        }

        if (!task.IsEnabled)
        {
            var now = DateTimeOffset.UtcNow;
            await AddNodeResultAsync(state, new PuloniaTaskNodeResult(task.TaskAddress, task.Name, task.TaskType, 0,
                PuloniaTaskNodeStatus.Skipped, "The node itself or an ancestor is down.", now, now,
                reasonCode: PuloniaTaskRunClassifier.DisabledReason)).ConfigureAwait(false);
            return ExecutionSignal.Continue;
        }

        bool alreadyCompleted;
        lock (_runsGate)
            alreadyCompleted = state.CompletedTaskAddresses.Contains(task.TaskAddress);
        if (alreadyCompleted)
        {
            var now = DateTimeOffset.UtcNow;
            await AddNodeResultAsync(state, new PuloniaTaskNodeResult(task.TaskAddress, task.Name, task.TaskType, 0,
                PuloniaTaskNodeStatus.Skipped, "Resume runs using the original snapshot, confirmed to be completed or before the explicit starting point.", now, now,
                reasonCode: PuloniaTaskRunClassifier.ResumeSkippedReason)).ConfigureAwait(false);
            return ExecutionSignal.Continue;
        }

        if (!_executors.TryGetValue(task.TaskType, out var executor))
        {
            var now = DateTimeOffset.UtcNow;
            await AddNodeResultAsync(state, new PuloniaTaskNodeResult(task.TaskAddress, task.Name, task.TaskType, 1,
                PuloniaTaskNodeStatus.Failed, $"No {task.TaskType} executor registered.", now, now)).ConfigureAwait(false);
            return MarkFinalFailure(state, task, $"No {task.TaskType} executor registered.");
        }


        var routeRule = task.TaskType == "pathing"
            ? task.RefreshRule ?? PuloniaRouteCooldown.Resolve(task.Path, task.Resource, task.Parameters) : null;
        JObject? routeData = null;
        var requiresGameSession = _definitions[task.TaskType].RequiresGameSession;
        if (routeRule is not null)
        {
            // Route CD is the only pre-execution resource limit: skip this node while still in CD or once completed, and continue with subsequent tasks.
            // Determine based on the completion record of the running account. Before judging, check whether re-reading is required based on the file modification time (other instances may have just been written or cleared).
            var cooldown = await GetRouteCooldownStatusAsync(state, routeRule, runToken).ConfigureAwait(false);
            routeData = PuloniaRouteCooldown.Describe(routeRule, cooldown.LastSuccessAt, cooldown.NextEligibleAt);
            if (cooldown.IsSkipped)
            {
                var reason = PuloniaRouteCooldown.FormatSkipReason(routeRule, cooldown);
                // Skipping also updates the current node and message (only in memory). You can see which routes are skipped due to CD during operation.
                SetCurrentTask(state, task.TaskAddress, $"'{task.Name}' skipped: {reason}");
                var now = DateTimeOffset.UtcNow;
                await AddNodeResultAsync(state, new PuloniaTaskNodeResult(task.TaskAddress, task.Name, task.TaskType, 0,
                    PuloniaTaskNodeStatus.Skipped, "Skipped:" + reason, now, now, routeData,
                    outcomeKind: PuloniaTaskOutcomeKind.Skipped,
                    reasonCode: PuloniaRouteCooldown.GetReasonCode(cooldown))).ConfigureAwait(false);
                return ExecutionSignal.Continue;
            }
        }

        var policy = task.Policy;
        var maxAttempts = checked((policy.MaxRetries ?? 0) + 1);
        for (var attempt = 1; ; attempt++)
        {
            runToken.ThrowIfCancellationRequested();
            // Tasks that do not retry do not display "1/1st", and only mark the current round when there is a chance to retry.
            SetCurrentTask(state, task.TaskAddress, maxAttempts > 1
                ? $"Executing '{task.Name}' (attempt {attempt}/{maxAttempts})."
                : $"Executing '{task.Name}'.");
            var startedAt = DateTimeOffset.UtcNow;
            PuloniaTaskOutcome? outcome = null;
            Exception? failure = null;
            var nodeTimedOut = false;
            DateTimeOffset? executorFinishedAt = null;

            using var nodeTimeout = policy.TimeoutSeconds is { } timeoutSeconds
                ? new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds))
                : null;
            using var nodeCancellation = nodeTimeout is null
                ? CancellationTokenSource.CreateLinkedTokenSource(runToken)
                : CancellationTokenSource.CreateLinkedTokenSource(runToken, nodeTimeout.Token);
            try
            {
                // The node is executed in the game of this example: each attempt reacquires the lease and verifies the UID,
                // After the running environment is stopped, the next attempt will be prepared again, and the stopped environment will not be retried.
                outcome = await _localNodes.ExecuteAsync(executor, task, state.RunId, state.Snapshot, attempt,
                    requiresGameSession, requiresGameSession ? state.VerifiedUid : null, state.AccountId,
                    nodeCancellation.Token).ConfigureAwait(false);
                executorFinishedAt = DateTimeOffset.UtcNow;
                // Compatible with older executors that are not actively observing the token for the time being: cancellation or timeout completion is not acknowledged until it actually returns.
                nodeCancellation.Token.ThrowIfCancellationRequested();
            }
            catch (Exception) when (runToken.IsCancellationRequested)
            {
                // The plan has been cancelled: Whether the executor exits with cancellation or other exceptions, the cancellation result will only be recorded once and the entire run will end.
                await AddNodeResultAsync(state, new PuloniaTaskNodeResult(task.TaskAddress, task.Name, task.TaskType, attempt,
                    PuloniaTaskNodeStatus.Cancelled, "The node was canceled as planned and the executor has exited.", startedAt, DateTimeOffset.UtcNow,
                    outcomeKind: PuloniaTaskOutcomeKind.Cancelled)).ConfigureAwait(false);
                throw new OperationCanceledException(runToken);
            }
            catch (OperationCanceledException) when (nodeTimeout?.IsCancellationRequested == true)
            {
                nodeTimedOut = true;
                failure = new TimeoutException($"Node exceeded time limit {policy.TimeoutSeconds:0.###} seconds.");
            }
            catch (PuloniaGenshinAccountException)
            {
                // Failed to verify the account: the entire run is changed to pending, try again without entering the node
                throw;
            }
            catch (Exception ex)
            {
                if (nodeTimeout?.IsCancellationRequested == true)
                {
                    nodeTimedOut = true;
                    failure = new TimeoutException($"Node exceeded time limit {policy.TimeoutSeconds:0.###} seconds.", ex);
                }
                else
                {
                    failure = ex;
                }
            }

            var finished = executorFinishedAt ?? DateTimeOffset.UtcNow;
            var succeeded = failure is null && !nodeTimedOut && outcome?.IsSuccess == true;
            if (routeRule is not null)
                // The map tracking executor has mapped this return value to the completion status and does not determine it again through the JSON field used for display.
                succeeded &= outcome?.Kind == PuloniaTaskOutcomeKind.Succeeded;
            // Nodes such as Shell that are explicitly disabled by the configuration are recorded as skipped and will not trigger failed retries or stop subsequent tasks.
            var skipped = outcome?.Kind == PuloniaTaskOutcomeKind.Skipped;
            var message = outcome?.Message ?? failure?.Message ?? "The executor returned no results.";
            var status = nodeTimedOut
                ? PuloniaTaskNodeStatus.TimedOut
                : skipped ? PuloniaTaskNodeStatus.Skipped
                : succeeded ? PuloniaTaskNodeStatus.Succeeded : PuloniaTaskNodeStatus.Failed;
            var resultData = outcome is null ? new JObject() : (JObject)outcome.Data.DeepClone();
            if (routeData is not null)
                foreach (var property in routeData.Properties()) resultData[property.Name] = property.Value.DeepClone();
            // When successful, only the next executable time will be counted once and the node result will be written; the completion record will not be saved and will be recalculated according to the current rules when judging.
            if (succeeded && routeRule is not null)
            {
                var nextEligible = PuloniaRouteCooldown.GetNextEligibleAt(routeRule, finished, state.Request.ServerUtcOffsetMinutes);
                foreach (var property in PuloniaRouteCooldown.Describe(routeRule, finished, nextEligible).Properties())
                    resultData[property.Name] = property.Value.DeepClone();
            }
            if (routeRule is not null && !succeeded && !skipped && failure is null)
                message = "The map tracking file is not completely executed successfully and no completion record is written.";
            var result = new PuloniaTaskNodeResult(task.TaskAddress, task.Name, task.TaskType, attempt,
                status, message, startedAt, finished, resultData,
                routeRule is not null && !succeeded && !skipped ? PuloniaTaskOutcomeKind.Failed : outcome?.Kind, outcome?.Evidence,
                outcome?.ReasonCode);
            if (succeeded && routeRule is not null)
                await CommitRouteSuccessAsync(state, task, routeRule, result, nodeCancellation.Token).ConfigureAwait(false);
            else
                await AddNodeResultAsync(state, result).ConfigureAwait(false);
            if (succeeded || skipped)
                return ExecutionSignal.Continue;
            // Retry exhaustion: subsequent orchestration is determined based on failed behavior
            if (attempt >= maxAttempts)
                return MarkFinalFailure(state, task, message);

            var retryDelaySeconds = policy.RetryDelaySeconds ?? 0;
            if (retryDelaySeconds > 0)
                await Task.Delay(TimeSpan.FromSeconds(retryDelaySeconds), runToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Before continuing, confirm that the old resources referenced by the snapshot still exist and the content fingerprints have not changed.
    /// </summary>
    private static async Task ValidateSnapshotResourcesAsync(PuloniaTaskPreparedTask task, CancellationToken ct)
    {
        if (task.IsEnabled && task.Resource is { } resource && task.ResourceVersion is not null
            && task.TaskType is "pathing" or "keymouse" or "javascript")
        {
            // Warehouse resources can only be read from the retained archive of the original confirmed version, and the current source cannot be read; the fingerprint algorithm is consistent with the run preparation.
            var repositories = BetterGenshinImpact.Core.Script.Repositories.ScriptRepositoryStore.Shared;
            string actual;
            try
            {
                using var snapshot = await repositories.OpenApprovedAsync(resource, ct).ConfigureAwait(false);
                actual = await Task.Run(() => PuloniaTaskResourceFingerprint
                    .ComputeRepositoryVersion(snapshot, resource.RelativePath, task.TaskType), ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or ArgumentException)
            {
                throw new PuloniaTaskValidationException(task.TaskAddress, "The old warehouse resources required for continuation are no longer available:" + ex.Message, ex);
            }
            if (!string.Equals(actual, task.ResourceVersion, StringComparison.Ordinal))
                throw new PuloniaTaskValidationException(task.TaskAddress,
                    "The resource fingerprint has changed and you cannot pretend to continue running exactly according to the old snapshot; please rerun according to the new version.");
        }
        else if (task.IsEnabled && task.Path is not null && task.ResourceVersion is not null
            && task.TaskType is "pathing" or "keymouse" or "javascript")
        {
            var resourcePath = task.Path;
            string actual;
            if (task.TaskType == "javascript")
            {
                if (!Directory.Exists(resourcePath))
                    throw new PuloniaTaskValidationException(task.TaskAddress, "The old JS resource directory required for continuation no longer exists.");
                // During continuation, creation, preparation, and update confirmation, only the root directory manifest.json and main.js are checked, and reparse point protection is retained.
                actual = await PuloniaTaskResourceFingerprint.ComputeJavaScriptVersionAsync(resourcePath, ct)
                    .ConfigureAwait(false);
                // It does not fall back to the old full directory algorithm, nor does it overwrite old snapshots; when the old range fingerprints do not match, confirmation is required before new execution.
            }
            else
            {
                if (!File.Exists(resourcePath))
                    throw new PuloniaTaskValidationException(task.TaskAddress, "The old resource files required to continue running no longer exist.");
                actual = await PuloniaTaskResourceFingerprint.ComputeFileVersionAsync(resourcePath, ct)
                    .ConfigureAwait(false);
            }
            if (!string.Equals(actual, task.ResourceVersion, StringComparison.Ordinal))
                throw new PuloniaTaskValidationException(task.TaskAddress,
                    "The resource fingerprint has changed and you cannot pretend to continue running exactly according to the old snapshot; please rerun according to the new version.");
        }

        foreach (var child in task.Children)
            await ValidateSnapshotResourcesAsync(child, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Enumerate all leaf nodes in snapshot execution order.
    /// </summary>
    private static IEnumerable<PuloniaTaskPreparedTask> EnumerateLeafTasks(PuloniaTaskPreparedTask task)
    {
        if (task.TaskType != "group")
        {
            yield return task;
            yield break;
        }
        foreach (var child in task.Children)
        foreach (var leaf in EnumerateLeafTasks(child))
            yield return leaf;
    }

    /// <summary>
    /// Record final node failures and convert failure behavior into orchestration signals.
    /// </summary>
    private ExecutionSignal MarkFinalFailure(RunState state, PuloniaTaskPreparedTask task, string message)
    {
        lock (_runsGate)
        {
            state.FailureMessage = $"Task '{task.Name}' failed: {message}";
            state.Message = state.FailureMessage;
        }
        return task.Policy.FailureBehavior switch
        {
            "continue" => ExecutionSignal.Continue,
            "skip_group" => ExecutionSignal.SkipGroup,
            _ => ExecutionSignal.StopPlan
        };
    }

    /// <summary>
    /// Update the current execution node and notify observers; only change the memory, do not write a separate disk for the current address (continuation and interruption recovery only rely on snapshot and node results).
    /// </summary>
    private void SetCurrentTask(RunState state, string address, string message)
    {
        lock (_runsGate)
        {
            state.CurrentTaskAddress = address;
            state.Message = message;
        }
        RaiseRunChanged(state.RunId);
    }

    /// <summary>
    /// Append a node attempt result and notify observers.
    /// </summary>
    private async Task AddNodeResultAsync(RunState state, PuloniaTaskNodeResult result)
    {
        lock (_runsGate)
            state.NodeResults.Add(result);
        await PersistCriticalStateAsync().ConfigureAwait(false);
        RaiseRunChanged(state.RunId);
    }

    /// <summary>
    /// End the run: first place it as a run to be archived, then write the immutable history, and finally remove it from the to-be-archived run and convert it to history; complete the waiters and publish the final status.
    /// If any step fails, the fuse will automatically run and the run will remain pending.
    /// </summary>
    private async Task CompleteStateAsync(RunState state)
    {
        PuloniaTaskRunRecord record;
        lock (_runsGate)
            record = state.ToRecord();
        PuloniaTaskRunView view;
        using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            // 1. The end state enters to be archived; in the same replacement, queued requests or active runs are removed according to the running set.
            await PersistStateAsync(cleanup.Token, candidate =>
            {
                if (candidate.PendingArchives.All(item => item.RunId != record.RunId))
                    candidate.PendingArchives.Add(record);
            }).ConfigureAwait(false);

            // 2. Write immutable history
            await _store.ArchiveRunAsync(record, cleanup.Token).ConfigureAwait(false);

            // 3. After the history is successful, move it out to be archived, and convert the operation to history in the same status gate.
            await PersistStateAsync(cleanup.Token,
                candidate => candidate.PendingArchives.RemoveAll(item => item.RunId == record.RunId),
                committed: () =>
                {
                    lock (_runsGate)
                    {
                        _runs.Remove(record.RunId);
                        _history[record.RunId] = record.WithSnapshotJson(string.Empty);
                    }
                }).ConfigureAwait(false);
            // The view obtained by the waiter still has a snapshot in memory, and the resident history only retains a summary.
            view = new PuloniaTaskRunView(record, isHistorical: true);
        }
        catch (Exception ex)
        {
            _runState.ReportFailure(ex);
            lock (_runsGate)
            {
                state.Status = PuloniaTaskRunStatus.NeedsAttention;
                state.Message = "The run has ended, but state or history persistence failed:" + ex.Message;
                view = state.CreateView();
            }
        }
        state.Completion.TrySetResult(view);
        RaiseRunChanged(state.RunId);
    }

    /// <summary>
    /// Builds a view into the resident history; the snapshot is loaded from the history file on first read.
    /// </summary>
    private PuloniaTaskRunView CreateHistoryView(PuloniaTaskRunRecord record)
        => new(record, isHistorical: true, () => LoadHistorySnapshotJson(record.Request.PlanId, record.RunId));

    /// <summary>
    /// Read a historical snapshot JSON on demand; when the file is no longer readable, an empty string is returned and logged, and the page is displayed as "Snapshot Unavailable".
    /// </summary>
    private string LoadHistorySnapshotJson(string planId, string runId)
    {
        try
        {
            return _store.ReadHistoryRecord(planId, runId)?.SnapshotJson ?? string.Empty;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to read historical snapshot of Pulonia run {RunId}", runId);
            return string.Empty;
        }
    }

    /// <summary>
    /// Deep copy and verify the caller-fillable request fields.
    /// </summary>
    /// <param name="request">Caller request</param>
    /// <param name="serverUtcOffsetMinutes">Replace the server time zone offset; if empty, use request </param>
    private static PuloniaTaskRequest CloneAndValidateRequest(PuloniaTaskRequest request,
        int? serverUtcOffsetMinutes = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        PuloniaTaskValidator.ValidateId(request.PlanId, "request/plan_id");
        if (request.TimeoutSeconds is { } timeoutSeconds && (!double.IsFinite(timeoutSeconds)
            || timeoutSeconds <= 0
            || timeoutSeconds > MaxRunTimeoutSeconds))
            throw new PuloniaTaskValidationException("request/timeout_seconds",
                $"There is no time limit when the total plan time limit is not set; the explicit setting must be greater than 0 and not exceed {MaxRunTimeoutSeconds} seconds.");
        if (request.ParameterOverrides is null)
            throw new PuloniaTaskValidationException("request/parameter_overrides", "Call parameter override cannot be empty.");
        if (string.IsNullOrWhiteSpace(request.Source) || request.Source.Length > 64)
            throw new PuloniaTaskValidationException("request/source", "Request source must be 1-64 characters.");
        if (request.TargetTaskId is not null)
            PuloniaTaskValidator.ValidateId(request.TargetTaskId, "request/target_task_id");
        if (!Enum.IsDefined(request.BusyPolicy))
            throw new PuloniaTaskValidationException("request", "Busy policy is not valid.");
        if (request.TriggerId is not null)
        {
            PuloniaTaskValidator.ValidateId(request.TriggerId, "request/trigger_id");
            if (request.TriggerActivatedAtUtc is null
                || request.OccurrenceUtc is null || request.DeadlineUtc is null || request.DeadlineUtc <= request.OccurrenceUtc)
                throw new PuloniaTaskValidationException("request", "Automated requests must come with a configuration version, time of occurrence, and a valid deadline.");
        }
        var offsetMinutes = serverUtcOffsetMinutes ?? request.ServerUtcOffsetMinutes;
        if (offsetMinutes is < -12 * 60 or > 14 * 60)
            throw new PuloniaTaskValidationException("request/server_utc_offset_minutes",
                "The server time zone offset must be between UTC-12 and UTC+14.");

        var overrides = new Dictionary<string, JObject>(StringComparer.Ordinal);
        foreach (var item in request.ParameterOverrides)
        {
            if (string.IsNullOrWhiteSpace(item.Key) || item.Value is null)
                throw new PuloniaTaskValidationException("request/parameter_overrides", "Node address and overlay object cannot be empty.");
            overrides.Add(item.Key, (JObject)item.Value.DeepClone());
        }
        return new PuloniaTaskRequest
        {
            PlanId = request.PlanId,
            ServerUtcOffsetMinutes = offsetMinutes,
            TimeoutSeconds = request.TimeoutSeconds,
            ParameterOverrides = overrides,
            Source = request.Source,
            TargetTaskId = request.TargetTaskId,
            TriggerId = request.TriggerId,
            TriggerActivatedAtUtc = request.TriggerActivatedAtUtc,
            OccurrenceUtc = request.OccurrenceUtc,
            DeadlineUtc = request.DeadlineUtc,
            BusyPolicy = request.BusyPolicy,
            // The confirmation of squeezing offline is only valid for the manual operation of this instance interface; automatic requests will be ignored even if they are brought up.
            AllowDisplaceOnlineInstance = request.AllowDisplaceOnlineInstance && request.TriggerId is null && request.Source == "ui"
        };
    }

    /// <summary>
    /// Determine whether the status has been confirmed and completed.
    /// </summary>
    private static bool IsTerminal(PuloniaTaskRunStatus status)
        => status is PuloniaTaskRunStatus.Succeeded or PuloniaTaskRunStatus.Failed
            or PuloniaTaskRunStatus.Cancelled or PuloniaTaskRunStatus.TimedOut
            or PuloniaTaskRunStatus.Interrupted or PuloniaTaskRunStatus.NeedsAttention or PuloniaTaskRunStatus.Expired;

    /// <summary>
    /// Subscribers are notified outside the coordinator thread, and the subscriber is responsible for switching to its own UI thread.
    /// </summary>
    private void RaiseRunChanged(string runId)
        => RunChanged?.Invoke(this, new PuloniaTaskRunChangedEventArgs(runId));

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposeStarted, 1) != 0)
            return;
        _shutdown.Cancel();
        RunState[] states;
        RunState[] running;
        lock (_runsGate)
        {
            states = _runs.Values.ToArray();
            running = states.Where(item => item.Status is PuloniaTaskRunStatus.Running or PuloniaTaskRunStatus.Cancelling)
                .ToArray();
        }
        // On cancellation outside of the lock, the token callback may synchronously continue the executor's final code.
        foreach (var state in running)
            state.Cancellation.Cancel();
        try
        {
            await _worker.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
        {
            // The consumption loop has been closed in response to the application.
        }
        catch when (_initialization.IsFaulted)
        {
            // Initialization errors are reported by the public API; the release phase cannot overwrite the original state file.
        }
        // The current run is executed within a consumption loop, and exiting the loop indicates that it has completed closing and archiving.

        // The status file of this instance is written back only after the initialization is successful; when the initialization fails, the original file is retained and does not need to be overwritten with an empty state.
        if (_initialization.IsCompletedSuccessfully)
        {
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            try
            {
                await PersistStateAsync(cleanup.Token).ConfigureAwait(false);
            }
            catch
            {
                // The previous durable version will be retained during the shutdown phase; the next startup will be run as a legacy activity for verification.
            }
        }
        // Runs that have been converted to history no longer have token callbacks. Only token sources that are still in the run collection are released here.
        foreach (var state in states)
            state.Cancellation.Dispose();
        _shutdown.Dispose();
        _runState.Dispose();
    }

    /// <summary>
    /// The minimum orchestration control signal returned by the child node to the parent group.
    /// </summary>
    private enum ExecutionSignal
    {
        /// <summary>
        /// Continue execution to the next sibling node.
        /// </summary>
        Continue,

        /// <summary>
        /// Skip the remaining nodes of the current parent group and continue with its parent.
        /// </summary>
        SkipGroup,

        /// <summary>
        /// Terminate the entire program.
        /// </summary>
        StopPlan
    }
}
