using System;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using BetterGenshinImpact.Core.Config;

namespace BetterGenshinImpact.Infrastructure.Network;

/// <summary>
/// Determine whether each request goes through a proxy according to the current network settings. SocketsHttpHandler will ask IWebProxy on every request,
/// Therefore, after modifying the settings, it will take effect immediately for new requests, and there is no need to rebuild the HttpClient.
/// </summary>
public sealed class AppWebProxy : IWebProxy
{
    /// <summary>
    /// Supported proxy protocols
    /// </summary>
    private static readonly string[] SupportedSchemes = ["http", "https", "socks4", "socks4a", "socks5"];

    /// <summary>
    /// The address must be of the form protocol://host:port, host can be [IPv6]
    /// </summary>
    private static readonly Regex ExplicitPortPattern =
        new(@"^[A-Za-z0-9]+://(\[[^\]]+\]|[^/:\[\]@]+):\d{1,5}/?$", RegexOptions.CultureInvariant);

    /// <summary>
    /// Network settings
    /// </summary>
    private readonly NetworkConfig _config;

    /// <summary>
    /// System agent obtained at startup, used in "Follow System" mode
    /// </summary>
    private readonly IWebProxy? _systemProxy;

    /// <summary>
    /// Protect parsing result cache
    /// </summary>
    private readonly object _lock = new();

    /// <summary>
    /// The last parsed proxy address text, the parsing result will be reused if the setting remains unchanged.
    /// </summary>
    private string? _parsedAddress;

    /// <summary>
    /// The resolved proxy address; null when the address is invalid, that is, direct connection
    /// </summary>
    private Uri? _parsedProxy;

    /// <summary>
    /// Last parsed bypass list text
    /// </summary>
    private string? _parsedBypassList;

    /// <summary>
    /// Bypass hostname matching rules parsed from a list
    /// </summary>
    private Regex[] _bypassPatterns = [];

    /// <param name="config">Network Settings</param>
    /// <param name="systemProxy">System proxy, usually HttpClient.DefaultProxy</param> before takeover
    public AppWebProxy(NetworkConfig config, IWebProxy? systemProxy)
    {
        _config = config;
        _systemProxy = systemProxy;
    }

    /// <summary>
    /// Current proxy mode
    /// </summary>
    public NetworkProxyMode Mode => _config.ProxyMode;

    /// <inheritdoc />
    public ICredentials? Credentials { get; set; }

    /// <inheritdoc />
    public Uri? GetProxy(Uri destination)
    {
        switch (_config.ProxyMode)
        {
            case NetworkProxyMode.None:
                return null;
            case NetworkProxyMode.Custom:
                return GetCustomProxy(destination);
            default:
                return _systemProxy?.IsBypassed(destination) == false ? _systemProxy.GetProxy(destination) : null;
        }
    }

    /// <inheritdoc />
    public bool IsBypassed(Uri host) => GetProxy(host) is null;

    /// <summary>
    /// The proxy that should be used by the destination address in custom proxy mode; returns null when not in custom mode, the address is invalid, or the bypass list is hit
    /// </summary>
    public Uri? GetCustomProxy(Uri destination)
    {
        if (_config.ProxyMode != NetworkProxyMode.Custom || destination.IsLoopback)
        {
            return null;
        }

        lock (_lock)
        {
            RefreshParsedSettings();
            if (_parsedProxy is null || _bypassPatterns.Any(pattern => pattern.IsMatch(destination.Host)))
            {
                return null;
            }

            return _parsedProxy;
        }
    }

    /// <summary>
    /// Verify proxy address: The protocol can only be http, https, socks4, socks4a, socks5, and the host and port must be specified
    /// </summary>
    /// <param name="text">Address entered by user</param>
    /// <param name="proxy">Analysis result</param>
    /// Reasons why <param name="error">is illegal</param>
    public static bool TryParseProxyAddress(string? text, out Uri? proxy, out string error)
    {
        proxy = null;
        error = string.Empty;
        var trimmed = text?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            error = "Please fill in the proxy address";
            return false;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            || !SupportedSchemes.Contains(uri.Scheme, StringComparer.OrdinalIgnoreCase)
            || string.IsNullOrEmpty(uri.Host))
        {
            error = "地址格式不正确，示例：http://127.0.0.1:7890 或 socks5://127.0.0.1:1080";
            return false;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            error = "Proxies that require username and password are not currently supported.";
            return false;
        }

        if (!ExplicitPortPattern.IsMatch(trimmed))
        {
            error = "请写明端口号，例如 http://127.0.0.1:7890";
            return false;
        }

        proxy = new Uri($"{uri.Scheme}://{uri.Authority}");
        return true;
    }

    /// <summary>
    /// When the settings change, the proxy address and bypass list are re-parsed; when the address is invalid, it is regarded as a direct connection.
    /// </summary>
    private void RefreshParsedSettings()
    {
        var address = _config.ProxyAddress;
        if (!string.Equals(address, _parsedAddress, StringComparison.Ordinal))
        {
            _parsedAddress = address;
            _parsedProxy = TryParseProxyAddress(address, out var proxy, out _) ? proxy : null;
        }

        var bypassList = _config.ProxyBypassList;
        if (!string.Equals(bypassList, _parsedBypassList, StringComparison.Ordinal))
        {
            _parsedBypassList = bypassList;
            _bypassPatterns = (bypassList ?? string.Empty)
                .Split([';', ',', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(pattern => new Regex("^" + Regex.Escape(pattern).Replace("\\*", ".*") + "$",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                .ToArray();
        }
    }
}
