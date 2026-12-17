using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Pulonia.Models;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// Determination, successful settlement and operation preview of map tracking route CD. The completion record belongs to the progress of the running account and is read and written by the account service;
/// The node results and the completed route are written into the running status of this instance.
/// </summary>
public sealed partial class PuloniaTaskService
{
    /// <summary>
    /// Determine the route CD based on the completion record of the running account: Before judgment, the account service compares the file modification time, and other instances will re-read after writing or clearing.
    /// </summary>
    /// <param name="state">This run. </param>
    /// <param name="rule">Node fixed refresh rules. </param>
    /// <param name="ct">Run the cancellation token. </param>
    /// <exception cref="InvalidOperationException">The running account has not been determined for this run. </exception>
    private async Task<PuloniaRouteCooldownStatus> GetRouteCooldownStatusAsync(RunState state, PuloniaRouteRefreshRule rule,
        CancellationToken ct)
    {
        var index = await _accounts.GetRouteCompletionIndexAsync(GetRouteAccountId(state), ct).ConfigureAwait(false);
        return PuloniaRouteCooldown.GetStatus(rule, index.Find(rule.FileIdentity), DateTimeOffset.UtcNow,
            state.Request.ServerUtcOffsetMinutes);
    }

    /// <summary>
    /// The running account used by route CD. The map tracking node requires the game, and its running account must have been determined at the beginning of its operation; if not, it means that the process has gone wrong and cannot continue.
    /// </summary>
    /// <param name="state">This run. </param>
    private static string GetRouteAccountId(RunState state)
        => state.AccountId ?? throw new InvalidOperationException("The map tracking node needs to determine and record the route CD according to the running account, but the running account was not determined for this run.");

    /// <summary>
    /// After the entire route is successful, submit it in a fixed order: first write the completion record (durable) of the running account, and then write the node results and this completed route into the running status of this instance.
    /// When a crash occurs between the two steps, the completion record already exists. Continue running or press CD to skip the next run. Failure to write to the disk in any step will cause a fuse, and success cannot be treated as a retryable ordinary node failure.
    /// </summary>
    /// <param name="state">This run. </param>
    /// <param name="task">Successful map tracking node. </param>
    /// <param name="rule">Node fixed refresh rules. </param>
    /// <param name="result"> Already contains the node results of the route CD description. </param>
    /// <param name="ct">Node token; only checked before entering commit. </param>
    private async Task CommitRouteSuccessAsync(RunState state, PuloniaTaskPreparedTask task,
        PuloniaRouteRefreshRule rule, PuloniaTaskNodeResult result, CancellationToken ct)
    {
        // 1. It must not be canceled before entering the submission; it will no longer respond to the node token after that.
        ct.ThrowIfCancellationRequested();
        var accountId = GetRouteAccountId(state);
        var completion = new PuloniaRouteCompletion
        {
            Route = rule.FileIdentity,
            CompletedAt = result.FinishedAt.ToUniversalTime(),
            RunId = state.RunId,
            TaskAddress = task.TaskAddress,
            Attempt = result.Attempt,
            Instance = state.Instance,
            Rule = PuloniaRouteCompletionRule.From(rule)
        };
        // Once disk writing starts, use an independent time limit to complete the entire settlement, and do not reuse node tokens that may be canceled at any time.
        using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        // 2. Step 1: Read and rewrite the completion record of the running account in the write lock; the same run, node, and repeated writes are idempotent.
        try
        {
            await _accounts.RecordRouteCompletionAsync(accountId, completion, cleanup.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            throw ReportRouteCommitFailure(state, "The route completion record failed to be written to disk and automatic operation has stopped:", ex);
        }
        // 3. Step 2: The node results, the completed route and the completed address are written into state.json in the same replacement.
        try
        {
            // Run the collection projection first and then append. You cannot use PersistStateAsync that is projected at the end, otherwise the appended content will be overwritten.
            await _runState.MutateAsync(candidate =>
            {
                ProjectRuns(candidate, null);
                if (candidate.ActiveRun is not { } active || active.RunId != state.RunId)
                    throw new InvalidOperationException("The route successfully settled when the activity run was changed.");
                active.NodeResults.Add(result);
                active.RouteCompletions.Add(completion);
                active.CompletedTaskAddresses.Add(task.TaskAddress);
            }, cleanup.Token, committed: () =>
            {
                // After the disk is successfully downloaded, the memory is updated in the same status gate. Subsequent write activity operations must include this success.
                lock (_runsGate)
                {
                    state.NodeResults.Add(result);
                    state.RouteCompletions.Add(completion);
                    state.CompletedTaskAddresses.Add(task.TaskAddress);
                }
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // The completion record has been written: the next run will skip this route by pressing CD, and this instance will stop automatically running and wait for processing.
            throw ReportRouteCommitFailure(state, "The route completion record has been written, but the node result failed to be written to disk and automatic operation has stopped:", ex);
        }
        RaiseRunChanged(state.RunId);
    }

    /// <summary>The circuit breaker automatically runs and writes the reason into the running message, returning the exception to be thrown. </summary>
    /// <param name="state">This run. </param>
    /// <param name="prefix">Message prefix. </param>
    /// <param name="error">The reason why disk writing failed. </param>
    private InvalidOperationException ReportRouteCommitFailure(RunState state, string prefix, Exception error)
    {
        _runState.ReportFailure(error);
        var message = prefix + error.Message;
        lock (_runsGate)
            state.Message = message;
        return new InvalidOperationException(message, error);
    }

    /// <inheritdoc />
    public async Task<PuloniaTaskRunPreview> PreviewAsync(PuloniaTaskRequest request, string? accountId = null,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposeStarted) != 0, this);
        await _initialization.WaitAsync(ct).ConfigureAwait(false);
        // 1. Fixed the snapshot the same as the commit: the run account settings, references and directory expansion are all as currently configured
        var fixedRequest = CloneAndValidateRequest(request, serverUtcOffsetMinutes: PuloniaServerTime.GetUtcOffsetMinutes());
        var prepared = await PrepareRunAsync(fixedRequest, ct).ConfigureAwait(false);
        // 2. Select an account: the caller specifies → this account; the plan specifies the account → this account; follow the current account → the current account of this instance (return to the first one in the list if undetermined)
        var (account, notice) = await ResolvePreviewAccountAsync(prepared.Snapshot, accountId, ct).ConfigureAwait(false);
        var offset = PuloniaServerTime.GetUtcOffsetMinutes(account.ServerTimeZone);
        var index = await _accounts.GetRouteCompletionIndexAsync(account.Id, ct).ConfigureAwait(false);
        var now = DateTimeOffset.UtcNow;
        // 3. Determine one by one according to the order of execution; after the previous execution of the same route is expected to be successful, the nodes that check CD later will be skipped.
        var executed = new Dictionary<string, string>(StringComparer.Ordinal);
        var items = new List<PuloniaTaskRunPreviewItem>();
        foreach (var task in EnumerateLeafTasks(prepared.Snapshot.RootTask))
        {
            if (!task.IsEnabled)
            {
                items.Add(new PuloniaTaskRunPreviewItem { TaskAddress = task.TaskAddress, Name = task.Name,
                    TaskType = task.TaskType, Outcome = PuloniaTaskPreviewOutcome.Disabled });
                continue;
            }
            if (task.TaskType != "pathing")
            {
                items.Add(new PuloniaTaskRunPreviewItem { TaskAddress = task.TaskAddress, Name = task.Name,
                    TaskType = task.TaskType, Outcome = PuloniaTaskPreviewOutcome.Execute });
                continue;
            }
            var rule = task.RefreshRule ?? PuloniaRouteCooldown.Resolve(task.Path, task.Resource, task.Parameters);
            var route = rule.FileIdentity;
            var status = PuloniaRouteCooldown.GetStatus(rule, index.Find(route), now, offset);
            var outcome = status.State switch
            {
                PuloniaRouteCooldownState.CoolingDown => PuloniaTaskPreviewOutcome.CoolingDown,
                PuloniaRouteCooldownState.Completed => PuloniaTaskPreviewOutcome.Completed,
                _ when rule.IsChecked && executed.ContainsKey(route) => PuloniaTaskPreviewOutcome.RepeatedInRun,
                _ => PuloniaTaskPreviewOutcome.Execute
            };
            if (outcome == PuloniaTaskPreviewOutcome.Execute)
                executed.TryAdd(route, task.Name);
            items.Add(new PuloniaTaskRunPreviewItem
            {
                TaskAddress = task.TaskAddress, Name = task.Name, TaskType = task.TaskType, Outcome = outcome,
                Rule = rule, Cooldown = status,
                RepeatedTaskName = outcome == PuloniaTaskPreviewOutcome.RepeatedInRun ? executed[route] : null
            });
        }
        return new PuloniaTaskRunPreview(prepared.Plan.Name, account.Id, account.Name, notice, offset, now, items);
    }

    /// <summary>
    /// Run preview reads the completion record of which account: the account specified by the caller; otherwise, according to the scheduled run account settings - specify the account as this account,
    /// Follow the current account as the current account of this instance. If it is not determined, return to the first account in the list and give an explanation. The actual operation is subject to the running account determined at the beginning of the operation.
    /// </summary>
    /// <param name="snapshot">Preview the prepared snapshot. </param>
    /// <param name="accountId">The account ID that the caller wants to view; when empty, select according to plan settings. </param>
    /// <param name="ct">Cancel token. </param>
    /// <returns>Preview account and description (empty when selected normally). </returns>
    private async Task<(PuloniaGenshinAccountProfile Account, string? Notice)> ResolvePreviewAccountAsync(
        PuloniaTaskSnapshot snapshot, string? accountId, CancellationToken ct)
    {
        var accounts = (await _accounts.LoadAccountsAsync(ct).ConfigureAwait(false)).Accounts;
        // 1. Temporarily switch the account to be viewed on the interface
        if (accountId is not null)
            return (accounts.FirstOrDefault(account => account.Id == accountId)
                    ?? throw new PuloniaTaskValidationException("preview/account_id", "The account you want to view no longer exists, please select again."), null);
        // 2. Plan to specify the account: give priority to the latest data (name, server) in the directory, and use the snapshot fixed data if it has been deleted.
        if (snapshot.GenshinAccountJson is { } accountJson)
        {
            var specified = PuloniaTaskJson.Read<PuloniaGenshinAccountProfile>(accountJson);
            return (accounts.FirstOrDefault(account => account.Id == specified.Id) ?? specified, null);
        }
        // 3. Follow the current account: the current account of this instance (running always submits its instance execution)
        if (await _accounts.GetCurrentAccountAsync(_accounts.CurrentInstanceKey, ct).ConfigureAwait(false) is { } current)
            return (current, null);
        var first = accounts[0];
        return (first, $"The current account of this instance has not been determined, and is predicted based on the first account '{first.Name}' in the account list; the current account of this instance needs to be set before actual operation.");
    }
}
