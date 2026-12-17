using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace BetterGenshinImpact.Pulonia.Remote;

/// <summary>
/// One-step delivery to the host on the sub-instance side: accept <c>pulonia.run.submit</c> and <c>pulonia.run.cancel</c> from the main instance,
/// And distribute the main instance to the running status of this instance and try its best to report the main instance (<c>pulonia.run.changed</c>), which is only used for main instance display.
/// Failure to report does not affect the run; disconnection or crash of the primary instance does not cancel the accepted run. After reconnecting to the main instance, reissue all unfinished delivery runs.
/// As well as the delivery run in this process where the latest report was not delivered (for example, the run that ended during the disconnection period). Not enabled on the master instance.
/// </summary>
public sealed class PuloniaRunDispatchHost : IHostedService
{
    /// <summary>The Pulonia coordinator for this instance. </summary>
    private readonly IPuloniaTaskService _service;

    /// <summary>Delayed communication channel acquisition. </summary>
    private readonly Func<IPuloniaRunTransport> _transportFactory;

    /// <summary>The instance key of this instance; only the execution instance of this instance is reported. </summary>
    private readonly string _instanceKey;

    /// <summary>Log. </summary>
    private readonly ILogger<PuloniaRunDispatchHost> _logger;

    /// <summary>Protect the pending collection, undelivered collection and sending loop status. </summary>
    private readonly object _gate = new();

    /// <summary>The running ID waiting for the report; multiple changes in the same run are merged into one, and the latest status is read when sending. </summary>
    private readonly HashSet<string> _pending = new(StringComparer.Ordinal);

    /// <summary>The last reported running ID was not delivered and will be reissued after reconnecting to the main instance. </summary>
    private readonly HashSet<string> _undelivered = new(StringComparer.Ordinal);

    /// <summary> Whether the sending loop is running; there is only one loop at the same time, sent in order. </summary>
    private bool _pumping;

    /// <summary>
    /// Whether reissue is needed: This bit is set after the root connection is registered, and the sending cycle calculates the reissue set in the next round. Put it in the loop to calculate,
    /// The reports that failed just before the connection was restored have been recorded in the undelivered collection and will not be missed.
    /// </summary>
    private bool _resendRequested;

    /// <summary>Subscribed communication channel; empty if not started or stopped. </summary>
    private IPuloniaRunTransport? _transport;

    /// <summary>
    /// Create the host; do not subscribe to events when constructing, and start reporting from <see cref="Start"/>.
    /// </summary>
    /// <param name="service">Pulonia Coordinator </param> for this instance
    /// <param name="instanceKeyProvider">The instance key of this instance</param>
    /// <param name="transportFactory">The factory that obtained the communication channel when using it for the first time</param>
    /// <param name="logger">Log; no record if empty </param>
    public PuloniaRunDispatchHost(IPuloniaTaskService service, IPuloniaInstanceKeyProvider instanceKeyProvider,
        Func<IPuloniaRunTransport> transportFactory, ILogger<PuloniaRunDispatchHost>? logger = null)
    {
        _service = service;
        _instanceKey = instanceKeyProvider.CurrentInstanceKey;
        _transportFactory = transportFactory;
        _logger = logger ?? NullLogger<PuloniaRunDispatchHost>.Instance;
    }

    /// <summary>Whether to accept the delivery: only the sub-instance accepts it, the main instance does not accept it and does not report it. </summary>
    private bool IsEnabled => _instanceKey != PuloniaInstanceKey.Primary;

    /// <summary>
    /// Start reporting: Subscribe to the running changes of this instance and register the root connection, and immediately schedule a reissue (the delivery operation will be restored from the running state after restarting,
    /// The main instance may have been connected before the subscription; if the reissue fails when it is not connected, it will be recorded as undelivered and will be reissued after the connection is registered).
    /// Repeated calls have no effect; nothing is done on the master instance.
    /// </summary>
    public void Start()
    {
        if (!IsEnabled)
            return;
        lock (_gate)
        {
            if (_transport is not null)
                return;
            _transport = _transportFactory();
        }
        _service.RunChanged += OnRunChanged;
        _transport.RootConnected += OnRootConnected;
        OnRootConnected();
    }

    /// <summary>
    /// Stops reporting and unsubscribes from events; accepted runs are not affected.
    /// </summary>
    public void Stop()
    {
        IPuloniaRunTransport? transport;
        lock (_gate)
        {
            transport = _transport;
            _transport = null;
        }
        if (transport is null)
            return;
        _service.RunChanged -= OnRunChanged;
        transport.RootConnected -= OnRootConnected;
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

    /// <summary>
    /// Accept one delivery from the master instance: read the shared plan, fix the snapshot when the revision number is consistent, put it into the queue of this instance, and return the running ID.
    /// Reasons for preparation failure, such as the plan has changed or the plan is invalid, are converted into errors that can be reported to the master instance.
    /// </summary>
    /// <param name="request">Distribute content</param>
    /// <param name="ct">Cancel token (cancel when connection is closed) </param>
    /// <returns>New run ID</returns>
    /// <exception cref="InvalidOperationException">This instance is the master instance, or the preparation failed (the reason is in the message) </exception>
    public async Task<PuloniaRunSubmitResponse> SubmitAsync(PuloniaRunSubmitRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!IsEnabled)
            throw new InvalidOperationException("The master instance does not accept one-step delivery.");
        try
        {
            var runId = await _service.EnqueueDispatchedAsync(request.PlanId, request.PlanRevision, request.TargetTaskId, ct)
                .ConfigureAwait(false);
            _logger.LogInformation("Pulonia run {RunId} delivered by the master instance has been accepted (plan {PlanId})", runId, request.PlanId);
            return new PuloniaRunSubmitResponse { RunId = runId };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Write this instance log; only send the reason text back to the main instance
            _logger.LogWarning(ex, "Failed to accept the Pulonia plan delivered by the master instance {PlanId}", request.PlanId);
            throw new InvalidOperationException(ex.Message);
        }
    }

    /// <summary>
    /// Stop a run at the request of the master instance: only the runs issued by the master instance are allowed to be stopped; only cancellation is issued, without waiting for the end of the run.
    /// Return directly when the run has ended.
    /// </summary>
    /// <param name="request">The operation to be stopped</param>
    /// <param name="ct">Cancel token</param>
    /// <exception cref="InvalidOperationException">The run does not exist, it is not a run issued by the main instance, or this instance is the main instance </exception>
    public async Task CancelAsync(PuloniaRunCancelRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!IsEnabled)
            throw new InvalidOperationException("The master instance does not accept remote stops.");
        // 1. You can only stop the running of the main instance distributed to this instance.
        PuloniaTaskRunView run;
        try
        {
            run = await _service.GetRunAsync(request.RunId, ct).ConfigureAwait(false);
        }
        catch (KeyNotFoundException)
        {
            throw new InvalidOperationException($"Run {request.RunId} does not exist.");
        }
        if (!run.IsDispatched || run.Instance != _instanceKey)
            throw new InvalidOperationException("You can only stop the runs issued by the main instance. Please stop the runs submitted by this instance on the interface of this instance.");
        // 2. Only cancel is issued; the final status after the executor exits is sent to the main instance through status reporting.
        try
        {
            await _service.RequestCancelAsync(request.RunId, ct).ConfigureAwait(false);
        }
        catch (KeyNotFoundException)
        {
            throw new InvalidOperationException($"Run {request.RunId} does not exist.");
        }
        _logger.LogInformation("Master instance requested to stop Pulonia running {RunId}", request.RunId);
    }

    /// <summary>Running status change: Arrange a report. Whether it is a distributed operation will be judged when sending. </summary>
    private void OnRunChanged(object? sender, PuloniaTaskRunChangedEventArgs e) => Schedule([e.RunId]);

    /// <summary>Root connection registration is successful: the request is to send a loop reissue that has not yet ended and has not been delivered. </summary>
    private void OnRootConnected()
    {
        lock (_gate)
        {
            if (_transport is null)
                return;
            _resendRequested = true;
            if (_pumping)
                return;
            _pumping = true;
        }
        _ = Task.Run(PumpAsync);
    }

    /// <summary>
    /// Runs that need to be reissued: runs issued by all master instances of this instance, runs that have not yet ended, and runs where the latest report has not been delivered.
    /// </summary>
    /// <returns>Run ID; empty when reading of running status fails (such as initialization failure) </returns>
    private async Task<IReadOnlyList<string>> ListResendRunIdsAsync()
    {
        try
        {
            var runs = await _service.ListRunsAsync().ConfigureAwait(false);
            string[] undelivered;
            lock (_gate)
                undelivered = _undelivered.ToArray();
            return runs.Where(run => run.IsDispatched && run.Instance == _instanceKey
                                     && (PuloniaTaskRunClassifier.IsActive(run.Status) || undelivered.Contains(run.RunId)))
                .Select(run => run.RunId).ToArray();
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to read the Pulonia delivery that needs to be reissued.");
            return [];
        }
    }

    /// <summary>
    /// Add the run to the to-be-sent collection; start one if there is no sending loop.
    /// </summary>
    /// <param name="runIds">The run ID to be reported</param>
    private void Schedule(IEnumerable<string> runIds)
    {
        lock (_gate)
        {
            if (_transport is null)
                return;
            foreach (var runId in runIds)
                _pending.Add(runId);
            if (_pumping || _pending.Count == 0)
                return;
            _pumping = true;
        }
        _ = Task.Run(PumpAsync);
    }

    /// <summary>
    /// The only sending loop: read the latest status one by one and send until there are no running and reissue requests to be sent; send in order, the status received by the main instance will not go backwards.
    /// </summary>
    private async Task PumpAsync()
    {
        while (true)
        {
            string[] batch;
            bool resend;
            IPuloniaRunTransport? transport;
            lock (_gate)
            {
                transport = _transport;
                resend = _resendRequested;
                _resendRequested = false;
                if (transport is null || (!resend && _pending.Count == 0))
                {
                    _pending.Clear();
                    _pumping = false;
                    return;
                }
                batch = _pending.ToArray();
                _pending.Clear();
            }
            // The reissue set is calculated within the loop: previously failed returns have been credited to the undelivered set
            if (resend)
                batch = batch.Union(await ListResendRunIdsAsync().ConfigureAwait(false), StringComparer.Ordinal).ToArray();
            foreach (var runId in batch)
                await ReportAsync(transport, runId).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Reports the latest status of a run; only reports the runs delivered by the master instance to this instance. If it fails, it will be recorded as undelivered and will be reissued after reconnection.
    /// </summary>
    /// <param name="transport">Communication Channel</param>
    /// <param name="runId">Run ID</param>
    private async Task ReportAsync(IPuloniaRunTransport transport, string runId)
    {
        PuloniaTaskRunView run;
        try
        {
            run = await _service.GetRunAsync(runId).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // Run no longer exists or status read failed: nothing to report
            _logger.LogDebug(ex, "Reading Pulonia run {RunId} failed, skipped reporting", runId);
            return;
        }
        // The runs submitted by this instance from the interface, timing or command line do not go through instance communication and will not be reported.
        if (!run.IsDispatched || run.Instance != _instanceKey)
            return;
        try
        {
            await transport.ReportRunChangedAsync(PuloniaRunChangedReport.FromView(run), CancellationToken.None)
                .ConfigureAwait(false);
            lock (_gate)
                _undelivered.Remove(runId);
        }
        catch (Exception ex)
        {
            // Best-effort response: No connection, timeout, or master instance rejection will not affect the operation.
            lock (_gate)
                _undelivered.Add(runId);
            _logger.LogDebug(ex, "Report Pulonia failure to run {RunId} to the main instance. Reissue after reconnecting.", runId);
        }
    }
}
