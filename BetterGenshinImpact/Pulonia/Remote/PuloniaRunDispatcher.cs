using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.Service.Instance;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace BetterGenshinImpact.Pulonia.Remote;

/// <summary>
/// One-step delivery of the client and tracker on the main instance side: through <c>pulonia.run.submit</c>, <c>pulonia.run.cancel</c> to the sub-instance and stop running.
/// And track the run issued by this process in memory (execution instance, plan, status, message, whether the connection is disconnected), and update when receiving <c>pulonia.run.changed</c>.
/// When the sub-instance is disconnected, the unfinished run is marked as "connection disconnected, status unknown"; after the sub-instance is reconnected, the reissued status is restored.
/// The running status and history are saved by the sub-instance that executes it, and are not deleted here; after the main instance is restarted, the status that is reissued when the sub-instance is reconnected is used to re-learn the unfinished operation.
/// </summary>
public sealed class PuloniaRunDispatcher
{
    /// <summary>
    /// Delayed communication channel: Multi-instance services prepare handlers for incoming requests when they are constructed and cannot be reverse-injected here.
    /// </summary>
    private readonly Func<IPuloniaRunTransport> _transportFactory;

    /// <summary>Protect the first acquisition of the channel and event subscription. </summary>
    private readonly object _transportLock = new();

    /// <summary>Acquired communication channel. </summary>
    private IPuloniaRunTransport? _transport;

    /// <summary>Protection <see cref="_runs"/>; The record is immutable and will be replaced as a whole when the status changes. </summary>
    private readonly object _gate = new();

    /// <summary>The issued run in tracking, the key is the run ID. </summary>
    private readonly Dictionary<string, PuloniaDispatchedRun> _runs = new(StringComparer.Ordinal);

    /// <summary>Clock, used for the submission time before the sub-instance is reported. </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>Log. </summary>
    private readonly ILogger<PuloniaRunDispatcher> _logger;

    /// <summary>
    /// Triggered when any issued running status, message or connection status changes. It may be triggered in the pipeline background thread, and the interface subscriber needs to switch back to the UI thread.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Create a delivery client; do not obtain the communication channel during construction.
    /// </summary>
    /// <param name="transportFactory">The factory that obtained the communication channel when using it for the first time</param>
    /// <param name="timeProvider">clock; when empty, use system clock </param>
    /// <param name="logger">Log; no record if empty </param>
    public PuloniaRunDispatcher(Func<IPuloniaRunTransport> transportFactory, TimeProvider? timeProvider = null,
        ILogger<PuloniaRunDispatcher>? logger = null)
    {
        _transportFactory = transportFactory;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _logger = logger ?? NullLogger<PuloniaRunDispatcher>.Instance;
    }

    /// <summary>
    /// Obtain the communication channel and subscribe to child instance disconnect notifications when first acquired.
    /// </summary>
    private IPuloniaRunTransport Transport
    {
        get
        {
            lock (_transportLock)
            {
                if (_transport is null)
                {
                    _transport = _transportFactory();
                    _transport.ChildInstanceDisconnected += OnChildInstanceDisconnected;
                }
                return _transport;
            }
        }
    }

    /// <summary>
    /// The display name of the instance endpoint: master instance, desktop clone, or "Yun Yuanshen · Instance Name".
    /// </summary>
    /// <param name="endpoint">Instance endpoint</param>
    /// <returns>Interface display name</returns>
    public static string Describe(InstanceEndpoint endpoint) => endpoint.InstanceType switch
    {
        BetterGiInstanceType.Primary => "master instance",
        BetterGiInstanceType.ChildSession => "Virtual Desktop",
        BetterGiInstanceType.WebView when !string.IsNullOrWhiteSpace(endpoint.InstanceName) => "Yunyuanshen ·" + endpoint.InstanceName,
        BetterGiInstanceType.WebView => $"Yunyuanshen (process {endpoint.ProcessId})",
        _ => $"Child instance (process {endpoint.ProcessId})"
    };

    /// <summary>
    /// The instance key corresponding to the instance endpoint; null when the Yuanyuanshen instance name is invalid.
    /// </summary>
    /// <param name="endpoint">Instance endpoint</param>
    /// <returns>Instance key or null</returns>
    public static string? TryGetInstanceKey(InstanceEndpoint endpoint)
    {
        try
        {
            return PuloniaInstanceKeyProvider.GetInstanceKey(endpoint.InstanceType, endpoint.InstanceName);
        }
        catch (Exception ex) when (ex is PuloniaTaskValidationException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>
    /// Deliver a run in its entirety to a child instance: the child instance reads the shared plan, checks the revision number, pins the snapshot, and returns the run ID after placing it in its own queue.
    /// Subsequent statuses are reported by the sub-instance and only displayed by the main instance.
    /// </summary>
    /// <param name="target">Online sub-instance</param>
    /// <param name="planId">Saved Plan ID</param>
    /// <param name="planRevision">The saved plan revision number</param>
    /// <param name="targetTaskId">Execution scope; empty means the entire plan </param>
    /// <param name="ct">Cancel token</param>
    /// Run ID </returns> generated by <returns> sub-instance
    /// <exception cref="InvalidOperationException">The child instance is not online or rejected (the plan has changed, the plan is invalid, etc., the reason is in the message) </exception>
    public async Task<string> SubmitAsync(InstanceEndpoint target, string planId, long planRevision,
        string? targetTaskId = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.InstanceType == BetterGiInstanceType.Primary)
            throw new ArgumentException("One-step delivery can only be sent to sub-instances.", nameof(target));
        var instance = TryGetInstanceKey(target) ?? throw new InvalidOperationException("Unable to identify execution instance.");

        // 1. The child instance verifies the revision number and merges it into the queue before responding; the reason for the failure of preparation is returned with the failure response.
        var response = await Transport.SubmitRunAsync(target, new PuloniaRunSubmitRequest
        {
            PlanId = planId,
            PlanRevision = planRevision,
            TargetTaskId = targetTaskId
        }, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(response.RunId))
            throw new InvalidOperationException("The child instance did not return a run ID.");

        // 2. Start tracking; the status report of the sub-instance may arrive before this response. If there is a record, keep it.
        lock (_gate)
        {
            _runs.TryAdd(response.RunId, new PuloniaDispatchedRun
            {
                RunId = response.RunId,
                PlanId = planId,
                Endpoint = target,
                Instance = instance,
                InstanceName = Describe(target),
                Status = PuloniaTaskRunStatus.Queued,
                Message = "It has been issued and is waiting for execution by the sub-instance.",
                SubmittedAt = _timeProvider.GetUtcNow()
            });
        }
        _logger.LogInformation("Pulonia plan {PlanId} has been distributed to {Instance} and run {RunId}", planId, Describe(target), response.RunId);
        RaiseChanged();
        return response.RunId;
    }

    /// <summary>
    /// Request the sub-instance to stop a run issued by this instance; the sub-instance only issues cancellation and immediate response, and the final status is reported subsequently.
    /// Return directly when the run has ended.
    /// </summary>
    /// <param name="runId">Run ID</param>
    /// <param name="ct">Cancel token</param>
    /// <exception cref="KeyNotFoundException"> is not a run issued (or learned) by this instance </exception>
    /// <exception cref="InvalidOperationException">The connection was disconnected, or the child instance refused </exception>
    public async Task CancelAsync(string runId, CancellationToken ct = default)
    {
        PuloniaDispatchedRun? run;
        lock (_gate)
            _runs.TryGetValue(runId, out run);
        if (run is null)
            throw new KeyNotFoundException($"Run {runId} is not a run issued by this instance.");
        if (!run.IsActive)
            return;
        if (run.IsDisconnected)
            throw new InvalidOperationException($"The connection with '{run.InstanceName}' has been disconnected and cannot be stopped remotely. Please stop it on the interface of this instance.");

        await Transport.CancelRunAsync(run.Endpoint, new PuloniaRunCancelRequest { RunId = runId }, ct).ConfigureAwait(false);
        // "Stop requested" is displayed first; the end report of the sub-instance may have arrived first, and the reported status is retained at this time.
        lock (_gate)
        {
            if (_runs.TryGetValue(runId, out var current) && current.Status is PuloniaTaskRunStatus.Queued or PuloniaTaskRunStatus.Running)
                _runs[runId] = current with
                {
                    Status = PuloniaTaskRunStatus.Cancelling,
                    Message = "Stop requested, waiting for the child instance to finish running."
                };
        }
        RaiseChanged();
    }

    /// <summary>
    /// Lists the release runs in the trace in reverse order of submission time.
    /// </summary>
    /// <returns>Snapshot of running status</returns>
    public IReadOnlyList<PuloniaDispatchedRun> ListRuns()
    {
        lock (_gate)
            return _runs.Values.OrderByDescending(run => run.SubmittedAt).ToArray();
    }

    /// <summary>
    /// Called when the instance communication layer receives <c>pulonia.run.changed</c> from the child instance: update the status and clear "Connection Disconnected".
    /// After the main instance is restarted, the runs that are reissued by the sub-instance will also be tracked; reports from other instances with the same run ID will be ignored.
    /// </summary>
    /// <param name="source">Send the reported sub-instance endpoint </param>
    /// <param name="report">Running status</param>
    /// <exception cref="ArgumentException">Report missing run ID or plan ID</exception>
    public void ReceiveChanged(InstanceEndpoint source, PuloniaRunChangedReport report)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(report);
        if (string.IsNullOrWhiteSpace(report.RunId) || string.IsNullOrWhiteSpace(report.PlanId))
            throw new ArgumentException("Pulonia run status report is missing run ID or plan ID.");
        var instance = TryGetInstanceKey(source);
        if (instance is null)
            return;
        // Make sure you have subscribed to the disconnection notification: after the main instance is restarted, it may receive the reissue before it has been issued.
        _ = Transport;

        lock (_gate)
        {
            _runs.TryGetValue(report.RunId, out var existing);
            // The run ID only belongs to the instance that executes it; reports with the same name from other instances cannot be this run
            if (existing is not null && existing.Instance != instance)
                return;
            _runs[report.RunId] = new PuloniaDispatchedRun
            {
                RunId = report.RunId,
                PlanId = report.PlanId,
                PlanName = report.PlanName,
                Endpoint = source,
                Instance = instance,
                InstanceName = Describe(source),
                Status = report.Status,
                Message = report.Message,
                SubmittedAt = report.SubmittedAt,
                StartedAt = report.StartedAt,
                FinishedAt = report.FinishedAt,
                IsDisconnected = false
            };
        }
        RaiseChanged();
    }

    /// <summary>
    /// The sub-instance is disconnected: the unfinished run on it is changed to "Connection disconnected, status unknown"; the run itself is not affected and continues on the sub-instance.
    /// </summary>
    /// <param name="endpoint">Disconnected child instance endpoint </param>
    private void OnChildInstanceDisconnected(InstanceEndpoint endpoint)
    {
        var changed = false;
        lock (_gate)
        {
            foreach (var run in _runs.Values.ToArray())
            {
                if (run.IsDisconnected || !run.IsActive || run.Endpoint.ProcessId != endpoint.ProcessId
                    || run.Endpoint.InstanceType != endpoint.InstanceType)
                    continue;
                _runs[run.RunId] = run with { IsDisconnected = true };
                changed = true;
            }
        }
        if (changed)
            RaiseChanged();
    }

    /// <summary>
    /// Notify subscribers; subscriber exceptions do not affect instance communication and tracking.
    /// </summary>
    private void RaiseChanged()
    {
        try
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Notify Pulonia of failure to deliver running changes");
        }
    }
}
