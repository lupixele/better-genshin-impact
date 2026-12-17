using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using Vanara.PInvoke;
using static Vanara.PInvoke.User32;
using BetterGenshinImpact.Core.Script.Dependence;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Infrastructure.WebView;
using Microsoft.Extensions.Logging;
using Microsoft.Web.WebView2.Core;
using Wpf.Ui.Violeta.Controls;

namespace BetterGenshinImpact.View;

/// <summary>
/// HTML mask window
/// </summary>
public partial class HtmlMaskWindow : Window
{
    private static readonly ConcurrentDictionary<string, HtmlMaskWindow> _windows = new();
    private const int MaxWindows = 5;

    private readonly string _id;
    private readonly string _workDir;
    private readonly string? _virtualHostName;
    private readonly string _pageUrl;
    private bool _navigationCompleted;
    private bool _styleCaptured;
    private int _originalStyle;
    private volatile bool _isClickThrough = true;
    private bool _isClosing;
    private Task? _initializationTask;
    private readonly System.Windows.Media.SolidColorBrush _backgroundBrush = new();

    /// <summary>
    /// Window unique identifier
    /// </summary>
    public string MaskId => _id;

    /// <summary>
    /// Whether you are currently in click-through mode
    /// </summary>
    public bool IsClickThrough => _isClickThrough;

    private HtmlMaskWindow(string url, string? id, string workDir)
    {
        _id = id ?? Guid.NewGuid().ToString("N");
        _workDir = Path.GetFullPath(workDir);

        var scriptName = Path.GetFileName(Path.TrimEndingDirectorySeparator(_workDir));
        var scriptKey = CreateScriptKey(scriptName);

        if (Uri.TryCreate(url, UriKind.Absolute, out var pageUri) && pageUri.IsFile)
        {
            _virtualHostName = $"hm-{scriptKey}.bettergi.local";
            _pageUrl = CreateVirtualPageUrl(pageUri, _workDir, _virtualHostName);
        }
        else
        {
            _pageUrl = url;
        }

        InitializeComponent();
        ClickThroughBorder.Background = _backgroundBrush;
        Loaded += OnLoaded;
        Closing += (_, _) => _isClosing = true;
    }

    private static string CreateScriptKey(string scriptName)
    {
        var normalizedName = scriptName.ToUpperInvariant();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalizedName));
        return Convert.ToHexString(hash.AsSpan(0, 4)).ToLowerInvariant();
    }

    private static string CreateVirtualPageUrl(Uri fileUri, string workDir, string virtualHostName)
    {
        var pagePath = Path.GetFullPath(fileUri.LocalPath);
        var relativePath = Path.GetRelativePath(workDir, pagePath);

        if (Path.IsPathRooted(relativePath)
            || relativePath.Equals("..", StringComparison.Ordinal)
            || relativePath.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
            || relativePath.StartsWith($"..{Path.AltDirectorySeparatorChar}", StringComparison.Ordinal))
        {
            throw new ArgumentException($"HTML page path out-of-bounds access: {fileUri}", nameof(fileUri));
        }

        var escapedPath = string.Join('/', relativePath
            .Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries)
            .Select(Uri.EscapeDataString));

        var uriBuilder = new UriBuilder(Uri.UriSchemeHttps, virtualHostName)
        {
            Path = $"/{escapedPath}",
            Query = fileUri.Query.TrimStart('?'),
            Fragment = fileUri.Fragment.TrimStart('#')
        };
        return uriBuilder.Uri.AbsoluteUri;
    }

    #region 静态窗口管理

    /// <summary>
    /// Show HTML mask window
    /// </summary>
    public static string Show(string url, string? id, string workDir)
    {
        // Check the runtime before creating a window, prompt the user if missing and have the script receive an explicit error
        if (!WebViewRuntime.IsAvailable)
        {
            TaskControl.Logger.LogWarning("Cannot open HTML mask without Microsoft Edge WebView2 runtime installed");
            Application.Current.Dispatcher.Invoke(() =>
                Toast.Warning("Script mask requires Microsoft Edge WebView2 runtime, please install and try again"));
            throw new InvalidOperationException("Cannot open HTML mask without Microsoft Edge WebView2 runtime installed");
        }

        return Application.Current.Dispatcher.Invoke(() =>
        {
            // When specifying the ID, close the existing window first
            if (id != null && _windows.TryGetValue(id, out var existing))
            {
                existing.Close();
            }

            if (_windows.Count >= MaxWindows)
            {
                throw new InvalidOperationException($"A maximum of {MaxWindows} HTML mask windows can be opened at the same time");
            }

            var window = new HtmlMaskWindow(url, id, workDir);
            string wid = window.MaskId;
            _windows[wid] = window;
            window.Closed += (_, _) =>
            {
                _windows.TryRemove(wid, out _);
                window.DisposeWebView();
            };
            window.Show();
            return wid;
        });
    }

    /// <summary>
    /// Close the specified window
    /// </summary>
    public static bool Close(string id)
    {
        if (_windows.TryGetValue(id, out var window))
        {
            window.Dispatcher.Invoke(() => window.Close());
            return true;
        }
        return false;
    }

    /// <summary>
    /// Reloads the specified window. No additional operations are required while the window is still being initialized, and the latest page content will be read after the initialization is complete.
    /// </summary>
    public static bool Reload(string id)
    {
        if (!_windows.TryGetValue(id, out var window))
        {
            return false;
        }

        return window.Dispatcher.Invoke(window.ReloadCore);
    }

    /// <summary>
    /// Close all windows
    /// </summary>
    public static void CloseAll()
    {
        foreach (var kvp in _windows)
        {
            kvp.Value.Dispatcher.Invoke(() => kvp.Value.Close());
        }
    }

    /// <summary>
    /// Hide all windows (keep alive, don't close)
    /// </summary>
    public static void HideAll()
    {
        foreach (var kvp in _windows)
        {
            kvp.Value.Dispatcher.Invoke(() => kvp.Value.Hide());
        }
    }

    /// <summary>
    /// show all windows
    /// </summary>
    public static void ShowAll()
    {
        foreach (var kvp in _windows)
        {
            kvp.Value.Dispatcher.Invoke(() =>
            {
                kvp.Value.Show();
                kvp.Value.UpdatePosition();
            });
        }
    }

    /// <summary>
    /// Synchronize all window positions
    /// </summary>
    public static void UpdateAllPositions()
    {
        foreach (var kvp in _windows)
        {
            kvp.Value.UpdatePosition();
        }
    }

    /// <summary>
    /// Get all window IDs
    /// </summary>
    public static string[] GetWindowIds()
    {
        return _windows.Keys.ToArray();
    }

    /// <summary>
    /// Does the window exist?
    /// </summary>
    public static bool Exists(string id)
    {
        return _windows.ContainsKey(id);
    }

    /// <summary>
    /// Get the window instance, throw an exception if it does not exist
    /// </summary>
    /// <param name="windowId">Window ID</param>
    /// <returns>Window instance</returns>
    private static HtmlMaskWindow GetWindowOrThrow(string windowId)
    {
        if (_windows.TryGetValue(windowId, out var window))
            return window;
        throw new InvalidOperationException($"HTML mask window does not exist or is closed: {windowId}");
    }

    /// <summary>
    /// Set the click-through mode of the specified window
    /// </summary>
    /// <param name="windowId">Window ID</param>
    /// <param name="enabled">true=Click to penetrate, false=Interactive </param>
    public static void SetClickThrough(string windowId, bool enabled)
    {
        GetWindowOrThrow(windowId).SetClickThroughMode(enabled);
    }

    /// <summary>
    /// Get the click penetration status of the specified window
    /// </summary>
    /// <param name="windowId">Window ID</param>
    /// <returns>Click penetration status</returns>
    public static bool GetClickThrough(string windowId)
    {
        return GetWindowOrThrow(windowId).IsClickThrough;
    }

    /// <summary>
    /// Atomicly switches the clickthrough mode of the specified window
    /// </summary>
    /// <param name="windowId">Window ID</param>
    public static void ToggleClickThrough(string windowId)
    {
        GetWindowOrThrow(windowId).ToggleClickThroughCore();
    }

    /// <summary>
    /// The notification window refreshes the messages to be pushed
    /// </summary>
    internal static void NotifyFlush(string windowId)
    {
        if (!_windows.TryGetValue(windowId, out var window)) return;
        window.Dispatcher.BeginInvoke(() =>
        {
            try
            {
                // The page has not been loaded yet, the message remains in the queue and is pushed uniformly by NavigationCompleted.
                if (!window._navigationCompleted) return;
                if (window.WebView.CoreWebView2 == null) return;
                HtmlMask.FlushPendingMessages(windowId, json =>
                {
                    window.WebView.CoreWebView2.PostWebMessageAsString(json);
                });
            }
            catch (ObjectDisposedException)
            {
                // WebView has been released, ignore this message push
            }
            catch (Exception ex)
            {
                TaskControl.Logger.LogDebug(ex, "HTML mask window message push exception");
            }
        });
    }

    #endregion

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        SetClickThrough(true);
        UpdatePosition();

        if (_initializationTask != null)
        {
            return;
        }

        _initializationTask = InitializeAsync();
        await _initializationTask;
    }

    private async Task InitializeAsync()
    {
        try
        {
            // The environment and Profile are managed uniformly by the environment entrance (HtmlMask Profile of Data/WebView2/App) and are isolated from other web pages;
            // Mask pages do not allow opening of new windows and downloads
            var provider = App.GetService<IWebViewEnvironmentProvider>()
                           ?? throw new InvalidOperationException("WebView2 environment entry has not been initialized yet");
            await WebView.InitializeAsync(provider, WebViewProfiles.HtmlMask, new WebViewOptions { NewWindowPolicy = WebViewNewWindowPolicy.Reject });
            if (_isClosing) return;

            WebView.DefaultBackgroundColor = System.Drawing.Color.Transparent;
            WebView.CoreWebView2.Settings.AreDefaultScriptDialogsEnabled = false;
            WebView.CoreWebView2.Settings.IsScriptEnabled = true;
            WebView.CoreWebView2.Settings.IsWebMessageEnabled = true;

            if (_virtualHostName != null)
            {
                WebView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                    _virtualHostName,
                    _workDir,
                    CoreWebView2HostResourceAccessKind.Deny);
            }

            // Intercept network requests and only allow registered domain names
            WebView.CoreWebView2.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            WebView.CoreWebView2.WebResourceRequested += OnWebResourceRequested;

            // Inject helper JS to provide window.htmlMask.request / onMessage API
            await WebView.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(@"
                window.htmlMask = {
                    _callbacks: {},
                    _seq: 0,
                    request: function(url, data) {
                        return new Promise(function(resolve, reject) {
                            var id = '__req_' + (++window.htmlMask._seq);
                            window.htmlMask._callbacks[id] = { resolve: resolve, reject: reject };
                            window.chrome.webview.postMessage(JSON.stringify({
                                url: url,
                                data: data || {},
                                requestId: id
                            }));
                        });
                    },
                    onMessage: null,
                    _dispatch: function(raw) {
                        try {
                            var msg = JSON.parse(raw);
                            if (msg.requestId && window.htmlMask._callbacks[msg.requestId]) {
                                window.htmlMask._callbacks[msg.requestId].resolve(msg);
                                delete window.htmlMask._callbacks[msg.requestId];
                            } else if (window.htmlMask.onMessage) {
                                var result = window.htmlMask.onMessage(msg);
                                if (msg.requestId && result !== undefined) {
                                    Promise.resolve(result).then(function(data) {
                                        window.chrome.webview.postMessage(JSON.stringify({
                                            requestId: msg.requestId,
                                            url: '/__response__',
                                            data: data
                                        }));
                                    });
                                }
                            }
                        } catch(e) {
                            if (window.htmlMask.onMessage) window.htmlMask.onMessage(raw);
                        }
                    }
                };
                window.chrome.webview.addEventListener('message', function(e) {
                    window.htmlMask._dispatch(e.data);
                });
            ");
            if (_isClosing) return;

            // Listen to messages sent by HTML and parse url + data + requestId
            WebView.CoreWebView2.WebMessageReceived += (_, e) =>
            {
                try
                {
                    string raw = e.TryGetWebMessageAsString();
                    string messageUrl = "";
                    string data = raw;
                    string? requestId = null;

                    try
                    {
                        using var doc = JsonDocument.Parse(raw);
                        var root = doc.RootElement;
                        if (root.TryGetProperty("url", out var ep))
                        {
                            messageUrl = ep.GetString() ?? "";
                            data = root.TryGetProperty("data", out var d) ? d.GetRawText() : "{}";
                        }
                        if (root.TryGetProperty("requestId", out var rid))
                        {
                            requestId = rid.GetString();
                        }
                    }
                    catch { }

                    HtmlMask.SendFromHtml(_id, messageUrl, data, requestId);
                }
                catch { }
            };

            // After the page is loaded, push the message to be sent in the queue
            WebView.CoreWebView2.NavigationStarting += (_, _) =>
            {
                _navigationCompleted = false;
            };
            WebView.CoreWebView2.NavigationCompleted += (_, _) =>
            {
                _navigationCompleted = true;
                HtmlMask.FlushPendingMessages(_id, json =>
                {
                    WebView.CoreWebView2.PostWebMessageAsString(json);
                });
            };

            if (!string.IsNullOrEmpty(_pageUrl))
            {
                WebView.Source = new Uri(_pageUrl);
            }
        }
        catch (Exception e) when (_isClosing)
        {
            // Closing the window will destroy the host handle of WebView2, and the unfinished initialization will end with E_ABORT.
            TaskControl.Logger.LogDebug(e, "HTML mask window closed, WebView2 initialization canceled");
        }
        catch (Exception e)
        {
            TaskControl.Logger.LogError(e, "WebView2 initialization failed");
            // Tell the user why the mask does not appear and no longer close silently
            Toast.Error($"Script mask web page initialization failed: {e.Message}");
            if (!_isClosing)
            {
                Close();
            }
        }
    }

    private bool ReloadCore()
    {
        if (_isClosing)
        {
            return false;
        }

        try
        {
            // When initialization is not complete, the first navigation will directly read the latest content on the disk.
            if (WebView.CoreWebView2 == null)
            {
                return true;
            }

            _navigationCompleted = false;
            WebView.CoreWebView2.Reload();
            return true;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
    }

    /// <summary>
    /// Intercept network requests and only allow file://, data:// and registered domain names
    /// </summary>
    private void OnWebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        try
        {
            var uri = new Uri(e.Request.Uri);

            // Allow data URIs
            if (uri.Scheme == "data") return;

            // The virtual host only maps the current script directory, allowing the page and its relative resources to load normally
            if (_virtualHostName != null
                && uri.Scheme == Uri.UriSchemeHttps
                && uri.Host.Equals(_virtualHostName, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            // Local file: must be in the script directory
            if (uri.Scheme == "file")
            {
                var localPath = uri.LocalPath;
                var fullDir = Path.GetFullPath(_workDir);
                var fullFile = Path.GetFullPath(localPath);
                if (fullFile.StartsWith(fullDir, StringComparison.OrdinalIgnoreCase)) return;
                TaskControl.Logger.LogWarning("Block HTML mask skip-level file access: {Uri}", e.Request.Uri);
                e.Response = WebView.CoreWebView2.Environment.CreateWebResourceResponse(null, 403, "Blocked", "");
                return;
            }

            // Allow only initial navigation of the page itself
            if (string.Equals(uri.AbsoluteUri, _pageUrl, StringComparison.OrdinalIgnoreCase)) return;

            // HTTP/HTTPS requests: Use exactly the same permission verification as JS scripts
            var currentProject = RunnerContext.Instance.CurrentScriptProject;
            if (currentProject?.AllowJsHTTP != true)
            {
                TaskControl.Logger.LogWarning("JS HTTP permission is not enabled, intercepting HTML mask network requests: {Uri}", e.Request.Uri);
                e.Response = WebView.CoreWebView2.Environment.CreateWebResourceResponse(null, 403, "Blocked", "");
                return;
            }

            var allowedUrls = currentProject?.Project?.Manifest.HttpAllowedUrls ?? [];
            if (allowedUrls.Length == 0)
            {
                TaskControl.Logger.LogWarning("http_allowed_urls is not configured, intercepting HTML mask network requests: {Uri}", e.Request.Uri);
                e.Response = WebView.CoreWebView2.Environment.CreateWebResourceResponse(null, 403, "Blocked", "");
                return;
            }

            if (allowedUrls.Any(allowedUrl =>
            {
                var pattern = "^" + Regex.Escape(allowedUrl).Replace("\\*", ".*") + "$";
                return Regex.IsMatch(e.Request.Uri, pattern, RegexOptions.IgnoreCase);
            })) return;

            TaskControl.Logger.LogWarning("URL is not in the allowed list, intercepting HTML mask network request: {Uri}", e.Request.Uri);
            e.Response = WebView.CoreWebView2.Environment.CreateWebResourceResponse(null, 403, "Blocked", "");
        }
        catch (Exception ex)
        {
            TaskControl.Logger.LogWarning(ex, "HTML mask resource request interception exception");
        }
    }

    /// <summary>
    /// The game window handle of the current running environment, which is 0 when the screenshot is not started.
    /// This window is created by the script through the static entry <see cref="Show"/> without going through DI, so the process-level GameRuntimeService is obtained from the container; it is read every time and is not cached
    /// </summary>
    private static nint CurrentGameHandle => App.GetService<GameRuntimeService>()?.Current?.Window.Handle ?? 0;

    /// <summary>
    /// Update window position
    /// </summary>
    public void UpdatePosition()
    {
        try
        {
            // When the screenshot is not started, there is no game window and positioning is skipped (the last handle is not used)
            var gameHandle = CurrentGameHandle;
            if (gameHandle == IntPtr.Zero) return;

            var currentRect = SystemControl.GetCaptureRect(gameHandle);
            if (currentRect.Width <= 0 || currentRect.Height <= 0) return;

            var dpiScale = DpiHelper.GetScale(gameHandle);
            Dispatcher.Invoke(() =>
            {
                Left = currentRect.Left / dpiScale.X;
                Top = currentRect.Top / dpiScale.Y;
                Width = currentRect.Width / dpiScale.X;
                Height = currentRect.Height / dpiScale.Y;
            });
        }
        catch (Exception ex)
        {
            TaskControl.Logger.LogDebug(ex, "HTML mask window position update failed");
        }
    }

    /// <summary>
    /// Set click through mode
    /// </summary>
    /// <param name="enabled">true=Click to penetrate, false=Interactive </param>
    private void SetClickThrough(bool enabled)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        if (!_styleCaptured)
        {
            _originalStyle = (int)GetWindowLong(hwnd, WindowLongFlags.GWL_EXSTYLE);
            _styleCaptured = true;
        }

        int newStyle = enabled
            ? (_originalStyle | (int)User32.WindowStylesEx.WS_EX_TRANSPARENT | (int)User32.WindowStylesEx.WS_EX_LAYERED)
            : _originalStyle;

        User32.SetWindowLong(hwnd, WindowLongFlags.GWL_EXSTYLE, (IntPtr)newStyle);
        _isClickThrough = enabled;

        SetBackgroundOpacity(!enabled);

        if (!enabled)
        {
            // Disable penetration: Activate the mask window to ensure keyboard and mouse focus
            try
            {
                User32.SetForegroundWindow(hwnd);
                User32.BringWindowToTop(hwnd);
                Dispatcher.Invoke(() => Activate());
            }
            catch (Exception ex)
            {
                TaskControl.Logger.LogDebug(ex, "HTML mask window activation failed");
            }
        }
        else
        {
            // Turn on penetration: return focus to the game window
            try
            {
                var gameHandle = CurrentGameHandle;
                if (gameHandle != IntPtr.Zero)
                {
                    SystemControl.FocusWindow(gameHandle);
                }
            }
            catch (Exception ex)
            {
                TaskControl.Logger.LogDebug(ex, "HTML mask restore game focus failed");
            }
        }
    }

    /// <summary>
    /// Set background transparency
    /// </summary>
    /// <param name="isInteractive">Whether it is in interactive mode</param>
    private void SetBackgroundOpacity(bool isInteractive)
    {
        _backgroundBrush.Color = isInteractive
            ? System.Windows.Media.Color.FromArgb(1, 0, 0, 0)
            : System.Windows.Media.Color.FromArgb(0, 0, 0, 0);
    }

    /// <summary>
    /// Set click through mode
    /// </summary>
    /// <param name="enabled">true=Click to penetrate, false=Interactive </param>
    public void SetClickThroughMode(bool enabled)
    {
        Dispatcher.Invoke(() => SetClickThrough(enabled));
    }

    /// <summary>
    /// Switch click penetration mode
    /// </summary>
    private void ToggleClickThroughCore()
    {
        Dispatcher.Invoke(() => SetClickThrough(!_isClickThrough));
    }

    /// <summary>
    /// Release WebView2 resources and stop media playback
    /// </summary>
    private void DisposeWebView()
    {
        try
        {
            WebView.Dispose();
        }
        catch { }
    }
}
