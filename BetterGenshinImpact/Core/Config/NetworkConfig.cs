using System;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.Core.Config;

/// <summary>
/// proxy mode
/// </summary>
public enum NetworkProxyMode
{
    /// <summary>Follow the system agent and behave the same as before the transformation (default) </summary>
    System,

    /// <summary>No proxy, all direct connections</summary>
    None,

    /// <summary>Use custom proxy address </summary>
    Custom,
}

/// <summary>
/// Network settings. Shared by all instances and read when each instance starts; new requests to this instance will take effect immediately after modification
/// </summary>
[Serializable]
public partial class NetworkConfig : ObservableObject
{
    /// <summary>
    /// proxy mode
    /// </summary>
    [ObservableProperty]
    private NetworkProxyMode _proxyMode = NetworkProxyMode.System;

    /// <summary>
    /// Custom proxy address, supports http:// and socks5://, such as http://127.0.0.1:7890
    /// </summary>
    [ObservableProperty]
    private string _proxyAddress = string.Empty;

    /// <summary>
    /// The address of the proxy is not used, separated by semicolon, supports * wildcard; the local address is always directly connected.
    /// </summary>
    [ObservableProperty]
    private string _proxyBypassList = "localhost;127.*;10.*;192.168.*";
}
