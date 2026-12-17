namespace BetterGenshinImpact.Service.ExternalAccess.Logging;

/// <summary>
/// Number of logs that notify a WebSocket client that its consumption was too slow and was discarded.
/// </summary>
public sealed class ExternalLogDroppedDto
{
    /// <summary>
    /// Message type.
    /// </summary>
    public string Type { get; init; } = "dropped";

    /// <summary>
    /// The number of logs discarded since the last notification.
    /// </summary>
    public required long Count { get; init; }
}
