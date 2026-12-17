using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using BetterGenshinImpact.Core.Script.Settings;
using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.Infrastructure.WebView;
using BetterGenshinImpact.ViewModel.Windows;
using Microsoft.Extensions.Logging;
using Microsoft.Web.WebView2.Core;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.View.Windows;

/// <summary>
/// Displays the HTML settings page implemented by the script author. All requests for the page are intercepted and processed in WebView2 of this window, without going through the network or listening on the port:
/// The request for the host of this page is given to <see cref="ScriptSettingsRequestHandler"/>, and other addresses will be rejected.
/// </summary>
public partial class JsScriptHtmlSettingsWindow : FluentWindow
{
    private readonly ILogger<JsScriptHtmlSettingsWindow> _logger = App.GetLogger<JsScriptHtmlSettingsWindow>();

    /// <summary>Whether BetterGI is a dark theme when the window is opened, determines the preferred color scheme of the page. </summary>
    private readonly bool _isDarkTheme = ApplicationThemeManager.GetAppTheme() == ApplicationTheme.Dark;

    /// <summary>The settings page opened this time. </summary>
    private readonly ScriptSettingsHtmlPage _page;

    /// <summary>Handle all requests from the host of this page. </summary>
    private readonly ScriptSettingsRequestHandler _handler;

    /// <summary>Window view model. </summary>
    public JsScriptHtmlSettingsWindowViewModel ViewModel { get; }

    private JsScriptHtmlSettingsWindow(ScriptSettingsEditRequest request)
    {
        _page = request.Page;
        ViewModel = new JsScriptHtmlSettingsWindowViewModel(_page.ScriptName, _page.ScriptVersion);
        // Display the time in the title after successful saving
        _handler = new ScriptSettingsRequestHandler(request with
        {
            Save = settings =>
            {
                request.Save(settings);
                ViewModel.LastSavedTime = DateTime.Now;
            }
        }, _isDarkTheme ? "dark" : "light", RequestClose, _logger);

        DataContext = ViewModel;
        InitializeComponent();
        // When loading, first display the background color consistent with the theme to avoid white screen flickering.
        WebView.DefaultBackgroundColor = _isDarkTheme ? Color.FromArgb(32, 32, 32) : Color.FromArgb(243, 243, 243);
        SourceInitialized += (_, _) => WindowHelper.TryApplySystemBackdrop(this);
        Loaded += async (_, _) => await InitializeWebViewAsync();
        Closed += (_, _) => WebView.Dispose();
    }

    /// <summary>
    /// Open the settings page modally and return after closing the window. Each time the page is saved, it has taken effect through the save method in the request.
    /// </summary>
    /// <param name="request">Setting page and reading and writing methods. </param>
    /// The window to which <param name="owner"> belongs; when empty, the main window is used. </param>
    /// <returns>The reason when it cannot be opened; it is null after it is opened and closed normally. </returns>
    public static string? Show(ScriptSettingsEditRequest request, Window? owner)
    {
        if (!WebViewRuntime.IsAvailable)
            return "Microsoft Edge WebView2 runtime is not installed";
        new JsScriptHtmlSettingsWindow(request) { Owner = owner ?? Application.Current.MainWindow }.ShowDialog();
        return null;
    }

    /// <summary>
    /// Initialize WebView2: Turn off the capabilities that are not needed on the page, intercept all requests, and then open the entrance.
    /// </summary>
    private async Task InitializeWebViewAsync()
    {
        try
        {
            var provider = App.GetService<IWebViewEnvironmentProvider>()
                           ?? throw new InvalidOperationException("WebView2 environment entry has not been initialized yet");
            // If the download directory is not set, the download initiated by the page will be canceled; the http(s) link with target=_blank is handed over to the system browser
            await WebView.InitializeAsync(provider, WebViewProfiles.ScriptSettings, new WebViewOptions
            {
                ProcessCrashed = _ => ViewModel.ErrorMessage = "The web page process exited abnormally. Please close the window and reopen it."
            });

            var core = WebView.CoreWebView2;
            // Developer tools (F12) and reload (F5) facilitate author debugging; the page only interacts with BetterGI through requests and does not save form data.
            core.Settings.AreDevToolsEnabled = true;
            core.Settings.IsWebMessageEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.Profile.PreferredColorScheme = _isDarkTheme
                ? CoreWebView2PreferredColorScheme.Dark
                : CoreWebView2PreferredColorScheme.Light;

            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += OnWebResourceRequested;
            core.NavigationStarting += (_, e) => e.Cancel = !IsPageAddress(e.Uri);
            core.NavigationCompleted += OnNavigationCompleted;
            core.WindowCloseRequested += (_, _) => RequestClose();
            core.Navigate(_page.EntryUri.AbsoluteUri);
        }
        catch (Exception e)
        {
            // Closing the window before initialization is completed will also lead you here. At this time, the setting prompt has no effect.
            _logger.LogError(e, "Script settings page initialization failed: {Script}", _page.ScriptName);
            ViewModel.ErrorMessage = "Web page initialization failed:" + e.Message;
        }
    }

    /// <summary>
    /// The request from the host of this page is handed over to the processor; other addresses (external network, local service, etc.) will all return 403.
    /// </summary>
    private void OnWebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        try
        {
            var response = IsPageAddress(e.Request.Uri)
                ? _handler.Handle(e.Request.Method, Uri.UnescapeDataString(new Uri(e.Request.Uri).AbsolutePath),
                    e.Request.Content)
                : ScriptSettingsRequestHandler.Blocked;
            e.Response = WebView.CoreWebView2.Environment.CreateWebResourceResponse(
                new MemoryStream(response.Body), response.StatusCode, response.ReasonPhrase, response.Headers);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Script setting page request interception exception: {Script}", _page.ScriptName);
        }
    }

    /// <summary>
    /// When the entrance or site page fails to load, the reason is displayed; intercepted jumps are not considered failures and the page remains as is.
    /// </summary>
    private void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (e.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled)
            return;
        ViewModel.ErrorMessage = e.IsSuccess
            ? null
            : $"Page load failed (HTTP {e.HttpStatusCode}, {e.WebErrorStatus}). After modifying the page file, you can press F5 in the page to reload it.";
    }

    /// <summary>
    /// The page requests to close the window (window.close() or POST /__bgi/close). Defer closing until the end of the current WebView2 event to avoid releasing the WebView during the event.
    /// </summary>
    private void RequestClose() => Dispatcher.BeginInvoke(() =>
    {
        // window.close() and the close interface may arrive one after another, and are ignored when the window is closed.
        if (IsLoaded)
            Close();
    });

    /// <summary>
    /// Whether it is the address under the host of this setting page.
    /// </summary>
    private bool IsPageAddress(string address)
        => Uri.TryCreate(address, UriKind.Absolute, out var uri)
           && uri.Scheme == Uri.UriSchemeHttps
           && uri.Host.Equals(_page.HostName, StringComparison.OrdinalIgnoreCase);
}
