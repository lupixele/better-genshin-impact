using System;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.Service.AccountRecords;

/// <summary>Uniformly coordinate task execution and manual writing; automatic reporting does not go through this access control. </summary>
public sealed class AccountRecordsInteractionGate : ObservableObject
{
    /// <summary>All tasks and account interfaces share the same manual operation switch. </summary>
    public static AccountRecordsInteractionGate Instance { get; } = new();
    /// <summary>Protect task entry and manual submission to avoid race conditions when tasks start after checking. </summary>
    private readonly SemaphoreSlim _gate = new(1, 1);
    /// <summary>The number of tasks that still hold manual operation locks. </summary>
    private int _taskCount;
    /// <summary> Manual changes to account data are prohibited during task running. </summary>
    public bool IsLocked => Volatile.Read(ref _taskCount) > 0;
    /// <summary>Uniformly explain the reasons for rejection to the manual operation. </summary>
    public const string LockedMessage = "The task is running, and it is not possible to manually modify the data of Koga House; task reporting will not be affected.";

    /// <summary>Hold when the task starts and released when it ends, is canceled or abnormal; supports overlapping of multiple callers. </summary>
    public async Task<IDisposable> LockForTaskAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try { Interlocked.Increment(ref _taskCount); }
        finally { _gate.Release(); }
        OnPropertyChanged(nameof(IsLocked));
        return new Lease(() =>
        {
            Interlocked.Decrement(ref _taskCount);
            OnPropertyChanged(nameof(IsLocked));
        });
    }

    /// <summary> Manual pre-submit check; held until the end of writing, the task startup will wait for the completion of the started submission. </summary>
    public async Task<IDisposable> EnterManualAsync()
    {
        await _gate.WaitAsync();
        if (IsLocked)
        {
            _gate.Release();
            throw new InvalidOperationException(LockedMessage);
        }
        return new Lease(() => _gate.Release());
    }

    /// <summary>Manually write the unified entrance; the lock only covers the submission itself, and does not cover subsequent refreshes, prompts or pop-ups. </summary>
    public async Task ExecuteManualAsync(Func<Task> action)
    {
        using var access = await EnterManualAsync();
        await action();
    }

    /// <summary>Execute manual submission with a return value, and it will also be automatically released in case of exception. </summary>
    public async Task<T> ExecuteManualAsync<T>(Func<Task<T>> action)
    {
        using var access = await EnterManualAsync();
        return await action();
    }

    /// <summary>A releasable operation token. </summary>
    private sealed class Lease(Action release) : IDisposable
    {
        /// <summary>Atomic take away callback to avoid repeated unlocking. </summary>
        private Action? _release = release;
        /// <summary>Release the lock held this time. </summary>
        public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
    }
}
