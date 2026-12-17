using System;
using LibGit2Sharp;

namespace BetterGenshinImpact.Infrastructure.Network;

/// <summary>
/// Apply network settings to LibGit2Sharp's proxy options.
/// When there is only a custom proxy mode and the warehouse address is not in the bypass list, the proxy is used; both modes of following the system and not using a proxy are directly connected, which is consistent with the behavior of the clone before the transformation.
/// </summary>
public static class GitProxy
{
    /// <summary>
    /// Modify proxy options by network settings
    /// </summary>
    /// <param name="options">FetchOptions, CloneOptions, etc. carry proxy options</param>
    /// <param name="proxy">Program proxy; if null, connect directly to </param>
    /// <param name="repoUrl">Warehouse address</param>
    public static void Apply(ProxyOptions options, AppWebProxy? proxy, string repoUrl)
    {
        options.ProxyType = ProxyType.None;
        options.Url = null;
        if (proxy is null || !Uri.TryCreate(repoUrl, UriKind.Absolute, out var repoUri))
        {
            return;
        }

        if (proxy.GetCustomProxy(repoUri) is { } proxyUri)
        {
            options.ProxyType = ProxyType.Specified;
            options.Url = proxyUri.ToString();
        }
    }

    /// <summary>
    /// Generate new proxy options
    /// </summary>
    public static ProxyOptions Create(AppWebProxy? proxy, string repoUrl)
    {
        var options = new ProxyOptions();
        Apply(options, proxy, repoUrl);
        return options;
    }
}
