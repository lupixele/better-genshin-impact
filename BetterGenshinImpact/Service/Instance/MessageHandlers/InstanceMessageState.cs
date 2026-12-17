using System;
using System.Collections.Concurrent;

namespace BetterGenshinImpact.Service.Instance.MessageHandlers;

/// <summary>
/// Saves the connection state of the instance message handler used with <see cref="InstanceService"/>.
/// Defining these collections centrally prevents the processor from directly relying on the entire service class.
/// </summary>
internal sealed class InstanceMessageState
{
    internal object RegistrationLock { get; } = new();

    internal ConcurrentDictionary<int, RegisteredInstanceConnection> BetterGiConnectionsBySession { get; } =
        new();

    internal ConcurrentDictionary<int, RegisteredInstanceConnection> WebViewConnectionsByProcessId { get; } =
        new();
}

/// <summary>
/// A description of the registered child instance and its IPC connection.
/// </summary>
internal sealed record RegisteredInstanceConnection(
    InstanceEndpoint Endpoint,
    InstanceConnection Connection);

// In v1, the master instance will create a startup record of "waiting for the child instance to complete registration".
// v2 no longer pre-creates startup records; connection relationships are determined by the root pipe, purpose, and actual Windows Session.
