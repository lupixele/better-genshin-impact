using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

namespace BetterGenshinImpact.Infrastructure.WebView;

/// <summary>
/// The only creation entry for the WebView2 environment (see Design Document Section 8.3). Environment objects can only be created and used on the interface thread
/// </summary>
public interface IWebViewEnvironmentProvider
{
    /// <summary>
    /// Get the normal environment. Each environment is only created once for each process.
    /// </summary>
    Task<CoreWebView2Environment> GetAsync(WebViewEnvironmentDefinition environment);

    /// <summary>
    /// Create the environment for the Yuanshin instance. It can only be called in the web version instance process with the same name, otherwise it will throw <see cref="System.InvalidOperationException"/>
    /// </summary>
    Task<CoreWebView2Environment> CreateCloudGameAsync(string instanceName);

    /// <summary>
    /// Record the abnormal exit of the web page process for <see cref="WebViewSetup"/> and Yunyuanshen host window to write logs uniformly
    /// </summary>
    /// <param name="source">The purpose of the webpage, such as "Webpage within the software·Webpage cache" or "Yun Yuanshen·Small A"</param>
    /// <param name="e">Event parameters</param>
    void ReportProcessFailed(string source, CoreWebView2ProcessFailedEventArgs e);
}
