using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Pulonia.Models;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// Online mark of this instance (Coordinated Design 4.6): Open <c>instances/&lt;Directory name&gt;/online.lock</c> when the host starts and keep it until the program exits.
/// Other instances use this to determine whether this instance is online (check before switching, check before submission). Both the main instance and the sub-instance are enabled; the process exits and is released by the system.
/// </summary>
public sealed class PuloniaInstancePresence : IHostedService, IDisposable
{
    /// <summary>Pulonia storage, providing online markup files. </summary>
    private readonly PuloniaTaskStore _store;

    /// <summary>The instance key of this instance. </summary>
    private readonly string _instanceKey;

    /// <summary>Log. </summary>
    private readonly ILogger<PuloniaInstancePresence> _logger;

    /// <summary>Protect the acquisition and release of online tag handles. </summary>
    private readonly object _gate = new();

    /// <summary>Online flag being held; empty when not started, failed to obtain, or stopped. </summary>
    private IDisposable? _presence;

    /// <summary>
    /// Creates an online markup; no file is opened during construction.
    /// </summary>
    /// <param name="store">Pulonia Storage</param>
    /// <param name="instanceKeyProvider">The instance key of this instance</param>
    /// <param name="logger">Log; no record if empty </param>
    public PuloniaInstancePresence(PuloniaTaskStore store, IPuloniaInstanceKeyProvider instanceKeyProvider,
        ILogger<PuloniaInstancePresence>? logger = null)
    {
        _store = store;
        _instanceKey = instanceKeyProvider.CurrentInstanceKey;
        _logger = logger ?? NullLogger<PuloniaInstancePresence>.Instance;
    }

    /// <summary>
    /// Turn on online flags; only log if the same instance key is already held by another process (should not happen, instance keys are unique under the same Windows user) or if the file cannot be written,
    /// This instance is running as usual, but other instances cannot see it online.
    /// </summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_presence is not null)
                return;
            try
            {
                _presence = _store.TryAcquireInstancePresence(new PuloniaLockOwner
                {
                    InstanceKey = _instanceKey, ProcessId = Environment.ProcessId, StartedAt = DateTimeOffset.UtcNow
                });
                if (_presence is null)
                    _logger.LogWarning("The Pulonia online flag is already held by another process (instance {InstanceKey}), and the online judgment of other instances may be inaccurate.", _instanceKey);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PuloniaTaskValidationException)
            {
                _logger.LogWarning(ex, "Unable to create Pulonia online tag (instance {InstanceKey}), other instances will regard this instance as offline", _instanceKey);
            }
        }
    }

    /// <summary>Release online mark. </summary>
    public void Stop()
    {
        lock (_gate)
        {
            _presence?.Dispose();
            _presence = null;
        }
    }

    /// <inheritdoc />
    Task IHostedService.StartAsync(CancellationToken cancellationToken)
    {
        Start();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    Task IHostedService.StopAsync(CancellationToken cancellationToken)
    {
        Stop();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public void Dispose() => Stop();
}
