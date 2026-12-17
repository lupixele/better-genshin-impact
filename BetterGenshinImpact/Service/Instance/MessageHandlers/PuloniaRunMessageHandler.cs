using System;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Pulonia.Remote;

namespace BetterGenshinImpact.Service.Instance.MessageHandlers;

/// <summary>
/// pulonia.run.* request processing: the sub-instance accepts the entire delivery and stop of the main instance, and the main instance receives the running status report of the sub-instance.
/// Direction rules: submit and cancel only accept requests from the main instance, and changed only accept reports from registered sub-instances; they cannot be sent between sub-instances or from sub-instances to the main instance.
/// submit only responds after the child instance fixes the snapshot and joins the queue. The reason for the preparation failure is returned with the failure response; cancel only issues cancellation and does not wait for the end of the run; changed only updates the display of the main instance.
/// The processing method directly receives the remote endpoint of the connection registration, which facilitates testing of direction verification without establishing a named pipe.
/// </summary>
internal sealed class PuloniaRunMessageHandler
{
    /// <summary>Current instance identity. </summary>
    private readonly InstanceContext _context;

    /// <summary>The delivered host on the sub-instance side is obtained from the container when used for the first time. </summary>
    private readonly Func<PuloniaRunDispatchHost> _host;

    /// <summary>The client delivered on the main instance side is obtained from the container only when used for the first time. </summary>
    private readonly Func<PuloniaRunDispatcher> _dispatcher;

    /// <summary>
    /// Create a processor.
    /// </summary>
    /// <param name="context">Current instance identity</param>
    /// <param name="host">The delivery host on the sub-instance side </param>
    /// <param name="dispatcher">The client delivered to the master instance</param>
    internal PuloniaRunMessageHandler(InstanceContext context, Func<PuloniaRunDispatchHost> host,
        Func<PuloniaRunDispatcher> dispatcher)
    {
        _context = context;
        _host = host;
        _dispatcher = dispatcher;
    }

    /// <summary>
    /// Sub-instance: Accept the delivery after verifying that it comes from the main instance, and reply with the running ID when the queue is successfully added.
    /// </summary>
    /// <param name="remote">Connect to the registered remote endpoint; empty if not yet registered </param>
    /// <param name="request">Request envelope</param>
    /// <param name="ct">Connection Lifecycle Token</param>
    /// <returns>Response with run ID</returns>
    internal async Task<InstanceIpcEnvelope> HandleSubmitAsync(InstanceEndpoint? remote, InstanceIpcEnvelope request,
        CancellationToken ct)
    {
        RequireCommandFromRoot(remote);
        var submit = request.Data?.ToObject<PuloniaRunSubmitRequest>(InstanceIpcProtocol.Serializer)
                     ?? throw new ArgumentException("The request issued by Pulonia is missing data.");
        var response = await _host().SubmitAsync(submit, ct).ConfigureAwait(false);
        return InstanceIpcEnvelope.Response(request, response);
    }

    /// <summary>
    /// Sub-instance: After verifying that it comes from the main instance, it stops running the one issued by the main instance; it only responds by issuing a cancellation.
    /// </summary>
    /// <param name="remote">Connect to the registered remote endpoint; empty if not yet registered </param>
    /// <param name="request">Request envelope</param>
    /// <param name="ct">Connection Lifecycle Token</param>
    /// <returns>Empty response</returns>
    internal async Task<InstanceIpcEnvelope> HandleCancelAsync(InstanceEndpoint? remote, InstanceIpcEnvelope request,
        CancellationToken ct)
    {
        RequireCommandFromRoot(remote);
        var cancel = request.Data?.ToObject<PuloniaRunCancelRequest>(InstanceIpcProtocol.Serializer)
                     ?? throw new ArgumentException("Pulonia stopped requesting missing data.");
        await _host().CancelAsync(cancel, ct).ConfigureAwait(false);
        return InstanceIpcEnvelope.Response(request);
    }

    /// <summary>
    /// Main instance: records the delivery running status reported by registered sub-instances.
    /// </summary>
    /// <param name="remote">Connect to the registered remote endpoint; empty if not yet registered </param>
    /// <param name="request">Request envelope</param>
    /// <returns>Empty response</returns>
    internal InstanceIpcEnvelope HandleChanged(InstanceEndpoint? remote, InstanceIpcEnvelope request)
    {
        var source = RequireReportFromChild(remote);
        var report = request.Data?.ToObject<PuloniaRunChangedReport>(InstanceIpcProtocol.Serializer)
                     ?? throw new ArgumentException("Pulonia running status report is missing data.");
        _dispatcher().ReceiveChanged(source, report);
        return InstanceIpcEnvelope.Response(request);
    }

    /// <summary>
    /// Delivery and stop can only be sent from the main instance to sub-instances.
    /// </summary>
    /// <param name="remote">Connect to registered remote endpoint </param>
    /// <exception cref="InvalidOperationException">This instance is the main instance, or the request does not come from the main instance </exception>
    private void RequireCommandFromRoot(InstanceEndpoint? remote)
    {
        if (_context.InstanceType == BetterGiInstanceType.Primary
            || remote?.InstanceType != BetterGiInstanceType.Primary)
            throw new InvalidOperationException("Only the master instance can deliver or stop Pulonia from running on sub-instances.");
    }

    /// <summary>
    /// Running status reports can only be sent to the main instance from registered sub-instances.
    /// </summary>
    /// <param name="remote">Connect to registered remote endpoint </param>
    /// <returns>Send the reported sub-instance endpoint </returns>
    /// <exception cref="InvalidOperationException">This instance is not the main instance, or the connection has not been registered yet and is from the main instance </exception>
    private InstanceEndpoint RequireReportFromChild(InstanceEndpoint? remote)
    {
        if (_context.InstanceType != BetterGiInstanceType.Primary)
            throw new InvalidOperationException("Only the master instance can receive Pulonia running status reports.");
        if (remote is null)
            throw new InvalidOperationException("The current pipeline connection has not been registered yet.");
        if (remote.InstanceType == BetterGiInstanceType.Primary)
            throw new InvalidOperationException("Pulonia running status reporting can only come from child instances.");
        return remote;
    }
}
