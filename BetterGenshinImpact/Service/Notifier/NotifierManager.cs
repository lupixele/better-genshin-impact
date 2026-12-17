using BetterGenshinImpact.Service.Notifier.Exception;
using BetterGenshinImpact.Service.Notifier.Interface;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Service.Notification.Model;

namespace BetterGenshinImpact.Service.Notifier;

/// <summary>
/// Notifier Manager. Coordinate the notifier life cycle with "Send Lease":
///
/// Lease model:
/// - The sender (SendNotificationToAllAsync / SendNotificationAsync) is inside the _sync lock
///   Atomicly take the snapshot + increment the lease count for each notifier, ensuring that the snapshot is taken synchronously with the lease.
/// - Release the lease after the transmission is completed (count down, wake up the waiter).
/// - Remover (RemoveAllNotifiers) atomically replaces the set within the _sync lock,
///   Then wait for the leases of all old notifiers to be returned (Monitor.Wait, no fixed timeout) before Dispose.
///
/// This guarantees that: the old collection will not be released in the middle of sending, and the new collection will take effect immediately to receive new sendings.
/// </summary>
public class NotifierManager
{
    private readonly object _sync = new();
    private List<INotifier> _notifiers = [];
    private readonly Dictionary<INotifier, int> _leases = new();

    public static ILogger Logger { get; } = App.GetLogger<NotifierManager>();

    public NotifierManager()
    {
    }

    public void RegisterNotifier(INotifier notifier)
    {
        lock (_sync)
        {
            _notifiers.Add(notifier);
        }
    }

    public void RemoveNotifier<T>() where T : INotifier
    {
        INotifier[] removed;
        lock (_sync)
        {
            removed = _notifiers.Where(o => o is T).ToArray();
            _notifiers = _notifiers.Where(o => o is not T).ToList();
        }

        WaitForLeasesReleased(removed);
        foreach (var n in removed)
        {
            (n as IDisposable)?.Dispose();
        }
    }

    public void RemoveAllNotifiers()
    {
        INotifier[] old;
        lock (_sync)
        {
            old = _notifiers.ToArray();
            _notifiers = [];
        }

        WaitForLeasesReleased(old);
        foreach (var n in old)
        {
            (n as IDisposable)?.Dispose();
        }
    }

    public INotifier? GetNotifier<T>() where T : INotifier
    {
        lock (_sync)
        {
            return _notifiers.FirstOrDefault(o => o is T);
        }
    }

    /// <summary>
    /// Send a single notifier on a lease (counted in transit for use by the normal notification path).
    /// </summary>
    public async Task SendNotificationAsync(INotifier notifier, BaseNotificationData content)
    {
        Lease? lease;
        lock (_sync)
        {
            lease = TryAcquireLeaseLocked(notifier);
        }

        if (lease == null)
            return;

        try
        {
            try
            {
                await notifier.SendAsync(content);
            }
            catch (System.Exception ex)
            {
                LogNotifierFailure(notifier, ex);
            }
        }
        finally
        {
            ReleaseLease(lease);
        }
    }

    /// <summary>
    /// Send notifications to the specified type of notifier on a lease basis (in-transit count, for use by the normal notification path).
    /// </summary>
    public async Task SendNotificationAsync<T>(BaseNotificationData content) where T : INotifier
    {
        INotifier? notifier;
        Lease? lease;
        lock (_sync)
        {
            notifier = _notifiers.FirstOrDefault(o => o is T);
            lease = notifier != null ? TryAcquireLeaseLocked(notifier) : null;
        }

        if (notifier == null || lease == null)
            return;

        try
        {
            try
            {
                await notifier.SendAsync(content);
            }
            catch (System.Exception ex)
            {
                LogNotifierFailure(notifier, ex);
            }
        }
        finally
        {
            ReleaseLease(lease);
        }
    }

    /// <summary>
    /// Sent to all notifiers. Acquire leases for each notifier synchronously when taking a snapshot while holding the lock.
    /// Avoid race conditions with RemoveAllNotifiers that may cause instances in snapshots to be released or fail to obtain leases.
    /// </summary>
    public async Task SendNotificationToAllAsync(BaseNotificationData content)
    {
        var leased = new List<(INotifier Notifier, Lease Lease)>();
        lock (_sync)
        {
            foreach (var notifier in _notifiers)
            {
                var lease = TryAcquireLeaseLocked(notifier);
                if (lease != null)
                    leased.Add((notifier, lease));
            }
        }

        try
        {
            await Task.WhenAll(leased.Select(item => SendWithLeaseAsync(item.Notifier, item.Lease, content)));
        }
        finally
        {
            foreach (var item in leased)
            {
                ReleaseLease(item.Lease);
            }
        }
    }

    /// <summary>
    /// Test the specified notifier and return error information for UI display; test sending is also included in the lease count.
    /// </summary>
    public async Task<string?> SendTestAsync<T>(BaseNotificationData content) where T : INotifier
    {
        INotifier? notifier;
        Lease? lease;
        lock (_sync)
        {
            notifier = _notifiers.FirstOrDefault(o => o is T);
            lease = notifier != null ? TryAcquireLeaseLocked(notifier) : null;
        }

        if (notifier == null)
            return "Notification type not enabled";
        if (lease == null)
            return "Notifier is being removed, please try again later";

        try
        {
            try
            {
                await notifier.SendAsync(content);
                return null;
            }
            catch (System.Exception ex)
            {
                return ex.Message;
            }
        }
        finally
        {
            ReleaseLease(lease);
        }
    }

    /// <summary>
    /// The send is performed while the lease is held; the lease guarantees that the notifier will not be released by RemoveAllNotifiers during the send.
    /// The exception is swallowed and logged (without interrupting other tasks sent by Task.WhenAll).
    /// </summary>
    private async Task SendWithLeaseAsync(INotifier notifier, Lease lease, BaseNotificationData content)
    {
        try
        {
            await notifier.SendAsync(content);
        }
        catch (System.Exception ex)
        {
            Logger.LogWarning("{name} Notification sending failed: {ex}", notifier.Name, ex.Message);
        }
    }

    /// <summary>
    /// Log the notification failure. Give the WeChat Clawbot push session expiration (ret=-2 prepare failed)
    /// Clear solution tips guide users to privately message Clawbot any content on WeChat to activate the push port.
    /// </summary>
    private static void LogNotifierFailure(INotifier notifier, System.Exception ex)
    {
        if (ex is WechatClawbotSessionExpiredException)
        {
            Logger.LogWarning("The WeChat Clawbot push permission has expired. Please privately message Clawbot any content on WeChat to activate the push port.");
        }
        else
        {
            Logger.LogWarning("{name} Notification sending failed: {ex}", notifier.Name, ex.Message);
        }
    }

    /// <summary>
    /// Called while holding _sync: if the notifier is still registered, increment its lease count and return the Lease handle,
    /// Otherwise returns null (the notifier has been removed and should not continue sending).
    /// </summary>
    private Lease? TryAcquireLeaseLocked(INotifier notifier)
    {
        if (!_notifiers.Contains(notifier))
            return null;

        _leases[notifier] = _leases.TryGetValue(notifier, out var c) ? c + 1 : 1;
        return new Lease(this, notifier);
    }

    private void ReleaseLease(Lease lease)
    {
        lock (_sync)
        {
            if (_leases.TryGetValue(lease.Notifier, out var count))
            {
                if (count <= 1)
                    _leases.Remove(lease.Notifier);
                else
                    _leases[lease.Notifier] = count - 1;
            }

            // Wake up the release party waiting for the lease to be released
            Monitor.PulseAll(_sync);
        }
    }

    /// <summary>
    /// Waits within a _sync lock for all leases of the given notifier set to be returned (Monitor.Wait, no fixed timeout).
    /// Called by RemoveAllNotifiers / RemoveNotifier, it is guaranteed to be released after the sending is completed.
    /// Note: While holding _sync and waiting, new sending will be blocked (because TryAcquireLease is also in the lock),
    /// But since sending is usually fast (milliseconds), this does not cause visible UI stuttering.
    /// </summary>
    private void WaitForLeasesReleased(INotifier[] notifiers)
    {
        lock (_sync)
        {
            while (notifiers.Any(n => _leases.ContainsKey(n)))
            {
                Monitor.Wait(_sync);
            }
        }
    }

    private sealed class Lease(NotifierManager owner, INotifier notifier)
    {
        public INotifier Notifier { get; } = notifier;
        public NotifierManager Owner { get; } = owner;
    }
}
