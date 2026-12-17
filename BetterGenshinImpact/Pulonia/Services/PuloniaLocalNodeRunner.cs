using System;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Pulonia.Executors;
using BetterGenshinImpact.Pulonia.Models;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// Execute a snapshot leaf node, prepare an account, or read the current UID in the game of this process. All runs (including those sent by the master instance to this instance) are executed in the same order:
/// Obtain the lease → Verify UID → Create context → Enter the session scope → Call the executor; the lease is reacquired for each attempt, and the lease is not held across retries.
/// </summary>
internal sealed class PuloniaLocalNodeRunner
{
    /// <summary>
    /// Account preparation and verification; if there is no registration, the UID is not verified, and the account preparation fails directly.
    /// </summary>
    private readonly IPuloniaGenshinAccountSwitcher? _accountSwitcher;

    /// <summary>
    /// Obtains access to game input ownership and running environment; uses the game task coordinator by default, and unit tests can be replaced with leases that do not touch the game.
    /// </summary>
    internal Func<CancellationToken, Task<PuloniaGameTaskLease>> AcquireLeaseAsync { get; set; }

    /// <summary>
    /// Create a local node execution entry.
    /// </summary>
    /// <param name="gameTaskCoordinator">Game node coordinator. </param>
    /// <param name="accountSwitcher">Account switching and verification. </param>
    public PuloniaLocalNodeRunner(PuloniaGameTaskCoordinator gameTaskCoordinator, IPuloniaGenshinAccountSwitcher? accountSwitcher)
    {
        AcquireLeaseAsync = gameTaskCoordinator.AcquireAsync;
        _accountSwitcher = accountSwitcher;
    }

    /// <summary>
    /// Perform a node attempt.
    /// </summary>
    /// <param name="executor">The executor corresponding to the node type. </param>
    /// <param name="task">Snapshot node. </param>
    /// The run ID to which <param name="runId"> belongs. </param>
    /// <param name="snapshot">Run snapshot. </param>
    /// <param name="attempt">Number of attempts starting from 1. </param>
    /// <param name="requiresGameSession"> Whether the node requires a game session. </param>
    /// <param name="expectedUid">Specify the UID of the account to be verified before running the game node; if it is empty, it will not be verified. </param>
    /// <param name="accountId">The running account ID of this run; empty if undetermined. </param>
    /// <param name="ct">Node cancels token. </param>
    /// <returns>Executor result. </returns>
    /// <exception cref="PuloniaGenshinAccountException">The UID verification failed after obtaining the input, and the business was not entered. </exception>
    public async Task<PuloniaTaskOutcome> ExecuteAsync(IPuloniaTaskExecutor executor, PuloniaTaskPreparedTask task,
        string runId, PuloniaTaskSnapshot snapshot, int attempt, bool requiresGameSession, string? expectedUid,
        string? accountId, CancellationToken ct)
    {
        // 1. The game node obtains input ownership and operating environment; pure tasks do not touch the game
        using var lease = requiresGameSession ? await AcquireLeaseAsync(ct).ConfigureAwait(false) : null;
        // 2. Operation of designated account: re-verify the actual UID after obtaining the input, and do not enter the business if the identity does not match
        if (lease is not null && expectedUid is not null)
            await VerifyAsync(lease.Runtime, expectedUid, ct).ConfigureAwait(false);
        // 3. The game node hands the running environment of the lease record to the executor, and the tasks within the node only use it
        var context = new PuloniaTaskExecutionContext(runId, snapshot, attempt, task.TaskAddress, lease?.Runtime, accountId);
        // 4. Mark the session while holding the task lock, and the task can no longer be started through TaskRunner inside the executor
        using (lease is not null ? GameTaskSessionScope.Enter() : null)
        {
            return await executor.ExecuteAsync(task, context, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Prepare the specified account in the game of this process and return the complete verification UID; verify the historical UID when continuing the game.
    /// </summary>
    /// <param name="account">Run the fixed account information in the snapshot; the picture is read according to the snapshot path, and the latest value of the credentials is read according to the fixed target name of the account. </param>
    /// <param name="expectedUid">The verified UID of the historical run when continuing the run; it is empty for the new run. </param>
    /// <param name="switchStarted">The number changer is called when it is about to leave the main interface to log out or log in; when it fails later, the caller will change the current account of the instance to "Undetermined" accordingly. </param>
    /// <param name="ct">Cancel token. </param>
    /// <returns> Complete verification of UID. </returns>
    /// <exception cref="PuloniaGenshinAccountException">Unable to prepare game environment, switch or verify account. </exception>
    public async Task<string> PrepareAccountAsync(PuloniaGenshinAccountProfile account, string? expectedUid,
        Action switchStarted, CancellationToken ct)
    {
        var accountSwitcher = _accountSwitcher
                              ?? throw new PuloniaGenshinAccountException("The current instance does not have the ability to switch accounts.", new InvalidOperationException());
        // 1. Account preparation also requires exclusive game input; if the environment cannot be prepared, it will be treated as account failure and no business will be entered.
        PuloniaGameTaskLease preparedLease;
        try { preparedLease = await AcquireLeaseAsync(ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        { throw new PuloniaGenshinAccountException("Unable to prepare the account's game environment:" + ex.Message, ex); }
        using var lease = preparedLease;
        // 2. Switch and verify; the actual historical UID must be verified before continuing, and another current login account cannot be automatically used.
        try
        {
            var uid = await accountSwitcher.PrepareAsync(lease.Runtime, account, switchStarted, ct).ConfigureAwait(false);
            if (expectedUid is null)
                return uid;
            await accountSwitcher.VerifyAsync(lease.Runtime, expectedUid, ct).ConfigureAwait(false);
            return expectedUid;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The failure reason is written to the log window and execution record by the caller (task service or remote node host), which is only converted to account failure.
            throw new PuloniaGenshinAccountException(ex.Message, ex);
        }
    }

    /// <summary>
    /// Read the current UID read-only in the game of this process for comparison with the UID of the current account: no key press, up to about 3 seconds.
    /// If there is no number cutter, the game environment cannot be obtained, or the recognition fails, null will be returned (recorded as unmatched) and the operation will not be blocked.
    /// </summary>
    /// <param name="ct">Cancel token. </param>
    /// <returns>Complete UID; null if not readable. </returns>
    public async Task<string?> TryReadUidAsync(CancellationToken ct)
    {
        if (_accountSwitcher is null)
            return null;
        try
        {
            using var lease = await AcquireLeaseAsync(ct).ConfigureAwait(false);
            return await _accountSwitcher.TryReadUidAsync(lease.Runtime, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // If the UID cannot be read, it is just not compared; game environment problems are reported by subsequent game nodes according to the original rules.
            return null;
        }
    }

    /// <summary>
    /// Verify the current login UID; skip if there is no account switching capability (pure task service).
    /// </summary>
    private async Task VerifyAsync(GameRuntime runtime, string expectedUid, CancellationToken ct)
    {
        if (_accountSwitcher is null) return;
        try { await _accountSwitcher.VerifyAsync(runtime, expectedUid, ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        { throw new PuloniaGenshinAccountException(ex.Message, ex); }
    }
}
