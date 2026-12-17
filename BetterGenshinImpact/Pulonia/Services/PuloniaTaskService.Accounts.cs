using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Pulonia.Models;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// The same task service determines the running account when running: when following the current account, read the current account of the instance and compare it with the UID.
/// Switch and verify the UID when specifying an account, then overwrite the instance's current account. A normal plan is the same as a dragon, as long as the plan contains enabled game nodes.
/// </summary>
public sealed partial class PuloniaTaskService
{
    // The switching and verification entrance (explicitly constructed pure task services do not need to register this game dependency) is held by _localNodes, and the running account is prepared and UID is read through it.

    /// <summary>Account directory and application services of the current account of the instance. </summary>
    private readonly IPuloniaAccountService _accounts;

    /// <summary>
    /// Entry to obtain the game input lease; uses the game task coordinator by default. The unit test can be replaced with a lease that does not touch the game, with a fake number cutter to verify the account process.
    /// </summary>
    internal Func<CancellationToken, Task<PuloniaGameTaskLease>> GameLeaseFactory
    {
        get => _localNodes.AcquireLeaseAsync;
        init => _localNodes.AcquireLeaseAsync = value;
    }

    /// <summary>
    /// Determine whether the snapshot has fixed the account specified by the plan: true when specifying the account, false when following the current account. The continued run decides whether to use the original verification UID based on this.
    /// </summary>
    /// <param name="snapshot">Run snapshot. </param>
    internal static bool IsSwitchedAccount(PuloniaTaskSnapshot snapshot) => snapshot.GenshinAccountJson is not null;

    /// <summary>
    /// After the running account is determined, change the requested server offset to the offset of the account's server time zone, and the day cut of the route CD is calculated based on it;
    /// The offset of the original run will be used for continued runs and will not be overwritten. Only called in the execution process of this run.
    /// </summary>
    /// <param name="state">This run. </param>
    /// <param name="account">Running account. </param>
    private void ApplyAccountServerTime(RunState state, PuloniaGenshinAccountProfile account)
    {
        if (state.ResumedFromRunId is not null)
            return;
        var offsetMinutes = PuloniaServerTime.GetUtcOffsetMinutes(account.ServerTimeZone);
        lock (_runsGate)
            state.UseServerUtcOffset(offsetMinutes);
    }

    // The operation is always executed in this instance: the running account takes the current account of this instance, and the instance that completes the recording also records this instance (_accounts.CurrentInstanceKey).

    /// <summary>
    /// Whether the snapshot contains enabled game nodes; only such runs determine the running account, and only Shell and C# runs are uncertain.
    /// </summary>
    /// <param name="snapshot">Run snapshot. </param>
    private bool RequiresRunAccount(PuloniaTaskSnapshot snapshot)
        => EnumerateLeafTasks(snapshot.RootTask).Any(task => task.IsEnabled
            && _definitions.TryGetValue(task.TaskType, out var definition) && definition.RequiresGameSession);

    /// <summary>
    /// The running account is determined before executing the first node; the instance's current account reads the latest settings at this time, not at commit time.
    /// The results (and the verification UID of the specified account) must be saved permanently to produce business side effects.
    /// </summary>
    /// <param name="state">This run. </param>
    /// <param name="ct">Run the cancellation token. </param>
    private async Task PrepareRunAccountAsync(RunState state, CancellationToken ct)
    {
        if (!RequiresRunAccount(state.Snapshot)) return;
        var instanceKey = _accounts.CurrentInstanceKey;
        if (state.Snapshot.GenshinAccountJson is { } accountJson)
            await PrepareSpecifiedAccountAsync(state, accountJson, instanceKey, ct).ConfigureAwait(false);
        else
            await ResolveInstanceCurrentAccountAsync(state, instanceKey, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Specify account: Use the number cutter to prepare and verify the target UID (verify the original running UID when resuming the run). After success, change the current account of the instance to the target account;
    /// If the switch fails after it has been started, change the current account of the instance to "Undetermined".
    /// </summary>
    /// <param name="state">This run. </param>
    /// <param name="accountJson">Snapshot fixed account information. </param>
    /// <param name="instanceKey">The instance key of the execution instance. </param>
    /// <param name="ct">Run the cancellation token. </param>
    private async Task PrepareSpecifiedAccountAsync(RunState state, string accountJson, string instanceKey, CancellationToken ct)
    {
        var account = PuloniaTaskJson.Read<PuloniaGenshinAccountProfile>(accountJson);
        var address = state.Snapshot.RootTask.TaskAddress + "/account";
        lock (_runsGate)
        {
            state.AccountId = account.Id;
            state.AccountSource = PuloniaTaskAccountSource.Specified;
            state.UidCheck = null;
            state.ObservedUid = null;
        }
        // Get the server of the account designated by the plan in the daily time zone (snapshot fixed account information), and place it together with the verification results.
        ApplyAccountServerTime(state, account);
        SetCurrentTask(state, address, "Preparing Genshin Impact account: '" + account.Name + "”。");
        // 1. Obtain the occupancy of the target account before switching (4.5): avoid discovering that it is running elsewhere after switching; directly enter the pending process when it fails.
        AcquireAccountOccupancy(state, account, specified: true);
        // 2. Check before switching (4.6): When the current account of another online instance is the target account, switching will push it offline.
        //    Only continue after manually running and confirming this instance interface; it will only take effect when it is really necessary to switch (it is not the target account in the game)
        var displaced = await ListDisplacedInstancesAsync(account, ct).ConfigureAwait(false);
        var allowDisplace = state.Request.AllowDisplaceOnlineInstance;
        // 3. Switch and verify in the game of this instance; verify the historical UID when continuing the run (saved permanently from the original run)
        var switchStarted = false;
        string uid;
        try
        {
            uid = await _localNodes.PrepareAccountAsync(account, state.VerifiedUid, () =>
                {
                    // The number cutter is about to leave the main interface: if thrown at this time, the current account will not be logged out, and the operation will enter the pending process.
                    if (displaced.Count > 0 && !allowDisplace)
                        throw new PuloniaGenshinAccountException(DescribeDisplacement(displaced, account),
                            new InvalidOperationException());
                    switchStarted = true;
                }, ct)
                .ConfigureAwait(false);
            if (!Regex.IsMatch(uid, "^[0-9]{9,10}$"))
                throw new PuloniaGenshinAccountException("The switch result does not have a valid full UID.", new InvalidOperationException());
        }
        catch (Exception ex)
        {
            // The running results are only written to the execution record, and are also written to the log window here to avoid any explanation on the interface after stopping.
            if (ex is PuloniaGenshinAccountException)
                _logger.LogWarning("Account preparation failed and subsequent tasks were not performed: {Message}", ex.Message);
            // Failed to log out or log in after leaving the main interface (including stop): The account logged in in the game is no longer determined, and subsequent operations will follow the current account and enter pending processing.
            if (switchStarted)
                await TrySetInstanceCurrentAccountAsync(instanceKey, null).ConfigureAwait(false);
            throw;
        }
        // 4. Verify that the UID and "switch account" node results are placed in the same write, and only subsequent nodes will have business side effects.
        lock (_runsGate)
        {
            state.VerifiedUid = uid;
            state.NodeResults.Add(new PuloniaTaskNodeResult(address, "Switch account", "genshin.account.prepare", 1,
                PuloniaTaskNodeStatus.Succeeded, "Account verified, actual UID:" + uid, state.StartedAt!.Value, DateTimeOffset.UtcNow));
        }
        await PersistCriticalStateAsync().ConfigureAwait(false);
        // 5. After successful verification, the current account of the instance is the target account.
        await TrySetInstanceCurrentAccountAsync(instanceKey, account.Id).ConfigureAwait(false);
        RaiseRunChanged(state.RunId);
    }

    /// <summary>
    /// Follow the current account: the running account is the current account of the instance; when "Undetermined", it enters pending processing. To continue running, the current account must be the same as the original running account.
    /// When the current account fills in the UID, it will be compared read-only once. If there is any inconsistency, only a warning will be logged, and the operation will continue as usual.
    /// </summary>
    /// <param name="state">This run. </param>
    /// <param name="instanceKey">The instance key of the execution instance. </param>
    /// <param name="ct">Run the cancellation token. </param>
    private async Task ResolveInstanceCurrentAccountAsync(RunState state, string instanceKey, CancellationToken ct)
    {
        var address = state.Snapshot.RootTask.TaskAddress + "/account";
        SetCurrentTask(state, address, "Determining running account.");
        // 1. Read the latest instance current account; if it cannot be read, the running account cannot be determined either.
        PuloniaGenshinAccountProfile? current;
        try { current = await _accounts.GetCurrentAccountAsync(instanceKey, ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        { throw new PuloniaRunAccountException("Unable to read the current account of the instance and no tasks were performed:" + ex.Message); }
        if (current is null)
            throw new PuloniaRunAccountException("The current account in this example has not been determined. Please set it in the title bar or account page first.");

        // 2. Continue running using the original running account: the current account of this instance must be the same.
        string? originalAccountId;
        lock (_runsGate)
            originalAccountId = state.ResumedFromRunId is not null ? state.AccountId : null;
        if (originalAccountId is not null && originalAccountId != current.Id)
        {
            var original = (await _accounts.LoadAccountsAsync(ct).ConfigureAwait(false)).Accounts
                .FirstOrDefault(account => account.Id == originalAccountId)?.Name ?? originalAccountId;
            throw new PuloniaRunAccountException(
                $"The original running account is '{original}', and the current account of this instance is '{current.Name}'. To continue running, the original running account will be used. Please change the current account of this instance to '{original}' before continuing.");
        }

        lock (_runsGate)
        {
            state.AccountId = current.Id;
            state.AccountSource = PuloniaTaskAccountSource.InstanceCurrent;
            state.UidCheck = PuloniaTaskUidCheck.Skipped;
            state.ObservedUid = null;
        }
        // Get the server of the current account of the instance in the daily time zone, and place it together with the running account.
        ApplyAccountServerTime(state, current);

        // 3. Obtain the occupancy of the running account (4.5): When the same account is running in other instances, it directly enters the pending process without waiting.
        AcquireAccountOccupancy(state, current, specified: false);

        // 4. UID comparison: If the account has a UID, it will be read only once (without pressing a key, about 3 seconds at most); if it cannot be read, it will be recorded as unmatched.
        if (current.Uid is { } expected)
        {
            SetCurrentTask(state, address, "Comparing in-game UIDs.");
            if (await _localNodes.TryReadUidAsync(ct).ConfigureAwait(false) is { } observed)
            {
                var matched = observed == expected;
                lock (_runsGate)
                {
                    state.UidCheck = matched ? PuloniaTaskUidCheck.Matched : PuloniaTaskUidCheck.Mismatched;
                    state.ObservedUid = matched ? null : observed;
                }
                // The mask log displays all logs above Information, and this warning will appear directly in the log window;
                // In this example, the notification, title bar logo prompt color and one-click modification are completed by the comparison results of the interface subscription account service.
                if (!matched)
                    _logger.LogWarning("{Warning}", $"The current account in this instance is “{current.Name}” (UID tail number {UidTail(expected)})."
                        + $"The game reads the last number {UidTail(observed)}. This time, still press '{current.Name}' to record the progress.");
            }
        }
        // 5. The comparison results (including unmatched results) are reported to the account service, only in memory
        PuloniaTaskUidCheck check;
        string? observedUid;
        lock (_runsGate)
        {
            check = state.UidCheck ?? PuloniaTaskUidCheck.Skipped;
            observedUid = state.ObservedUid;
        }
        _accounts.ReportUidCheck(current.Id, check, observedUid);
        await PersistCriticalStateAsync().ConfigureAwait(false);
        RaiseRunChanged(state.RunId);
    }

    /// <summary>
    /// Try your best to rewrite the current account of the instance; failure will only record the log and will not affect this run (the settings will be re-read at the beginning of the next run).
    /// </summary>
    /// <param name="instanceKey">Instance key. </param>
    /// <param name="accountId">New current account; empty means "undetermined". </param>
    private async Task TrySetInstanceCurrentAccountAsync(string instanceKey, string? accountId)
    {
        // Use an independent time limit: the running token may have been canceled when the switch fails or stops, but "Undetermined" should still be written down.
        using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try { await _accounts.SetCurrentAccountAsync(instanceKey, accountId, cleanup.Token).ConfigureAwait(false); }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Unable to change the current account of instance {InstanceKey} to {AccountId}", instanceKey, accountId ?? "Undetermined");
        }
    }

    /// <summary>UID tail number (last 4 digits), used for prompt text. </summary>
    /// <param name="uid">Full UID. </param>
    private static string UidTail(string uid) => uid.Length <= 4 ? uid : uid[^4..];

    /// <summary>
    /// Obtain the occupation of the running account (Overall Design 4.5), save the handle in the running state, and release it when the execution process ends.
    /// When it is occupied, there is no waiting or queuing, and the operation enters pending processing (A7); when the occupied file cannot be created, no task is performed.
    /// </summary>
    /// <param name="state">This run. </param>
    /// <param name="account">Running account. </param>
    /// <param name="specified">Whether it is the account specified by the plan (the prompt indicates that it has not been switched). </param>
    /// <exception cref="PuloniaRunAccountException">The account has been occupied or the occupied file cannot be created. </exception>
    private void AcquireAccountOccupancy(RunState state, PuloniaGenshinAccountProfile account, bool specified)
    {
        IDisposable? occupancy;
        PuloniaLockOwner? occupant;
        try
        {
            occupancy = _accounts.TryAcquireAccountOccupancy(account.Id, state.RunId, out occupant);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PuloniaTaskValidationException)
        {
            throw new PuloniaRunAccountException($"Unable to obtain the occupation of account '{account.Name}', no task has been performed: {ex.Message}");
        }
        if (occupancy is null)
        {
            var who = occupant is null ? "another instance" : PuloniaAccountService.DescribeOccupant(occupant);
            throw new PuloniaRunAccountException(specified
                ? $"Account '{account.Name}' is running on {who} and has not been switched this time. The same account cannot run on two instances at the same time."
                : $"Account “{account.Name}” is running on {who}. When multiple instances are running at the same time, please set a different current account for each instance.");
        }
        state.AccountOccupancy = occupancy;
    }

    /// <summary>
    /// Check before switching (Overall Design 4.6): The current account is the target account and another instance is online; if the instance settings cannot be read, press No Process and the operation will not be blocked.
    /// </summary>
    /// <param name="account">Target account. </param>
    /// <param name="ct">Run the cancellation token. </param>
    private async Task<IReadOnlyList<string>> ListDisplacedInstancesAsync(PuloniaGenshinAccountProfile account, CancellationToken ct)
    {
        try
        {
            return await _accounts.ListOtherOnlineInstancesUsingAccountAsync(account.Id, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Before switching, the check to read the current account of other instances failed, and it will be handled as if there is no conflict.");
            return [];
        }
    }

    /// <summary>
    /// Reason for not switching: For example, "Yun Yuanshen·a's current account is "C" and is online. Switching to "C" will push it offline, so it is not switched this time."
    /// </summary>
    /// <param name="instanceKeys">Instances that will be pushed offline. </param>
    /// <param name="account">Target account. </param>
    private static string DescribeDisplacement(IReadOnlyList<string> instanceKeys, PuloniaGenshinAccountProfile account)
        => $"{string.Join('、', instanceKeys.Select(PuloniaInstanceKey.Describe))}’s current account is “{account.Name}” and is online."
           + $"Switching to '{account.Name}' will push it offline, but it was not switched this time. You can manually run and confirm on this instance interface, or modify the current account of that instance first.";
}
