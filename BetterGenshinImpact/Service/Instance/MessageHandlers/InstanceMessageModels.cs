namespace BetterGenshinImpact.Service.Instance.MessageHandlers;

/// <summary>
/// The purpose and startup information submitted after the client connects to the fixed root pipe.
/// </summary>
internal sealed class ConnectionOpenRequest
{
    public BetterGiInstanceType RequestedType { get; init; }

    /// <summary>
    /// The instance name of the web version instance, null for other instances
    /// </summary>
    public string? InstanceName { get; init; }

    public int? RestartFromProcessId { get; init; }

    public string[] Arguments { get; init; } = [];
}

internal enum ConnectionOpenDisposition
{
    Accepted,
    ActivationForwarded
}

internal sealed class ConnectionOpenResponse
{
    public ConnectionOpenDisposition Disposition { get; init; }

    public BetterGiInstanceType AssignedType { get; init; }

    public int RootProcessId { get; init; }

    public int RootSessionId { get; init; }
}

internal sealed class ActivationDispatchRequest
{
    public string[] Arguments { get; init; } = [];
}

internal sealed class WebViewListResponse
{
    public InstanceEndpoint[] Endpoints { get; init; } = [];
}

internal sealed class WebViewSendRequest
{
    public int TargetProcessId { get; init; }

    public string Operation { get; init; } = string.Empty;

    public Newtonsoft.Json.Linq.JToken? Data { get; init; }
}

internal sealed class WebViewMessage
{
    public int SourceProcessId { get; init; }

    public string Operation { get; init; } = string.Empty;

    public Newtonsoft.Json.Linq.JToken? Data { get; init; }
}

/// <summary>
/// The response status of the mouse-relative forward subscription operation.
/// </summary>
internal sealed class RelativeMouseState
{
    public bool IsSubscribed { get; init; }
}
