using System;
using System.Threading;

namespace BetterGenshinImpact.Core.Recognition.ONNX;

public interface IInferenceBenchmarkLeaseProvider
{
    bool IsAvailable { get; }
    IDisposable Acquire();
}

/// <summary>Use the same lock as the independent task, pause and wait for the automatic recognition frame being executed to complete. </summary>
public sealed class InferenceBenchmarkCoordinator(SemaphoreSlim taskSemaphore, Func<IDisposable> suspend) : IInferenceBenchmarkLeaseProvider
{
    public bool IsAvailable => taskSemaphore.CurrentCount > 0;
    public IDisposable Acquire()
    {
        if (!taskSemaphore.Wait(0)) throw new InvalidOperationException("Please stop the running tasks first and then perform inference speed testing.");
        try { return new Lease(taskSemaphore, suspend()); }
        catch { taskSemaphore.Release(); throw; }
    }

    private sealed class Lease(SemaphoreSlim semaphore, IDisposable suspension) : IDisposable
    {
        private int _disposed;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            try { suspension.Dispose(); }
            finally { semaphore.Release(); }
        }
    }
}
