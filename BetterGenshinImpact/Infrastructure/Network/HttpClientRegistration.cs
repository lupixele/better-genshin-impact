using System;
using System.Threading;
using Microsoft.Extensions.DependencyInjection;

namespace BetterGenshinImpact.Infrastructure.Network;

/// <summary>
/// Registered program agents, named HttpClient, and network diagnostics. The timeout and redirection strategies for each named client are only defined here
/// </summary>
public static class HttpClientRegistration
{
    /// <summary>
    /// Register network infrastructure
    /// </summary>
    /// <param name="services">Service Collection</param>
    /// <param name="proxy">Program proxy, the caller should have used it to take over HttpClient.DefaultProxy</param>
    public static IServiceCollection AddBgiHttpClients(this IServiceCollection services, AppWebProxy proxy)
    {
        services.AddSingleton(proxy);
        services.AddTransient<BgiHttpDefaultsHandler>();
        services.AddSingleton<NetworkDiagnostics>();

        AddClient(services, proxy, HttpClientNames.Default, TimeSpan.FromSeconds(30));
        AddClient(services, proxy, HttpClientNames.GameApi, TimeSpan.FromSeconds(30));
        AddClient(services, proxy, HttpClientNames.Images, TimeSpan.FromSeconds(15));
        AddClient(services, proxy, HttpClientNames.Download, Timeout.InfiniteTimeSpan, automaticDecompression: false);
        AddClient(services, proxy, HttpClientNames.Notification, TimeSpan.FromSeconds(30));
        AddClient(services, proxy, HttpClientNames.Script, TimeSpan.FromSeconds(60), allowAutoRedirect: false);
        AddClient(services, proxy, HttpClientNames.AiProvider, TimeSpan.FromSeconds(20), allowAutoRedirect: false);
        return services;
    }

    /// <summary>
    /// Register a named client; remove the framework's default request log to avoid writing two Information logs for each request
    /// </summary>
    private static void AddClient(IServiceCollection services, AppWebProxy proxy, string name, TimeSpan timeout,
        bool automaticDecompression = true, bool allowAutoRedirect = true)
    {
        services.AddHttpClient(name, client => client.Timeout = timeout)
            .ConfigurePrimaryHttpMessageHandler(() => BgiHttpHandlers.CreatePrimary(proxy, automaticDecompression, allowAutoRedirect))
            .AddHttpMessageHandler<BgiHttpDefaultsHandler>()
            .RemoveAllLoggers();
    }
}
