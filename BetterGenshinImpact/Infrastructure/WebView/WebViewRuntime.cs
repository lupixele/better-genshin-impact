using System;
using Microsoft.Web.WebView2.Core;

namespace BetterGenshinImpact.Infrastructure.WebView;

/// <summary>
/// WebView2 runtime detection. The interface that prompts the user to install is responsible for the WebViewRuntimePrompt of the View layer.
/// </summary>
public static class WebViewRuntime
{
    /// <summary>
    /// Official download page for Microsoft Edge WebView2 runtime
    /// </summary>
    public const string DownloadUrl = "https://go.microsoft.com/fwlink/p/?LinkId=2124703";

    /// <summary>
    /// The installed runtime version, or null if it is not installed or cannot be detected
    /// </summary>
    public static string? GetVersion()
    {
        try
        {
            var version = CoreWebView2Environment.GetAvailableBrowserVersionString();
            return string.IsNullOrEmpty(version) ? null : version;
        }
        catch (Exception)
        {
            // WebView2RuntimeNotFoundException is thrown when it is not installed, and other exceptions are also considered unavailable.
            return null;
        }
    }

    /// <summary>
    /// Is it available at runtime?
    /// </summary>
    public static bool IsAvailable => GetVersion() is not null;
}
