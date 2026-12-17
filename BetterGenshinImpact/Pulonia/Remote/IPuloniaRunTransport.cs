using System;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Service.Instance;

namespace BetterGenshinImpact.Pulonia.Remote;

/// <summary>
/// The instance communication channel delivered in one step (<c>pulonia.run.*</c>) is implemented by the multi-instance service. The Pulonia layer only relies on this interface.
/// The main instance uses <see cref="SubmitRunAsync"/>, <see cref="CancelRunAsync"/> and <see cref="ChildInstanceDisconnected"/>;
/// Subinstances use <see cref="ReportRunChangedAsync"/> and <see cref="RootConnected"/>. Events may be triggered on the pipeline background thread, and subscribers cannot block.
/// </summary>
public interface IPuloniaRunTransport
{
    /// <summary>
    /// Main instance: When a sub-instance is disconnected, the parameter is the endpoint when it registered.
    /// </summary>
    event Action<InstanceEndpoint>? ChildInstanceDisconnected;

    /// <summary>
    /// Subinstance: The connection registration with the main instance is successful (triggered after the first connection and every reconnection).
    /// </summary>
    event Action? RootConnected;

    /// <summary>
    /// Main instance: Requests the sub-instance to accept one delivery; the sub-instance verifies the revision number and joins it in the queue and returns the running ID.
    /// </summary>
    /// <param name="target">Online sub-instance</param>
    /// <param name="request">Distribute content</param>
    /// <param name="ct">Cancel token</param>
    /// Response of <returns>child instance</returns>
    /// <exception cref="InvalidOperationException">Currently it is not the main instance, the sub-instance is not online or the sub-instance is rejected (the reason is in the message) </exception>
    Task<PuloniaRunSubmitResponse> SubmitRunAsync(InstanceEndpoint target, PuloniaRunSubmitRequest request, CancellationToken ct);

    /// <summary>
    /// Main instance: Request the sub-instance to stop a run issued by the main instance; the sub-instance responds immediately after issuing the cancellation.
    /// </summary>
    /// <param name="target">Online sub-instance</param>
    /// <param name="request">The operation to be stopped</param>
    /// <param name="ct">Cancel token</param>
    /// <exception cref="InvalidOperationException">The current instance is not the main instance, the sub-instance is not online, or the sub-instance is rejected</exception>
    Task CancelRunAsync(InstanceEndpoint target, PuloniaRunCancelRequest request, CancellationToken ct);

    /// <summary>
    /// Sub-instance: reports the latest running status issued by a main instance to the main instance.
    /// </summary>
    /// <param name="report">Running status</param>
    /// <param name="ct">Cancel token</param>
    /// <exception cref="InvalidOperationException">The master instance has not been connected or the master instance refused </exception>
    Task ReportRunChangedAsync(PuloniaRunChangedReport report, CancellationToken ct);
}
