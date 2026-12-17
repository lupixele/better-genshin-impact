using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace BetterGenshinImpact.Infrastructure.Network;

/// <summary>
/// Connect test target
/// </summary>
/// <param name="Name">Display name</param>
/// <param name="Url">Request address, as long as any HTTP response can be received, it is considered to be connectable </param>
public sealed record NetworkTestTarget(string Name, Uri Url);

/// <summary>
/// Connection test results for a target
/// </summary>
/// <param name="Name">Target name</param>
/// Can <param name="Success">connect to </param>
/// <param name="Elapsed">Time consuming </param>
/// <param name="Error">Failure reason</param>
public sealed record NetworkTestResult(string Name, bool Success, TimeSpan Elapsed, string? Error)
{
    /// <summary>
    /// Display text such as "✓ CNB 45 ms" "✗ GitHub: Connection timed out"
    /// </summary>
    public string Text => Success ? $"✓ {Name} {Elapsed.TotalMilliseconds:F0} ms" : $"✗ {Name}：{Error}";
}

/// <summary>
/// Network connectivity test: concurrent requests to several common services via the default client (using current proxy settings)
/// </summary>
public sealed class NetworkDiagnostics(IHttpClientFactory httpClientFactory)
{
    /// <summary>
    /// Timeout for a single target
    /// </summary>
    private static readonly TimeSpan TargetTimeout = TimeSpan.FromSeconds(8);

    /// <summary>
    /// Test targets: domestic warehouses, GitHub, Miyoushe
    /// </summary>
    public static IReadOnlyList<NetworkTestTarget> Targets { get; } =
    [
        new("CNB", new Uri("https://cnb.cool/")),
        new("GitHub", new Uri("https://api.github.com/")),
        new("Miyoushe", new Uri("https://bbs-api.miyoushe.com/")),
    ];

    /// <summary>
    /// Test all goals concurrently
    /// </summary>
    public async Task<IReadOnlyList<NetworkTestResult>> TestAsync(CancellationToken ct)
    {
        var results = await Task.WhenAll(Targets.Select(target => TestAsync(target, ct)));
        return results;
    }

    /// <summary>
    /// Test a goal and translate common failure reasons into text that users can understand
    /// </summary>
    private async Task<NetworkTestResult> TestAsync(NetworkTestTarget target, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TargetTimeout);
        var start = Stopwatch.GetTimestamp();
        try
        {
            var client = httpClientFactory.CreateClient(HttpClientNames.Default);
            using var response = await client.GetAsync(target.Url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            return new NetworkTestResult(target.Name, true, Stopwatch.GetElapsedTime(start), null);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Fail("Connection timeout");
        }
        catch (HttpRequestException e)
        {
            return Fail(Describe(e));
        }

        NetworkTestResult Fail(string error) => new(target.Name, false, Stopwatch.GetElapsedTime(start), error);
    }

    /// <summary>
    /// Reason for failure: Unable to resolve host, connection refused, or other error
    /// </summary>
    private static string Describe(HttpRequestException e)
    {
        if (e.InnerException is SocketException socket)
        {
            return socket.SocketErrorCode switch
            {
                SocketError.HostNotFound or SocketError.NoData => "Unable to resolve host",
                SocketError.ConnectionRefused => "Connection refused, please check proxy address and port",
                SocketError.TimedOut => "Connection timeout",
                _ => socket.Message,
            };
        }

        return e.Message;
    }
}
