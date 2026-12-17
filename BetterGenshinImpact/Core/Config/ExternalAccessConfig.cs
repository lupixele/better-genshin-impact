using CommunityToolkit.Mvvm.ComponentModel;
using System;
using System.ComponentModel.DataAnnotations;

namespace BetterGenshinImpact.Core.Config;

/// <summary>
/// BetterGI native external access service configuration.
/// </summary>
[Serializable]
public partial class ExternalAccessConfig : ObservableValidator
{
    /// <summary>
    /// Whether to enable HTTP API.
    /// </summary>
    [ObservableProperty]
    private bool _httpApiEnabled;

    /// <summary>
    /// Whether to enable WebSocket real-time logging.
    /// </summary>
    [ObservableProperty]
    private bool _webSocketEnabled;

    /// <summary>
    /// Whether to enable the MCP Streamable HTTP service.
    /// </summary>
    [ObservableProperty]
    private bool _mcpEnabled;

    /// <summary>
    /// Local external access service shared port.
    /// </summary>
    [ObservableProperty]
    [NotifyDataErrorInfo]
    [Range(1024, 65535, ErrorMessage = "The port must be between 1024 and 65535.")]
    private int _port = 30648;

    /// <summary>
    /// Bearer access token shared by HTTP API and MCP.
    /// </summary>
    [ObservableProperty]
    private string _accessToken = string.Empty;
}
