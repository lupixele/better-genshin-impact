using System;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Pulonia.Models;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// Holds the running status of this instance (<c>instances/&lt;Instance directory name&gt;/state.json</c>) and provides the only write entry: Clone → Modify → Save → Submit.
/// The submitted status object will not be modified thereafter (copy-on-write), and read-only queries can read <see cref="Current"/> directly without locking;
/// When the key status writing fails, the circuit breaker is broken, and the task service stops the automatic operation of this instance accordingly.
/// </summary>
/// <remarks>
/// Clone only copies each collection, and the elements (running records, trigger cursors) are shared by the old and new states. Therefore, when modifying the candidate state, only the entire item can be added, deleted, or replaced.
/// Existing elements cannot be modified in place; all writes within the service adhere to this convention.
/// </remarks>
internal sealed class PuloniaTaskRunStateStore : IDisposable
{
    /// <summary>
    /// Read and write the state.json file.
    /// </summary>
    private readonly PuloniaTaskStore _store;

    /// <summary>
    /// The instance key of this instance determines which instance directory state.json is read and written; the running status is only written by this instance.
    /// </summary>
    private readonly string _instanceKey;

    /// <summary>
    /// Serialized candidate state generation, durable writes, and memory commits.
    /// </summary>
    private readonly SemaphoreSlim _stateGate = new(1, 1);

    /// <summary>
    /// The current status of the latest successful placement; it will not be modified after submission, and the reference will be replaced and submitted.
    /// </summary>
    private PuloniaTaskState _persistentState = new();

    /// <summary>
    /// Prevent subsequent automatic actions after failure to write key status to avoid continuing execution when the status is uncertain.
    /// </summary>
    private Exception? _persistenceFailure;

    /// <summary>
    /// Establish running status storage; construct files that do not read or write.
    /// </summary>
    /// The file storage where <param name="store">state.json is located. </param>
    /// <param name="instanceKey">The instance key of this instance. </param>
    public PuloniaTaskRunStateStore(PuloniaTaskStore store, string instanceKey)
    {
        PuloniaInstanceKey.Validate(instanceKey);
        _store = store;
        _instanceKey = instanceKey;
    }

    /// <summary>
    /// The status of the latest successful placement, read-only; the caller cannot modify any of the objects.
    /// </summary>
    public PuloniaTaskState Current => Volatile.Read(ref _persistentState);

    /// <summary>
    /// The first key write failed; empty means it has not been blown yet.
    /// </summary>
    public Exception? Failure => Volatile.Read(ref _persistenceFailure);

    /// <summary>
    /// Load the status of this instance (including backup rollback) from the file as the starting point for subsequent writes. Only called once when the service is initialized.
    /// </summary>
    /// <param name="ct">Cancel token. </param>
    /// <returns> Whether to restore from backup due to missing or damaged official files. </returns>
    public async Task<bool> LoadAsync(CancellationToken ct)
    {
        var loaded = await _store.LoadStateAsync(_instanceKey, ct).ConfigureAwait(false);
        Volatile.Write(ref _persistentState, loaded.State);
        return loaded.RecoveredFromBackup;
    }

    /// <summary>
    /// The only write entry: copy the current state in the state gate, apply modifications, save it permanently, and only submit it as the new current state after success.
    /// </summary>
    /// <param name="mutate">Modify the candidate state; it is not saved when thrown, nor is it considered a write failure. </param>
    /// <param name="ct">Waiting status gate and saving the used token; interruption by the caller due to token cancellation is not considered a write failure. </param>
    /// <param name="committed">A synchronization callback that is still executed in the status gate after being successfully saved and submitted, used to make the memory object and the placed content take effect at the same time. </param>
    /// <exception cref="Exception">Thrown as is when saving fails, and (except when canceled by the caller) is recorded as the cause of the circuit breaker. </exception>
    public async Task MutateAsync(Action<PuloniaTaskState> mutate, CancellationToken ct, Action? committed = null)
    {
        await _stateGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // 1. Clone: ​​Only the collection is copied, and the elements are shared with the submitted state
            var candidate = Clone(_persistentState);
            // 2. Modification: The set of candidate states are all new instances and can be added or deleted directly.
            mutate(candidate);
            candidate.Sequence = checked(candidate.Sequence + 1);
            // 3. Save: The memory status remains the previous version when it fails.
            try
            {
                await _store.SaveStateAsync(_instanceKey, candidate, ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                if (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                    ReportFailure(ex);
                throw;
            }
            // 4. Commit: After replacing the reference, the read-only query immediately sees the new version
            Volatile.Write(ref _persistentState, candidate);
            committed?.Invoke();
        }
        finally
        {
            _stateGate.Release();
        }
    }

    /// <summary>
    /// Log critical write failures (only the first reason is retained); failures of writes not completed within this class (such as historical archiving) are reported by the caller.
    /// </summary>
    /// <param name="failure">Failure reason. </param>
    public void ReportFailure(Exception failure)
        => Interlocked.CompareExchange(ref _persistenceFailure, failure, null);

    /// <summary>
    /// After the key status writing fails, new or continued requests will be rejected, and the site will be reserved for manual processing.
    /// </summary>
    /// <exception cref="InvalidOperationException">has been blown. </exception>
    public void ThrowIfFailed()
    {
        if (Failure is { } failure)
            throw new InvalidOperationException("Pulonia critical status writing failed and automatic operation has stopped.", failure);
    }

    /// <summary>
    /// Release the status gate.
    /// </summary>
    public void Dispose() => _stateGate.Dispose();

    /// <summary>
    /// Each collection of states is copied, and the elements are inherited from the same instance.
    /// </summary>
    private static PuloniaTaskState Clone(PuloniaTaskState state) => new()
    {
        SchemaVersion = state.SchemaVersion,
        Sequence = state.Sequence,
        PendingRequests = [.. state.PendingRequests],
        ActiveRun = state.ActiveRun,
        PendingArchives = [.. state.PendingArchives],
        TriggerStates = [.. state.TriggerStates]
    };
}
