using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Pulonia.Models;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>Share the trigger admission and cursor advancement of this instance's state.json with the execution queue of this instance. </summary>
public sealed partial class PuloniaTaskService
{
    /// <summary>The maximum lateness that can still be processed on time in the first round of inspection (just after the program is started or after the schedule is interrupted). </summary>
    private static readonly TimeSpan OnTimeTolerance = TimeSpan.FromSeconds(5);
    /// <summary>The maximum gap allowed between two rounds of checks; if it exceeds the limit, it will be regarded as system sleep or scheduling pause, and the schedule that reaches the point during the period will be processed as offline omission. </summary>
    private static readonly TimeSpan MaxPollingGap = TimeSpan.FromSeconds(30);
    /// <summary>The minimum interval between two triggers of the same hotkey, in milliseconds. </summary>
    private const long HotkeyDebounceMilliseconds = 1000;

    /// <summary>Injectable UTC clock, test does not rely on real timing. </summary>
    private readonly TimeProvider _timeProvider;
    /// <summary> Process timing and hotkey events serially to avoid preparing the same occurrence repeatedly; it is also the only writing path to trigger the cursor. </summary>
    private readonly SemaphoreSlim _triggerGate = new(1, 1);
    /// <summary>
    /// The runtime feedback of the latest processing of each trigger is only maintained in memory; written by the code holding <see cref="_triggerGate"/>,
    /// Locks the dictionary while reading or writing the dictionary itself.
    /// </summary>
    private readonly Dictionary<(string PlanId, string TriggerId), PuloniaTaskTriggerStatus> _triggerStatuses = [];
    /// <summary>
    /// The triggered configuration version of the feedback that has been synchronized according to the running record can only be accessed within <see cref="_triggerGate"/>;
    /// Avoid scanning run records every second for hotkeys that have never been triggered.
    /// </summary>
    private readonly Dictionary<(string PlanId, string TriggerId), DateTimeOffset> _syncedTriggerVersions = [];
    /// <summary>The monotonic timing when each hotkey was last accepted (<see cref="Environment.TickCount64"/>), and can only be accessed within <see cref="_triggerGate"/>. </summary>
    private readonly Dictionary<(string PlanId, string TriggerId), long> _hotkeyAcceptedAt = [];
    /// <summary>The check time used for the last successfully completed scheduled check; it is empty when this process has not yet completed the check. </summary>
    private DateTimeOffset? _lastScanAt;
    /// <summary>The clock reading at the end of the previous round of timing check, used to determine whether polling continues between two rounds. </summary>
    private DateTimeOffset _lastScanEndedAt;

    /// <summary> Obtain an independent copy of the trigger runtime feedback; the associated running status and messages are read according to the current running record, and state.json is not accessed. </summary>
    public IReadOnlyList<PuloniaTaskTriggerStatus> GetTriggerStatuses()
    {
        PuloniaTaskTriggerStatus[] statuses;
        lock (_triggerStatuses)
            statuses = _triggerStatuses.Values.ToArray();
        return Array.ConvertAll(statuses, ResolveRunProgress);
    }

    /// <summary>Check the current configuration; each restore only merges the latest one that can still be started delayed, and does not rerun the entire offline history. </summary>
    /// <param name="plans">All currently readable plans; cursors of plans or timed triggers that are not among them will be removed, and the caller cannot pass only part of the plan. </param>
    /// <param name="unreadablePlanIds">Plan IDs that failed to read in this round (file corruption); their cursors and run feedback remain unchanged, and processed moments will not be replayed after repair. </param>
    /// <param name="ct">Cancel signal. </param>
    public async Task CheckTriggersAsync(IReadOnlyList<PuloniaTaskPlan> plans,
        IReadOnlyCollection<string>? unreadablePlanIds = null, CancellationToken ct = default)
    {
        // The scheduling host of each instance calls here, and only processes the timing triggers that this instance is responsible for (overall design 6.4.2):
        // The execution instance contains this instance, or the execution instance is empty and this instance is the master instance. A (trigger, execution instance) combination has only one checker.
        await _initialization.WaitAsync(ct).ConfigureAwait(false);
        _runState.ThrowIfFailed();
        var unreadable = unreadablePlanIds is null
            ? new HashSet<string>(StringComparer.Ordinal)
            : unreadablePlanIds.ToHashSet(StringComparer.Ordinal);
        // Record the request time before waiting for the trigger gate: the time when hot keys or other triggers occupy the trigger gate is considered online busy and does not count as a scheduling gap.
        var requestedAt = _timeProvider.GetUtcNow();
        await _triggerGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var now = _timeProvider.GetUtcNow();
            // When polling continues between the previous round and the schedule that arrives after the last round of checking time occurs while the program is online, late arrivals in this round due to busyness are not counted as omissions.
            var observedSince = _lastScanAt is { } lastScan && requestedAt - _lastScanEndedAt <= MaxPollingGap
                ? lastScan
                : (DateTimeOffset?)null;
            var cursors = ReadTriggerCursors();
            await PruneOrphanCursorsAsync(plans, unreadable, cursors, ct).ConfigureAwait(false);
            SyncTriggerStatuses(plans, unreadable);
            foreach (var plan in plans)
            foreach (var trigger in plan.Triggers.Where(item => item.Enabled && item.IsScheduledOn(LocalInstanceKey)))
            {
                // Cursors are generated or reset on configuration changes; waiting before disabling cannot be misused for new configurations.
                // The new cursor will only be written to the disk after processing the occurrence moment. When restarting, the same starting point will be rebuilt according to the same effective time.
                if (!cursors.TryGetValue((plan.Id, trigger.Id), out var cursor)
                    || cursor.TriggerActivatedAtUtc != trigger.ActivatedAtUtc)
                    cursor = new PuloniaTaskTriggerState
                    {
                        PlanId = plan.Id, TriggerId = trigger.Id, TriggerActivatedAtUtc = trigger.ActivatedAtUtc
                    };
                var floor = cursor.LastOccurrenceUtc ?? trigger.ActivatedAtUtc.AddTicks(-1);
                var due = PuloniaTaskSchedule.Latest(trigger, now, floor);
                if (due is null)
                {
                    // Long offline times are only advanced to the present; the next time is always strictly later than the processed cursor.
                    var next = PuloniaTaskSchedule.Next(trigger, floor);
                    if (next <= now)
                    {
                        await AdvanceCursorAsync(cursor, now, ct).ConfigureAwait(false);
                        SetTriggerStatus(plan, trigger, PuloniaTaskTriggerOutcome.Missed,
                            "The missing time has exceeded the allowed delayed start time and the task has not been started.", PuloniaTaskSchedule.Next(trigger, now));
                    }
                    else
                        SetNextOccurrence(plan, trigger, next);
                    continue;
                }
                // Offline omissions will not be compensated, but events that reach the point while the program is online will still be submitted.
                if (!trigger.CatchUp && IsMissedWithoutCatchUp(due.Value, now, observedSince))
                {
                    await AdvanceCursorAsync(cursor, due.Value, ct).ConfigureAwait(false);
                    SetTriggerStatus(plan, trigger, PuloniaTaskTriggerOutcome.Missed,
                        "Complementary triggering is not enabled and missing time has been skipped.", PuloniaTaskSchedule.Next(trigger, due.Value));
                    continue;
                }
                await SubmitTriggerAsync(plan, trigger, cursor, due.Value, ct).ConfigureAwait(false);
            }
            _lastScanAt = now;
            _lastScanEndedAt = _timeProvider.GetUtcNow();
        }
        finally { _triggerGate.Release(); }
    }

    /// <summary>Hotkeys still use the same admission and busy policies and do not bypass snapshots, route CDs, or single consumers; hotkeys do not write dispatch cursors. </summary>
    public async Task FireHotkeyAsync(string planId, string triggerId, CancellationToken ct = default)
    {
        // The scheduled hotkey is only registered in the main instance (see PuloniaTaskTriggerHost), and when pressed, it is submitted to the queue of this instance of the main instance.
        // The 1-second debounce is only judged by monotonic timing in memory: clock rollback will not swallow hotkeys, nor will state.json be written for debounce.
        var pressedAt = Environment.TickCount64;
        await _initialization.WaitAsync(ct).ConfigureAwait(false);
        await _triggerGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var key = (planId, triggerId);
            if (_hotkeyAcceptedAt.TryGetValue(key, out var last) && pressedAt - last < HotkeyDebounceMilliseconds) return;
            var plan = await _store.LoadPlanAsync(planId, ct).ConfigureAwait(false);
            var trigger = plan?.Triggers.FirstOrDefault(item => item.Id == triggerId && item.Enabled
                && item.Kind == PuloniaTaskTriggerKind.Hotkey);
            if (plan is null || trigger is null) return;
            _hotkeyAcceptedAt[key] = pressedAt;
            await SubmitTriggerAsync(plan, trigger, null, _timeProvider.GetUtcNow(), ct).ConfigureAwait(false);
        }
        finally { _triggerGate.Release(); }
    }

    /// <summary>
    /// Determine whether the occurrence time when supplementary triggering is not enabled is considered an omission: this round of checking is later than the occurrence time and does not exceed the tolerance.
    /// or occurs after the last round of continuous polling checks, all are handled as online to point.
    /// </summary>
    /// <param name="due">The time when this round of discovery occurs. </param>
    /// <param name="now">The inspection time of this round. </param>
    /// <param name="observedSince">The checking time of the last round during continuous polling; it is empty after the first round or scheduling interruption (such as system sleep). </param>
    internal static bool IsMissedWithoutCatchUp(DateTimeOffset due, DateTimeOffset now, DateTimeOffset? observedSince)
        => now - due > OnTimeTolerance && !(observedSince is { } since && due > since);

    /// <summary>
    /// Copy the currently committed cursor without checking the entire clone state.json every second; the committed state is no longer modified and there is no need to wait for the status gate.
    /// The cursor is only modified by the code holding the trigger gate, and the cursor read in this round will not be overwritten by other paths.
    /// </summary>
    private Dictionary<(string PlanId, string TriggerId), PuloniaTaskTriggerState> ReadTriggerCursors()
        => _runState.Current.TriggerStates.ToDictionary(item => (item.PlanId, item.TriggerId), item => item.Clone());

    /// <summary>The instance key of this instance: the timer trigger presses it to determine whether this instance is responsible. </summary>
    private string LocalInstanceKey => _accounts.CurrentInstanceKey;

    /// <summary>
    /// Eliminate cursors that have deleted plans or triggers (including hotkey cursors written in older versions), as well as cursors whose triggers have been removed from the execution instance, to avoid exceeding the upper limit after long-term use;
    /// Only write disks if there are indeed orphans. Deactivated timed trigger retention cursor: Undoing an edit to restore an old configuration version still prevents replay.
    /// Plans that fail to read this round cannot determine whether their triggers are still there, and the cursors will always be retained.
    /// </summary>
    private async Task PruneOrphanCursorsAsync(IReadOnlyList<PuloniaTaskPlan> plans, IReadOnlySet<string> unreadablePlanIds,
        Dictionary<(string PlanId, string TriggerId), PuloniaTaskTriggerState> cursors, CancellationToken ct)
    {
        var valid = plans.SelectMany(plan => plan.Triggers.Where(trigger => trigger.IsScheduledOn(LocalInstanceKey))
            .Select(trigger => (plan.Id, trigger.Id))).ToHashSet();
        bool IsOrphan((string PlanId, string TriggerId) key) => !valid.Contains(key) && !unreadablePlanIds.Contains(key.PlanId);
        var orphans = cursors.Keys.Where(IsOrphan).ToArray();
        if (orphans.Length == 0) return;
        await PersistStateAsync(ct, state => state.TriggerStates.RemoveAll(item
            => IsOrphan((item.PlanId, item.TriggerId)))).ConfigureAwait(false);
        foreach (var key in orphans) cursors.Remove(key);
    }

    /// <summary>
    /// Make memory feedback consistent with the current configuration: remove deleted or deactivated triggers; new triggers or new configuration versions derive the most recent request from the run record,
    /// The timer trigger displays waiting when there is no running record, and the hotkey has no feedback before it is triggered for the first time. Plans that fail to read retain the original feedback.
    /// </summary>
    private void SyncTriggerStatuses(IReadOnlyList<PuloniaTaskPlan> plans, IReadOnlySet<string> unreadablePlanIds)
    {
        // Only feedback the triggers that this instance is responsible for: the timing that this instance is responsible for, and the hotkeys on the main instance.
        var enabled = plans.SelectMany(plan => plan.Triggers.Where(trigger => trigger.Enabled
                && (trigger.IsScheduledOn(LocalInstanceKey)
                    || trigger.Kind == PuloniaTaskTriggerKind.Hotkey && LocalInstanceKey == PuloniaInstanceKey.Primary))
            .Select(trigger => (Plan: plan, Trigger: trigger))).ToArray();
        var keys = enabled.Select(item => (item.Plan.Id, item.Trigger.Id)).ToHashSet();
        bool IsStale((string PlanId, string TriggerId) key) => !keys.Contains(key) && !unreadablePlanIds.Contains(key.PlanId);
        foreach (var key in _syncedTriggerVersions.Keys.Where(IsStale).ToArray())
            _syncedTriggerVersions.Remove(key);
        lock (_triggerStatuses)
        {
            foreach (var key in _triggerStatuses.Keys.Where(IsStale).ToArray())
                _triggerStatuses.Remove(key);
        }
        foreach (var (plan, trigger) in enabled)
        {
            var key = (plan.Id, trigger.Id);
            if (_syncedTriggerVersions.TryGetValue(key, out var synced) && synced == trigger.ActivatedAtUtc)
                continue;
            _syncedTriggerVersions[key] = trigger.ActivatedAtUtc;
            lock (_triggerStatuses)
            {
                // Hotkeys may have been triggered by new configurations in storage, retaining feedback consistent with the current configuration version.
                if (_triggerStatuses.TryGetValue(key, out var current)
                    && current.TriggerActivatedAtUtc == trigger.ActivatedAtUtc)
                    continue;
                _triggerStatuses.Remove(key);
            }
            if (FindLatestTriggerRunId(plan.Id, trigger) is { } runId)
                SetTriggerStatus(plan, trigger, PuloniaTaskTriggerOutcome.Submitted, string.Empty, null, runId);
            else if (trigger.Kind == PuloniaTaskTriggerKind.Schedule)
                SetTriggerStatus(plan, trigger, PuloniaTaskTriggerOutcome.Waiting, "The configuration has taken effect.", null);
        }
    }

    /// <summary>Record the latest processing result of the trigger and replace the old feedback. </summary>
    private void SetTriggerStatus(PuloniaTaskPlan plan, PuloniaTaskTrigger trigger, PuloniaTaskTriggerOutcome outcome,
        string message, DateTimeOffset? nextOccurrence, string? runId = null)
    {
        var status = new PuloniaTaskTriggerStatus
        {
            PlanId = plan.Id, TriggerId = trigger.Id, TriggerActivatedAtUtc = trigger.ActivatedAtUtc,
            Outcome = outcome, Message = message, RunId = runId, NextOccurrenceUtc = nextOccurrence
        };
        lock (_triggerStatuses)
            _triggerStatuses[(plan.Id, trigger.Id)] = status;
    }

    /// <summary>Only update the next time and retain the latest processing result. </summary>
    private void SetNextOccurrence(PuloniaTaskPlan plan, PuloniaTaskTrigger trigger, DateTimeOffset? nextOccurrence)
    {
        lock (_triggerStatuses)
        {
            if (_triggerStatuses.TryGetValue((plan.Id, trigger.Id), out var status) && status.NextOccurrenceUtc != nextOccurrence)
                _triggerStatuses[(plan.Id, trigger.Id)] = status with { NextOccurrenceUtc = nextOccurrence };
        }
    }

    /// <summary>After restarting or the configuration version changes, find out the latest submitted run of the trigger configuration from the current run and history records. </summary>
    private string? FindLatestTriggerRunId(string planId, PuloniaTaskTrigger trigger)
    {
        string? latestRunId = null;
        DateTimeOffset? latestOccurrence = null;
        lock (_runsGate)
        {
            var candidates = _runs.Values.Select(run => (run.RunId, run.Request))
                .Concat(_history.Values.Select(record => (record.RunId, record.Request)));
            foreach (var (runId, request) in candidates)
            {
                if (request.PlanId != planId || request.TriggerId != trigger.Id
                    || request.TriggerActivatedAtUtc != trigger.ActivatedAtUtc)
                    continue;
                // If the occurrence time is the same, the one encountered first is retained.
                if (latestRunId is null || request.OccurrenceUtc > latestOccurrence)
                {
                    latestRunId = runId;
                    latestOccurrence = request.OccurrenceUtc;
                }
            }
        }
        return latestRunId;
    }

    /// <summary>Complete the feedback with the current status and message of the associated run; retain the original feedback if the run does not exist. </summary>
    private PuloniaTaskTriggerStatus ResolveRunProgress(PuloniaTaskTriggerStatus status)
    {
        if (status.RunId is not { } runId) return status;
        lock (_runsGate)
        {
            if (_runs.TryGetValue(runId, out var run))
                return status with { RunStatus = run.Status, Message = run.Message };
            if (_history.TryGetValue(runId, out var record))
                return status with { RunStatus = record.Status, Message = record.Message };
        }
        return status;
    }

    /// <summary> Advance the timed cursor and write to the disk together with the current queue; the hotkey has no cursor and returns directly. </summary>
    private async Task AdvanceCursorAsync(PuloniaTaskTriggerState? cursor, DateTimeOffset occurrence, CancellationToken ct)
    {
        if (cursor is null) return;
        cursor.LastOccurrenceUtc = occurrence;
        await PersistStateAsync(ct, state => PutCursor(state, cursor)).ConfigureAwait(false);
    }

    /// <summary>Replaces the same trigger cursor in candidate state. </summary>
    private static void PutCursor(PuloniaTaskState state, PuloniaTaskTriggerState cursor)
    {
        state.TriggerStates.RemoveAll(item => item.PlanId == cursor.PlanId && item.TriggerId == cursor.TriggerId);
        state.TriggerStates.Add(cursor.Clone());
    }

    /// <summary>
    /// Check the busy policy and submit the request with the timed cursor; only entered by callers holding <see cref="_triggerGate"/>.
    /// Manual and continuation requests do not go through the trigger gate, and there is still a narrow race condition between the busy check here. At worst, one more request is queued, which is acceptable.
    /// </summary>
    /// <param name="plan">The trigger belongs to the plan. </param>
    /// <param name="trigger">Trigger configuration. </param>
    /// <param name="cursor">Timing cursor; the hotkey is empty and the cursor is not written. </param>
    /// <param name="occurrence">The time of this occurrence. </param>
    /// <param name="ct">Cancel signal. </param>
    private async Task SubmitTriggerAsync(PuloniaTaskPlan plan, PuloniaTaskTrigger trigger,
        PuloniaTaskTriggerState? cursor, DateTimeOffset occurrence, CancellationToken ct)
    {
        // Triggers no longer have an account parameter: the run account is determined by the schedule's run account setting and the instance's current account at the start of the run, and busy is determined only by the schedule.
        var next = PuloniaTaskSchedule.Next(trigger, occurrence);
        bool isBusy;
        bool hasQueued;
        lock (_runsGate)
        {
            var busy = _runs.Values.Where(item => !IsTerminal(item.Status) && item.Request.PlanId == plan.Id).ToArray();
            isBusy = busy.Length > 0;
            hasQueued = busy.Any(item => item.Status == PuloniaTaskRunStatus.Queued);
        }
        if (isBusy && (trigger.BusyPolicy == PuloniaTaskBusyPolicy.Skip || hasQueued))
        {
            await AdvanceCursorAsync(cursor, occurrence, ct).ConfigureAwait(false);
            SetTriggerStatus(plan, trigger, PuloniaTaskTriggerOutcome.Merged,
                "If there is already a request for the same plan, repeat triggering will be skipped according to the busy policy.", next);
            return;
        }
        try
        {
            var request = new PuloniaTaskRequest
            {
                PlanId = plan.Id, TargetTaskId = trigger.TargetTaskId,
                Source = trigger.Kind == PuloniaTaskTriggerKind.Hotkey ? "hotkey" : "schedule",
                TriggerId = trigger.Id, TriggerActivatedAtUtc = trigger.ActivatedAtUtc, OccurrenceUtc = occurrence,
                DeadlineUtc = occurrence.AddMinutes(trigger.WindowMinutes),
                BusyPolicy = trigger.BusyPolicy
            };
            // Anti-duplication only relies on trigger gate serialization and cursor: the cursor read in this round will not be overwritten by other paths. Latest only returns the time strictly later than the cursor.
            // Neither restart nor clock rollback will replay the same moment, so "this moment has been submitted" is no longer reviewed when submitting.
            if (cursor is not null) cursor.LastOccurrenceUtc = occurrence;
            var runId = await EnqueueCoreAsync(request,
                cursor is null ? null : (state, _) => PutCursor(state, cursor), ct).ConfigureAwait(false);
            SetTriggerStatus(plan, trigger, PuloniaTaskTriggerOutcome.Submitted, "The request and dispatch cursor are saved together.", next, runId);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _runState.ThrowIfFailed();
            await AdvanceCursorAsync(cursor, occurrence, ct).ConfigureAwait(false);
            SetTriggerStatus(plan, trigger, PuloniaTaskTriggerOutcome.PrepareFailed, ex.Message, next);
        }
    }

    /// <summary>Review configuration and deadline when it really starts; expired requests are archived instead of executed. </summary>
    private async Task<bool> AdmitQueuedRunAsync(RunState state)
    {
        lock (_runsGate)
        {
            if (IsTerminal(state.Status)) return false;
        }
        if (state.Request.TriggerId is null) return true;
        var now = _timeProvider.GetUtcNow();
        PuloniaTaskPlan? plan;
        try { plan = await _store.LoadPlanAsync(state.Request.PlanId, _shutdown.Token).ConfigureAwait(false); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            lock (_runsGate)
            {
                // Requests that have been canceled during the review period are ended by the cancellation process and will not be repeated.
                if (state.Status != PuloniaTaskRunStatus.Queued) return false;
                state.Status = PuloniaTaskRunStatus.NeedsAttention;
                state.Message = "Unable to review trigger configuration, task not started:" + ex.Message;
                state.FinishedAt = now;
            }
            await CompleteStateAsync(state).ConfigureAwait(false);
            return false;
        }
        var trigger = plan?.Triggers.FirstOrDefault(item => item.Id == state.Request.TriggerId && item.Enabled);
        // The account specified in the plan has been fixed in the snapshot during preparation. Modifying the plan's running account settings during queuing will not affect this run. The account will not be reviewed here.
        // When the execution instance of the scheduled trigger has been removed, the old queued requests will no longer be started.
        var invalid = trigger is null || trigger.ActivatedAtUtc != state.Request.TriggerActivatedAtUtc
                      || trigger.Kind == PuloniaTaskTriggerKind.Schedule && !trigger.IsScheduledOn(LocalInstanceKey);
        if (invalid || state.Request.DeadlineUtc <= now)
        {
            lock (_runsGate)
            {
                if (state.Status != PuloniaTaskRunStatus.Queued) return false;
                state.Status = invalid ? PuloniaTaskRunStatus.Cancelled : PuloniaTaskRunStatus.Expired;
                state.Message = invalid ? "Triggers have been removed, disabled, or adjusted and old queued requests are not started." : "The allowed delayed start time has been exceeded and no executors have been started.";
                state.FinishedAt = now;
            }
            await CompleteStateAsync(state).ConfigureAwait(false);
            return false;
        }
        return true;
    }
}
