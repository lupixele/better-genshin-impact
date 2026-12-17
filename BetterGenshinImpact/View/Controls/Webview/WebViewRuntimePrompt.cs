using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using BetterGenshinImpact.Infrastructure.WebView;
using BetterGenshinImpact.View.Windows;

namespace BetterGenshinImpact.View.Controls.Webview;

/// <summary>
/// Prompt when WebView2 runtime is missing: explain the reason and open the official download page (see section 8.4 of the design document)
/// </summary>
public static class WebViewRuntimePrompt
{
    /// <summary>
    /// Prompt text
    /// </summary>
    private const string Message = "This feature requires Microsoft Edge WebView2 to run, which is not installed on the current computer. \n" +
                                   "Click 'OK' to open the official download page, and then turn this feature back on after the installation is complete.";

    /// <summary>
    /// Returns true when available at runtime; pops up a description when unavailable, opens the download page after the user confirms, returns false
    /// </summary>
    public static async Task<bool> EnsureAvailableAsync()
    {
        if (WebViewRuntime.IsAvailable)
        {
            return true;
        }

        var result = await ThemedMessageBox.WarningAsync(Message, "Missing WebView2 runtime", MessageBoxButton.OKCancel,
            MessageBoxResult.OK);
        if (result == MessageBoxResult.OK)
        {
            OpenDownloadPage();
        }

        return false;
    }

    /// <summary>
    /// Open the runtime download page using your system browser
    /// </summary>
    public static void OpenDownloadPage()
    {
        try
        {
            Process.Start(new ProcessStartInfo(WebViewRuntime.DownloadUrl) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception e)
        {
            ThemedMessageBox.Error($"Unable to open the browser: {e.Message}\nPlease access manually {WebViewRuntime.DownloadUrl}");
        }
    }
}
