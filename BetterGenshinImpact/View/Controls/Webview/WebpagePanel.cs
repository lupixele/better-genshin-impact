using BetterGenshinImpact.Infrastructure.WebView;
using Microsoft.Extensions.Logging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using System;
using System.IO;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using BetterGenshinImpact.Core.Config;

namespace BetterGenshinImpact.View.Controls.Webview;

/// <summary>
/// Web page panel within the software: update log, script warehouse, map path editor, log analysis.
/// Use <see cref="WebViewProfiles.Default"/>, initialized by <see cref="WebViewSetup"/>; the navigation request will wait until the initialization is completed.
/// </summary>
public class WebpagePanel : UserControl
{
    private readonly ILogger<WebpagePanel> _logger = App.GetLogger<WebpagePanel>();
    private Uri _currentUri = null!;
    private WebView2 _webView = null!;

    /// <summary>
    /// A container that hosts WebView and exception prompts; WebView is a native window, and prompts cannot be stacked on it, but can only be replaced.
    /// </summary>
    private readonly Grid _host = new();

    /// <summary>
    /// Prompt after the web page process exits abnormally, replace WebView display
    /// </summary>
    private FrameworkElement? _crashNotice;

    /// <summary>
    /// Initialization task, started when loading or navigating for the first time, only executed once
    /// </summary>
    private Task? _initialization;

    public WebView2 WebView => _webView;

    /// <summary>
    /// The saving directory for page downloads needs to be set before the first navigation; if it is empty, downloads initiated by the page will be rejected.
    /// </summary>
    public string? DownloadFolderPath { get; set; }

    /// <summary>
    /// Called after initialization is completed, used to add virtual host mapping, HostObject and other unique logic; executed before the first navigation
    /// </summary>
    public Action? OnWebViewInitializedAction { get; set; }
    
    public Action<CoreWebView2NavigationCompletedEventArgs>? OnNavigationCompletedAction { get; set; }

    public WebpagePanel()
    {
        if (!WebViewRuntime.IsAvailable)
        {
            Content = CreateDownloadButton();
        }
        else
        {
            // CreationProperties is not set: the environment is obtained from the environment entrance by WebViewSetup, and the data directory is unified in Data/WebView2/App
            _webView = new WebView2();
            _webView.NavigationStarting += NavigationStarting_CancelNavigation;
            _webView.NavigationCompleted += WebView_NavigationCompleted;

            // TODO: change the theme from `md2html.html` to fit it firstly.
            // AdditionalBrowserArguments = "--enable-features=WebContentsForceDark"
            _host.Children.Add(_webView);
            Content = _host;
            Loaded += (_, _) => _ = EnsureInitializedAsync();
        }
    }
    
    // public WebpagePanel(WebView2 webView2)
    // {
    //     if (!IsWebView2Available())
    //     {
    //         Content = CreateDownloadButton();
    //     }
    //     else
    //     {
    //         EnsureWebView2DataFolder();
    //         _webView = webView2;
    //         webView2.CreationProperties = new CoreWebView2CreationProperties
    //         {
    //             UserDataFolder = Path.Combine(new FileInfo(Environment.ProcessPath!).DirectoryName!, @"WebView2Data\\"),
    //         };
    //         webView2.CoreWebView2InitializationCompleted += WebView_CoreWebView2InitializationCompleted;
    //         webView2.NavigationStarting += NavigationStarting_CancelNavigation;
    //         Content = webView2;
    //     }
    // }
    private void WebView_NavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        // Call the externally set navigation completion action
        OnNavigationCompletedAction?.Invoke(e);
    }

    /// <summary>
    /// Start initialization (executed only once) and return to the initialization task; completed task when runtime is unavailable
    /// </summary>
    private Task EnsureInitializedAsync() => _webView == null ? Task.CompletedTask : _initialization ??= InitializeAsync();

    /// <summary>
    /// Initialize the control using the environment entry, and then execute the initialization action set by the external
    /// </summary>
    private async Task InitializeAsync()
    {
        try
        {
            var provider = App.GetService<IWebViewEnvironmentProvider>()
                           ?? throw new InvalidOperationException("WebView2 environment entry has not been initialized yet");
            await _webView.InitializeAsync(provider, WebViewProfiles.Default, new WebViewOptions
            {
                DownloadFolder = DownloadFolderPath,
                ProcessCrashed = ShowCrashNotice,
            });
            // Call an externally set Action
            OnWebViewInitializedAction?.Invoke();
        }
        catch (Exception e)
        {
            _logger.LogError(e, "The web page in the software failed to initialize.");
            ShowNotice($"Web page initialization failed: {e.Message}", null);
        }
    }

    /// <summary>
    /// After initialization is completed, navigation is performed on the interface thread; it can be called from any thread
    /// </summary>
    private void RunWhenReady(Action navigate)
    {
        if (_webView == null)
            return;

        Dispatcher.InvokeAsync(async () =>
        {
            await EnsureInitializedAsync();
            if (_webView?.CoreWebView2 != null)
            {
                navigate();
            }
        });
    }

    public static bool IsWebView2Available() => WebViewRuntime.IsAvailable;

    public static Uri FilePathToFileUrl(string filePath)
    {
        var uri = new StringBuilder();
        foreach (var v in filePath)
            if (v >= 'a' && v <= 'z' || v >= 'A' && v <= 'Z' || v >= '0' && v <= '9' ||
                v == '+' || v == '/' || v == ':' || v == '.' || v == '-' || v == '_' || v == '~' ||
                v > '\x80')
                uri.Append(v);
            else if (v == Path.DirectorySeparatorChar || v == Path.AltDirectorySeparatorChar)
                uri.Append('/');
            else
                uri.Append($"%{(int)v:X2}");
        if (uri.Length >= 2 && uri[0] == '/' && uri[1] == '/') // UNC path
            uri.Insert(0, "file:");
        else
            uri.Insert(0, "file:///");

        try
        {
            return new Uri(uri.ToString());
        }
        catch
        {
            return null!;
        }
    }

    public void NavigateToFile(string path)
    {
        var uri = Path.IsPathRooted(path) ? FilePathToFileUrl(path) : new Uri(path);

        NavigateToUri(uri);
    }

    public void NavigateToUri(Uri uri)
    {
        if (_webView == null)
            return;

        // Record the target address first and release it accordingly when navigation starts.
        _currentUri = uri;
        RunWhenReady(() => _webView.Source = uri);
    }

    public void NavigateToHtml(string htmlContentOrUrl)
    {
        // Check if it is a URL (starting with file: or http)
        if (htmlContentOrUrl.StartsWith("file:") || htmlContentOrUrl.StartsWith("http"))
        {
            // If it is a URL, use the Navigate method
            _currentUri = new Uri(htmlContentOrUrl);
            RunWhenReady(() => _webView.CoreWebView2.Navigate(htmlContentOrUrl));
        }
        else
        {
            // If it is HTML content, use the NavigateToString method
            RunWhenReady(() => _webView.NavigateToString(htmlContentOrUrl));
        }
    }

    public void NavigateToMd(string md, string backgroundColor = "#2b2b2b")
    {
        md = WebUtility.HtmlEncode(md);
        string md2html = File.ReadAllText(Global.Absolute(@"Assets\Strings\md2html.html"), Encoding.UTF8);
        var html = md2html.Replace("{{content}}", md).Replace("#202020", backgroundColor);
        NavigateToHtml(html);
    }

    private void NavigationStarting_CancelNavigation(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (e.Uri.StartsWith("data:")) // when using NavigateToString
            return;
            
        // Allow URL navigation starting with file: and http: (for large HTML content)
        if (e.Uri.StartsWith("file:") || e.Uri.StartsWith("http:") || e.Uri.StartsWith("https:"))
        {
            if (_currentUri != null && e.Uri == _currentUri.ToString())
                return;
        }

        var newUri = new Uri(e.Uri);
        if (newUri != _currentUri) e.Cancel = true;
    }

    /// <summary>
    /// Replace the display description when the web page process repeatedly exits abnormally; it can be reloaded when the rendering process exits, and the window can only be reopened after the browser process exits.
    /// </summary>
    private void ShowCrashNotice(CoreWebView2ProcessFailedKind kind)
    {
        if (kind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
        {
            ShowNotice("The web page process has exited. Please close this window and reopen it.", null);
            return;
        }

        ShowNotice("The web page process exited abnormally.", () =>
        {
            HideNotice();
            _webView?.CoreWebView2?.Reload();
        });
    }

    /// <summary>
    /// Hide the WebView and show a description and optional "reload" button
    /// </summary>
    private void ShowNotice(string message, Action? reload)
    {
        HideNotice();
        var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
        if (reload != null)
        {
            var button = new Button { Content = "reload", HorizontalAlignment = HorizontalAlignment.Center, Padding = new Thickness(16, 4, 16, 4) };
            button.Click += (_, _) => reload();
            panel.Children.Add(button);
        }

        _crashNotice = panel;
        if (_webView != null)
        {
            _webView.Visibility = Visibility.Collapsed;
        }

        _host.Children.Add(panel);
    }

    /// <summary>
    /// Remove description and restore display WebView
    /// </summary>
    private void HideNotice()
    {
        if (_crashNotice != null)
        {
            _host.Children.Remove(_crashNotice);
            _crashNotice = null;
        }

        if (_webView != null)
        {
            _webView.Visibility = Visibility.Visible;
        }
    }

    public void Dispose()
    {
        _webView?.Dispose();
        _webView = null!;
    }

    /// <summary>
    /// Instructions and download entry when the runtime is missing
    /// </summary>
    private Button CreateDownloadButton()
    {
        var button = new Button
        {
            Content = "Viewing requires installing Microsoft Edge WebView2 Click here to start downloading",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(20, 6, 20, 6)
        };
        // UseShellExecute is required to open the link with the system browser
        button.Click += (sender, e) => WebViewRuntimePrompt.OpenDownloadPage();

        return button;
    }
}
