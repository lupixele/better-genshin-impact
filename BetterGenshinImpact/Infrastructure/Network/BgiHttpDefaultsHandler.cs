using System;
using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Infrastructure.Network;

/// <summary>
/// Default behavior common to all named clients: patch BetterGI's UA; log at Debug level when request fails or returns non-successful status code.
/// The log only records the method, host, status code and time consumption, but does not record the path, query parameters and request headers (the tokens of some channels are in the URL path)
/// </summary>
public sealed class BgiHttpDefaultsHandler(ILogger<BgiHttpDefaultsHandler> logger) : DelegatingHandler
{
    /// <summary>
    /// Default UA: BetterGI/{版本}
    /// </summary>
    private static readonly ProductInfoHeaderValue DefaultUserAgent =
        ProductInfoHeaderValue.TryParse($"BetterGI/{Global.Version}", out var userAgent)
            ? userAgent
            : new ProductInfoHeaderValue("BetterGI", "1.0");

    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Headers.UserAgent.Count == 0)
        {
            request.Headers.UserAgent.Add(DefaultUserAgent);
        }

        var start = Stopwatch.GetTimestamp();
        try
        {
            var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogDebug("HTTP {Method} {Host} returns {StatusCode}, takes {ElapsedMs:F0} ms",
                    request.Method, request.RequestUri?.Host, (int)response.StatusCode, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }

            return response;
        }
        catch (Exception e) when (e is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogDebug("HTTP {Method} {Host} failed: {Error}, took {ElapsedMs:F0} ms",
                request.Method, request.RequestUri?.Host, e.GetType().Name, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            throw;
        }
    }
}
