using System;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Continuous;

namespace BetterGenshinImpact.GameTask.QuestVoice;

/// <summary>Serial management starts and stops and owns all in-transit observations; the page life cycle does not participate in resource ownership. </summary>
public sealed class QuestVoiceSessionController(IQuestVoiceSessionFactory factory) : IAsyncDisposable, IDisposable
{
    /// <summary>Serialize creation, draining and release, canceling requests without waiting for the lock. </summary>
    private readonly SemaphoreSlim _lifecycle = new(1, 1);
    /// <summary>Protect frame reservations and session references. </summary>
    private readonly object _gate = new();
    /// <summary>Current single round session. </summary>
    private IQuestVoiceSession? _session;
    /// <summary>The cancellation source of this round of observation. </summary>
    private CancellationTokenSource? _lifetime;
    /// <summary>The last observation mission owned. </summary>
    private Task _observation = Task.CompletedTask;
    /// <summary>Received frame and in-transit frame markers. </summary>
    private bool _accepting, _observing, _disposed;
    /// <summary>Monotone frame number. Start and stop are serialized by the QuestVoiceService and the start token is canceled on stop. </summary>
    private long _sequence;

    /// <summary>Whether the sample has been accepted. </summary>
    public bool IsRunning { get { lock (_gate) return _accepting; } }
    /// <summary> Whether there is still a frame being processed. </summary>
    public bool IsObserving { get { lock (_gate) return _observing; } }
    /// <summary>Forward frame events and do not wait synchronously on the UI thread. </summary>
    public event Action<ContinuousFrameEvent>? FrameEvent;
    /// <summary>Repost the dubbing event. </summary>
    public event Action<ContinuousVoiceEvent>? VoiceEvent;
    /// <summary>Captures a single frame exception; subsequent observations will not be terminated. </summary>
    public event Action<Exception>? ObservationFailed;

    /// <summary>Repeat startup retains only one session; stop aborting an incomplete startup by canceling the startup token. </summary>
    public async Task StartAsync(CancellationToken token = default)
    {
        await _lifecycle.WaitAsync(token).ConfigureAwait(false);
        try
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                if (_accepting) return;
                token.ThrowIfCancellationRequested();
                _lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
            }
            try
            {
                var session = await factory.CreateAsync(_lifetime.Token).ConfigureAwait(false);
                lock (_gate) _session = session;
                session.FrameEvent += ForwardFrame;
                session.VoiceEvent += ForwardVoice;
                await session.StartAsync(_lifetime.Token).ConfigureAwait(false);
                lock (_gate)
                {
                    _lifetime.Token.ThrowIfCancellationRequested();
                    _sequence = 0;
                    _accepting = true;
                }
            }
            catch
            {
                await ReleaseSessionAsync().ConfigureAwait(false);
                throw;
            }
        }
        finally { _lifecycle.Release(); }
    }

    /// <summary> At most one frame is in transit, and the frame is dropped directly when busy; the caller hands over the ownership of the encoding result and no longer copies it. </summary>
    public bool TryObserve(byte[] owned, TimeSpan at, bool dialogueExitConfirmed = false)
    {
        lock (_gate)
        {
            if (!_accepting || _observing || _session is null) return false;
            var session = _session;
            var token = _lifetime!.Token;
            var sequence = ++_sequence;
            _observing = true;
            _observation = Task.Run(async () =>
            {
                try { await session.ObserveAsync(sequence, at, owned, token, dialogueExitConfirmed).ConfigureAwait(false); }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { }
                catch (Exception exception) { ObservationFailed?.Invoke(exception); }
                finally { lock (_gate) _observing = false; }
            });
            return true;
        }
    }

    /// <summary> Immediately blocks sampling and cancels observation; waits for backend serial draining, then releases dependencies. </summary>
    public async Task StopAsync(bool abortBackend = false)
    {
        lock (_gate)
        {
            _accepting = false;
            _lifetime?.Cancel();
            if (abortBackend) _session?.AbortBackend();
        }
        await _lifecycle.WaitAsync().ConfigureAwait(false);
        try { await ReleaseSessionAsync().ConfigureAwait(false); }
        finally { _lifecycle.Release(); }
    }

    /// <summary>First stop the core to immediately cancel the playback, then empty the observation, and finally release the current round of dependencies. </summary>
    private async Task ReleaseSessionAsync()
    {
        IQuestVoiceSession? session;
        Task observation;
        lock (_gate) { _accepting = false; session = _session; observation = _observation; }
        try
        {
            if (session is not null)
                await Task.WhenAll(session.StopAsync(), observation).ConfigureAwait(false);
            else await observation.ConfigureAwait(false);
        }
        finally
        {
            try
            {
                if (session is not null)
                {
                    session.FrameEvent -= ForwardFrame;
                    session.VoiceEvent -= ForwardVoice;
                    await session.DisposeAsync().ConfigureAwait(false);
                }
            }
            finally
            {
                lock (_gate)
                {
                    _session = null;
                    _lifetime?.Dispose();
                    _lifetime = null;
                }
            }
        }
    }

    /// <summary>Events are only forwarded, and the UI is delivered asynchronously by the host. </summary>
    private void ForwardFrame(ContinuousFrameEvent value) => FrameEvent?.Invoke(value);
    /// <summary>Events are only forwarded to avoid the core waiting for the UI Dispatcher. </summary>
    private void ForwardVoice(ContinuousVoiceEvent value) => VoiceEvent?.Invoke(value);
    /// <summary>Allows repeated release and prohibits restarting afterward. </summary>
    public async ValueTask DisposeAsync()
    {
        lock (_gate) _disposed = true;
        await StopAsync(abortBackend: true).ConfigureAwait(false);
    }

    /// <summary>Compatible with BetterGI host's synchronous container release; normal exit has been asynchronously drained by App.OnExit. </summary>
    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();
}
