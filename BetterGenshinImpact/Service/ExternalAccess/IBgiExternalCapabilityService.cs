using BetterGenshinImpact.Service.ExternalAccess.Models;
using System.Threading;
using System.Threading.Tasks;

namespace BetterGenshinImpact.Service.ExternalAccess;

/// <summary>
/// BetterGI external access capabilities independent of HTTP, MCP and other transport protocols.
/// </summary>
public interface IBgiExternalCapabilityService
{
    /// <summary>
    /// Get the health status of the current BetterGI master instance.
    /// </summary>
    /// <param name="cancellationToken">The token to cancel the operation. </param>
    /// <returns>Health status. </returns>
    Task<BgiHealthDto> GetHealthAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Get version information of BetterGI and external access API.
    /// </summary>
    /// <param name="cancellationToken">The token to cancel the operation. </param>
    /// <returns>Version information. </returns>
    Task<BgiVersionDto> GetVersionAsync(CancellationToken cancellationToken);
}
