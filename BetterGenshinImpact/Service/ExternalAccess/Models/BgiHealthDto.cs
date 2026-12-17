using System;

namespace BetterGenshinImpact.Service.ExternalAccess.Models;

/// <summary>
/// BetterGI external access service health status.
/// </summary>
public sealed class BgiHealthDto
{
    /// <summary>
    /// Service health status.
    /// </summary>
    public required string Status { get; init; }

    /// <summary>
    /// The current BetterGI instance role.
    /// </summary>
    public required string InstanceRole { get; init; }

    /// <summary>
    /// Current process ID.
    /// </summary>
    public required int ProcessId { get; init; }

    /// <summary>
    /// The UTC startup time of the current instance.
    /// </summary>
    public required DateTimeOffset StartedAtUtc { get; init; }

    /// <summary>
    /// The number of seconds the current instance has been running.
    /// </summary>
    public required long UptimeSeconds { get; init; }
}
