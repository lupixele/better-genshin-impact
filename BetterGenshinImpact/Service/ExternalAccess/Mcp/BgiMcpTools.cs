using BetterGenshinImpact.Service.ExternalAccess.Models;
using ModelContextProtocol.Server;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;

namespace BetterGenshinImpact.Service.ExternalAccess.Mcp;

/// <summary>
/// Adapt shared BetterGI external access capabilities to MCP tools.
/// </summary>
[McpServerToolType]
public sealed class BgiMcpTools
{
    /// <summary>
    /// Transport protocol-independent shared capability services.
    /// </summary>
    private readonly IBgiExternalCapabilityService _capabilityService;

    /// <summary>
    /// Create a BetterGI MCP tool adapter.
    /// </summary>
    /// <param name="capabilityService">Shared capability services. </param>
    public BgiMcpTools(IBgiExternalCapabilityService capabilityService)
    {
        _capabilityService = capabilityService;
    }

    /// <summary>
    /// Get the current BetterGI master instance health status.
    /// </summary>
    /// <param name="cancellationToken">MCP requested a cancellation token. </param>
    /// <returns>Shared health status DTO. </returns>
    [McpServerTool(Name = "get_bgi_health", UseStructuredContent = true)]
    [Description("Get the health status, process information and running time of the current BetterGI master instance.")]
    public Task<BgiHealthDto> GetHealthAsync(CancellationToken cancellationToken)
    {
        return _capabilityService.GetHealthAsync(cancellationToken);
    }

    /// <summary>
    /// Get BetterGI with external access API version.
    /// </summary>
    /// <param name="cancellationToken">MCP requested a cancellation token. </param>
    /// <returns>Shared version DTO. </returns>
    [McpServerTool(Name = "get_bgi_version", UseStructuredContent = true)]
    [Description("Get BetterGI product version and external access API version.")]
    public Task<BgiVersionDto> GetVersionAsync(CancellationToken cancellationToken)
    {
        return _capabilityService.GetVersionAsync(cancellationToken);
    }
}
