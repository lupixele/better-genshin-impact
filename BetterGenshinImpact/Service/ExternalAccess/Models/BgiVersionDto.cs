namespace BetterGenshinImpact.Service.ExternalAccess.Models;

/// <summary>
/// BetterGI product and external access protocol version information.
/// </summary>
public sealed class BgiVersionDto
{
    /// <summary>
    /// product name.
    /// </summary>
    public required string Product { get; init; }

    /// <summary>
    /// BetterGI app version.
    /// </summary>
    public required string Version { get; init; }

    /// <summary>
    /// External access API version.
    /// </summary>
    public required string ApiVersion { get; init; }
}
