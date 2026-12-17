using Serilog.Events;
using System;
using System.Text.Json.Serialization;

namespace BetterGenshinImpact.Service.ExternalAccess.Logging;

/// <summary>
/// A structured log event transmitted externally via WebSocket.
/// </summary>
public sealed class ExternalLogEvent
{
    /// <summary>
    /// Message type.
    /// </summary>
    public string Type { get; init; } = "log";

    /// <summary>
    /// Monotonically increasing log sequence number within the process.
    /// </summary>
    public required long Sequence { get; init; }

    /// <summary>
    /// The UTC time when the log was generated.
    /// </summary>
    public required DateTimeOffset TimestampUtc { get; init; }

    /// <summary>
    /// Log level name.
    /// </summary>
    public required string Level { get; init; }

    /// <summary>
    /// Log source context.
    /// </summary>
    public string? Source { get; init; }

    /// <summary>
    /// Rendered log text.
    /// </summary>
    public required string Message { get; init; }

    /// <summary>
    /// Exception details; empty if there are no exceptions.
    /// </summary>
    public string? Exception { get; init; }

    /// <summary>
    /// The ID of the BetterGI instance that generated this log.
    /// </summary>
    public required string Instance { get; init; }

    /// <summary>
    /// Serilog logging level for server-side filtering, without writing external JSON.
    /// </summary>
    [JsonIgnore]
    public required LogEventLevel LevelValue { get; init; }
}
