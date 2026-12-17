using System;
using System.Net;
using System.Net.Http;

namespace BetterGenshinImpact.Infrastructure.Network;

/// <summary>
/// Unified main processor: all named clients determine the proxy via <see cref="AppWebProxy"/> and use the same connection pooling strategy
/// </summary>
public static class BgiHttpHandlers
{
    /// <summary>
    /// Create main processor
    /// </summary>
    /// <param name="proxy">Program Agent</param>
    /// <param name="automaticDecompression">Whether to automatically decompress; resumable downloading needs to be turned off</param>
    /// <param name="allowAutoRedirect">Whether to automatically follow redirects; close when you need to verify the address hop by hop or request a key</param>
    public static SocketsHttpHandler CreatePrimary(IWebProxy proxy, bool automaticDecompression = true, bool allowAutoRedirect = true) => new()
    {
        Proxy = proxy,
        UseProxy = true,
        AutomaticDecompression = automaticDecompression ? DecompressionMethods.All : DecompressionMethods.None,
        AllowAutoRedirect = allowAutoRedirect,
        MaxAutomaticRedirections = 10,
        // The connection is reestablished regularly. Old connections will not be reused after DNS changes and proxy switching.
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        ConnectTimeout = TimeSpan.FromSeconds(15),
        // The processor is shared between clients with the same name and does not save cookies issued by the server to prevent different requests from affecting each other; manually set Cookie headers are sent as usual
        UseCookies = false,
    };
}
