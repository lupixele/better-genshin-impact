using System;
using Microsoft.Web.WebView2.Core;

namespace BetterGenshinImpact.Infrastructure.WebView;

/// <summary>
/// How to handle page requests to open new windows. Either way, a new browser window will not pop up within the program.
/// </summary>
public enum WebViewNewWindowPolicy
{
    /// <summary>
    /// Leave it to the system browser to open (only http, https)
    /// </summary>
    OpenInBrowser,

    /// <summary>
    /// reject
    /// </summary>
    Reject,

    /// <summary>
    /// Open in the current web page (only http, https), used for single-page browsing scenarios such as floating small windows
    /// </summary>
    NavigateInPlace,
}

/// <summary>
/// Initialization options for ordinary web pages
/// </summary>
public sealed record WebViewOptions
{
    /// <summary>
    /// The processing method when the page opens a new window is handed over to the system browser by default.
    /// </summary>
    public WebViewNewWindowPolicy NewWindowPolicy { get; init; } = WebViewNewWindowPolicy.OpenInBrowser;

    /// <summary>
    /// The directory where page downloads are saved; when empty, downloads initiated by the page are rejected.
    /// </summary>
    public string? DownloadFolder { get; init; }

    /// <summary>
    /// Called when the web page process exits abnormally and automatic recovery is invalid (in the interface thread), the interface will display instructions and reload the entry.
    /// The parameter is the exit type: after the browser process exits, it cannot be reloaded and can only reopen the window where the page is located.
    /// </summary>
    public Action<CoreWebView2ProcessFailedKind>? ProcessCrashed { get; init; }
}
