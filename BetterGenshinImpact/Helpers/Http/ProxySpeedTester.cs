using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Infrastructure.Network;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Helpers.Http;

public class ProxySpeedTester
{
    /// <summary>
    /// Speed ​​test client, created from the factory on each request, timeout 15 seconds
    /// </summary>
    private static HttpClient HttpClient
    {
        get
        {
            var client = App.GetService<IHttpClientFactory>()!.CreateClient(HttpClientNames.Default);
            client.Timeout = TimeSpan.FromSeconds(15);
            return client;
        }
    }

    /// <summary>
    /// The proxy address is no longer available under the babalae organization.
    /// </summary>
    public static readonly List<string> ProxyUrls =
    [
        "{0}",
        "https://hub.gitmirror.com/{0}",
        "https://ghproxy.net/{0}",
        "https://ghproxy.cc/{0}",
    ];

    /// <summary>
    /// Get the fastest proxy address
    /// </summary>
    /// <param name="target"></param>
    /// <returns>Fastest proxy address, result</returns>
    public static async Task<(string, string)> GetFastestProxyAsync(string target)
    {
        return await GetFastestProxyAsync(ProxyUrls, target);
    }

    public static async Task<(string, string)> GetFastestProxyAsync(List<string> proxyAddresses, string target)
    {
        List<string> urlList = [];
        foreach (var proxy in proxyAddresses)
        {
            // Skip if destination address is empty and proxy address is default
            if (string.IsNullOrEmpty(target) && proxy == "{0}")
            {
                continue;
            }

            urlList.Add(string.Format(proxy, target));
        }

        var (fastUrl, resContent) = await GetFastestUrlAsync(urlList);

        foreach (var proxy in proxyAddresses)
        {
            // Skip if destination address is empty and proxy address is default
            if (string.IsNullOrEmpty(target) && proxy == "{0}")
            {
                continue;
            }

            if (fastUrl == string.Format(proxy, target))
            {
                return (proxy, resContent);
            }
        }

        return (string.Empty, string.Empty); // If there is no successful result, return empty
    }

    public static async Task<(string, string)> GetFastestUrlAsync(List<string> urlList)
    {
        var tasks = new List<Task<(string, string, bool)>>(); // modified to contain a tuple of success flags
        var cts = new CancellationTokenSource();

        foreach (var url in urlList)
        {
            tasks.Add(TestUrlAsync(url, cts.Token));
        }

        while (tasks.Count > 0)
        {
            var firstCompletedTask = await Task.WhenAny(tasks);
            tasks.Remove(firstCompletedTask);

            var result = await firstCompletedTask;
            if (result.Item3) // Check if successful
            {
                await cts.CancelAsync(); // Cancel all other requests
                return (result.Item1, result.Item2); // Return the first successful address
            }
        }

        return (string.Empty, string.Empty); // If there is no successful result, return empty
    }

    private static async Task<(string, string, bool)> TestUrlAsync(string url, CancellationToken cancellationToken)
    {
        try
        {
            // Simulate proxy test requests
            var response = await HttpClient.GetAsync(url, cancellationToken);
            response.EnsureSuccessStatusCode();
            var content = await response.Content.ReadAsStringAsync(cancellationToken);
            Debug.WriteLine("SpeedTester", $"Info: {url} - {response.StatusCode} - {content.Length} bytes");
            var json = JObject.Parse(content);
            return (url, content, true);
        }
        catch (Exception e)
        {
            Debug.WriteLine("SpeedTester", $"Info: {url} - {e.Message}");
            return (url, e.Message, false);
        }
    }
}