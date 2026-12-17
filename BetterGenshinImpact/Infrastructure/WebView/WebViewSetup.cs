using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using BetterGenshinImpact.Helpers;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace BetterGenshinImpact.Infrastructure.WebView;

/// <summary>
/// Unified initialization of WPF WebView2 controls: Use the normal environment to which Profile belongs, and apply common settings and event handling (see section 8.3 of the design document).
/// The unique logic of each user (virtual host mapping, HostObject, resource interception, message bridge) is added after the initialization is completed.
/// </summary>
public static class WebViewSetup
{
    /// <summary>
    /// Initialize the control with the normal environment to which the Profile belongs. Must be called in the interface thread, and the control has not been initialized (Source is not set)
    /// </summary>
    /// <param name="webView">WPF Web Control: <see cref="WebView2"/> or <see cref="WebView2CompositionControl"/></param>
    /// <param name="provider">Environment Entrance</param>
    /// Profile</param> used by <param name="profile">
    /// <param name="options"> option, if empty, use the default value </param>
    public static async Task InitializeAsync(this IWebView2 webView, IWebViewEnvironmentProvider provider,
        WebViewProfile profile, WebViewOptions? options = null)
    {
        options ??= new WebViewOptions();
        var environment = await provider.GetAsync(profile.Environment);
        if (profile.IsDefault)
        {
            await webView.EnsureCoreWebView2Async(environment);
        }
        else
        {
            var controllerOptions = environment.CreateCoreWebView2ControllerOptions();
            controllerOptions.ProfileName = profile.ProfileName;
            await webView.EnsureCoreWebView2Async(environment, controllerOptions);
        }

        var core = webView.CoreWebView2;
        core.Settings.AreDevToolsEnabled = RuntimeHelper.IsDebug;
        core.Settings.IsStatusBarEnabled = false;
        core.NewWindowRequested += (_, e) => OnNewWindowRequested(core, e, options);
        core.DownloadStarting += (_, e) => OnDownloadStarting(e, options);
        AttachProcessFailedHandler(core, provider, profile.DisplayName, options);
    }

    /// <summary>
    /// The new window only handles http and https addresses: press the option to hand it over to the system browser or open it in the current web page. Others will be rejected and the browser window will not pop up in the program.
    /// </summary>
    private static void OnNewWindowRequested(CoreWebView2 core, CoreWebView2NewWindowRequestedEventArgs e, WebViewOptions options)
    {
        e.Handled = true;
        if (options.NewWindowPolicy == WebViewNewWindowPolicy.Reject
            || !Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https"))
        {
            return;
        }

        if (options.NewWindowPolicy == WebViewNewWindowPolicy.NavigateInPlace)
        {
            try
            {
                core.Navigate(uri.AbsoluteUri);
            }
            catch (Exception)
            {
                // Ignore if the page is closed, etc.
            }

            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception)
        {
            // If the system does not have a default browser, it will be ignored, and the page will remain unchanged.
        }
    }

    /// <summary>
    /// Cancel the download if there is no download directory; save to the directory if there is one, and the file name will follow the name given on the web page.
    /// </summary>
    private static void OnDownloadStarting(CoreWebView2DownloadStartingEventArgs e, WebViewOptions options)
    {
        if (string.IsNullOrEmpty(options.DownloadFolder))
        {
            e.Cancel = true;
            return;
        }

        Directory.CreateDirectory(options.DownloadFolder);
        e.ResultFilePath = Path.Combine(options.DownloadFolder, Path.GetFileName(e.ResultFilePath));
    }

    /// <summary>
    /// Abnormal exit of the web page process: record the log; automatically reload the rendering process when it exits for the first time, and give the interface prompt when it exits again or when the browser process exits.
    /// </summary>
    private static void AttachProcessFailedHandler(CoreWebView2 core, IWebViewEnvironmentProvider provider,
        string source, WebViewOptions options)
    {
        var reloaded = false;
        core.ProcessFailed += (_, e) =>
        {
            provider.ReportProcessFailed(source, e);
            switch (e.ProcessFailedKind)
            {
                case CoreWebView2ProcessFailedKind.RenderProcessExited when !reloaded:
                    reloaded = true;
                    try
                    {
                        core.Reload();
                    }
                    catch (Exception)
                    {
                        options.ProcessCrashed?.Invoke(e.ProcessFailedKind);
                    }

                    break;
                case CoreWebView2ProcessFailedKind.RenderProcessExited:
                case CoreWebView2ProcessFailedKind.BrowserProcessExited:
                    options.ProcessCrashed?.Invoke(e.ProcessFailedKind);
                    break;
                // When the page becomes unresponsive or the subframe or tool process exits, the page can usually continue to be used and only logs are recorded.
            }
        };
    }
}
