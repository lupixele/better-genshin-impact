using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using BetterGenshinImpact.Infrastructure.WebView;
using BetterGenshinImpact.Service.Guide;
using Microsoft.Extensions.Logging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.View.Controls.Guide;

/// <summary>
/// The host side of the floating window playback bridge: initializes the web page, injects page scripts, parses page messages, and executes playback commands (see sections 7.1 and 7.4 of the design document).
/// Only used in interface thread
/// </summary>
public sealed class GuidePlayerBridge : IGuidePlayer, IDisposable
{
    /// <summary>
    /// Page script resources are injected in order: first register the site adaptation, and then run the playback bridge
    /// </summary>
    private static readonly string[] ScriptResources =
    [
        "BetterGenshinImpact.Resources.JavaScript.guide-site-bilibili.js",
        "BetterGenshinImpact.Resources.JavaScript.guide-bridge.js",
    ];

    /// <summary>
    /// The content of the page script is only read once in the process.
    /// </summary>
    private static readonly Lazy<string[]> Scripts = new(() => Array.ConvertAll(ScriptResources, ReadResource));

    private readonly ILogger<GuidePlayerBridge> _logger;

    /// <summary>
    /// WebView2 environment entrance, obtain the floating small window environment during initialization
    /// </summary>
    private readonly IWebViewEnvironmentProvider _environmentProvider;

    /// <summary>
    /// Controls that host web pages
    /// </summary>
    private readonly WebView2CompositionControl _webView;

    /// <summary>
    /// Initialize the task and execute it only once
    /// </summary>
    private Task? _initialization;

    /// <summary>
    /// URL requested to be opened before initialization is completed
    /// </summary>
    private string? _pendingUrl;

    /// <summary>
    /// Web page zoom ratio
    /// </summary>
    private double _zoom = 1;

    /// <summary>
    /// released
    /// </summary>
    private bool _disposed;

    /// <param name="webView">Control that hosts the web page</param>
    /// <param name="environmentProvider">WebView2 environment entrance</param>
    /// <param name="logger">Log</param>
    public GuidePlayerBridge(WebView2CompositionControl webView, IWebViewEnvironmentProvider environmentProvider,
        ILogger<GuidePlayerBridge> logger)
    {
        _webView = webView;
        _environmentProvider = environmentProvider;
        _logger = logger;
    }

    /// <inheritdoc />
    public GuidePlayerState? State { get; private set; }

    /// <inheritdoc />
    public string? CurrentUrl => Core?.Source;

    /// <inheritdoc />
    public bool CanGoBack => Core?.CanGoBack ?? false;

    /// <inheritdoc />
    public bool IsMuted
    {
        get => Core?.IsMuted ?? false;
        set
        {
            if (Core is { } core)
            {
                core.IsMuted = value;
            }
        }
    }

    /// <inheritdoc />
    public event EventHandler<GuidePlayerState>? StateChanged;

    /// <inheritdoc />
    public event EventHandler<string>? SubtitleChanged;

    /// <inheritdoc />
    public event EventHandler<GuidePlayerEvent>? EventRaised;

    /// <summary>
    /// Initialized web page core, null if not initialized or released
    /// </summary>
    private CoreWebView2? Core => _disposed ? null : _webView.CoreWebView2;

    /// <summary>
    /// Start initialization (only executed once)
    /// </summary>
    public Task EnsureInitializedAsync() => _initialization ??= InitializeAsync();

    /// <summary>
    /// Initialize the web page with a floating small window environment: open a new window in a small window, reject downloads and permission requests, intercept external protocols, and inject page scripts
    /// </summary>
    private async Task InitializeAsync()
    {
        try
        {
            await _webView.InitializeAsync(_environmentProvider, WebViewProfiles.Guide, new WebViewOptions
            {
                NewWindowPolicy = WebViewNewWindowPolicy.NavigateInPlace,
                ProcessCrashed = OnProcessCrashed,
            });
            if (_disposed)
            {
                return;
            }

            var core = _webView.CoreWebView2;
            core.Settings.IsWebMessageEnabled = true;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.PermissionRequested += OnPermissionRequested;
            core.LaunchingExternalUriScheme += OnLaunchingExternalUriScheme;
            core.NavigationStarting += OnNavigationStarting;
            core.WebMessageReceived += OnWebMessageReceived;
            foreach (var script in Scripts.Value)
            {
                await core.AddScriptToExecuteOnDocumentCreatedAsync(script);
            }

            if (_disposed)
            {
                return;
            }

            _webView.ZoomFactor = _zoom;
            if (_pendingUrl is { } url)
            {
                _pendingUrl = null;
                core.Navigate(url);
            }
        }
        catch (Exception e) when (_disposed)
        {
            // If the small window is closed during the initialization process, WebView2 will end with E_ABORT
            _logger.LogDebug(e, "The floating window has been closed and the web page initialization has been cancelled.");
        }
        catch (Exception e)
        {
            _logger.LogError(e, "The floating window webpage failed to initialize");
            EventRaised?.Invoke(this, new GuidePlayerEvent(GuidePlayerEventKind.InitializeFailed, e.Message));
        }
    }

    /// <inheritdoc />
    public void Navigate(string url)
    {
        if (Core is { } core)
        {
            try
            {
                core.Navigate(url);
            }
            catch (ArgumentException e)
            {
                _logger.LogDebug(e, "Failed to open URL in floating window: {Url}", url);
            }

            return;
        }

        // The web page control is initialized after it is loaded (starts when the window is Loaded). After the initialization is completed, open this URL.
        _pendingUrl = url;
        if (_webView.IsLoaded)
        {
            _ = EnsureInitializedAsync();
        }
    }

    /// <inheritdoc />
    public void GoBack()
    {
        if (Core is { CanGoBack: true } core)
        {
            core.GoBack();
        }
    }

    /// <inheritdoc />
    public void Reload()
    {
        Core?.Reload();
    }

    /// <inheritdoc />
    public void SetZoom(double factor)
    {
        _zoom = factor;
        if (Core is not null)
        {
            _webView.ZoomFactor = factor;
        }
    }

    /// <inheritdoc />
    public async Task<GuideCommandResult> ExecuteAsync(GuidePlayerCommand command, double value = 0)
    {
        if (Core is not { } core)
        {
            return GuideCommandResult.NotReady;
        }

        // Parameters are first serialized into JSON and no strings are directly spelled into the script.
        var payload = JsonConvert.SerializeObject(new { cmd = CommandName(command), value });
        try
        {
            var json = await core.ExecuteScriptAsync($"window.__bgiGuide ? window.__bgiGuide.exec({payload}) : null");
            if (string.IsNullOrEmpty(json) || json == "null")
            {
                return GuideCommandResult.NotReady;
            }

            var result = JObject.Parse(json);
            return new GuideCommandResult(result.Value<bool?>("ok") ?? false, result.Value<string?>("reason"));
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ObjectDisposedException
                                      or System.Runtime.InteropServices.COMException)
        {
            _logger.LogDebug(e, "The floating window execution command {Command} failed", command);
            return new GuideCommandResult(false, "notReady");
        }
    }

    /// <summary>
    /// The page script name corresponding to the command
    /// </summary>
    private static string CommandName(GuidePlayerCommand command) => command switch
    {
        GuidePlayerCommand.Play => "play",
        GuidePlayerCommand.Pause => "pause",
        GuidePlayerCommand.Toggle => "toggle",
        GuidePlayerCommand.SeekBy => "seekBy",
        GuidePlayerCommand.SeekTo => "seekTo",
        GuidePlayerCommand.SetRate => "setRate",
        GuidePlayerCommand.SetVolume => "setVolume",
        GuidePlayerCommand.PrevEpisode => "prevEpisode",
        GuidePlayerCommand.NextEpisode => "nextEpisode",
        GuidePlayerCommand.SetImmersive => "setImmersive",
        GuidePlayerCommand.SetAutoSubtitle => "setAutoSubtitle",
        GuidePlayerCommand.SetPageSubtitleHidden => "setPageSubtitleHidden",
        GuidePlayerCommand.SetDanmaku => "setDanmaku",
        _ => "requestState",
    };

    /// <summary>
    /// Page message: only accepts three categories: state, subtitle, and event, and the values ​​are range checked.
    /// </summary>
    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        JObject message;
        try
        {
            message = JObject.Parse(e.WebMessageAsJson);
        }
        catch (JsonException)
        {
            return;
        }

        switch (message.Value<string?>("type"))
        {
            case "state":
                State = ParseState(message);
                StateChanged?.Invoke(this, State);
                break;
            case "subtitle":
                var text = message.Value<string?>("text") ?? string.Empty;
                SubtitleChanged?.Invoke(this, text.Length > 500 ? text[..500] : text);
                break;
            case "event":
                if (ParseEvent(message.Value<string?>("name")) is { } kind)
                {
                    EventRaised?.Invoke(this, new GuidePlayerEvent(kind));
                }

                break;
        }
    }

    /// <summary>
    /// Parse status messages
    /// </summary>
    private static GuidePlayerState ParseState(JObject message)
    {
        var href = Limit(message.Value<string?>("href"), 2048);
        var hasVideo = message.Value<bool?>("hasVideo") ?? false;
        var key = Limit(message.Value<string?>("videoKey"), 512);
        // Station B is identified by site adaptation; other websites are calculated by URL, consistent with the rules for collections and viewing records.
        if (hasVideo && (string.IsNullOrEmpty(key) || !key.StartsWith("bilibili:", StringComparison.Ordinal)))
        {
            key = GuideLinkResolver.GetVideoKey(href);
        }

        return new GuidePlayerState
        {
            Href = href,
            Title = Limit(message.Value<string?>("title"), 300),
            Site = Limit(message.Value<string?>("site"), 32),
            VideoKey = hasVideo || key?.StartsWith("bilibili:", StringComparison.Ordinal) == true ? key : null,
            HasVideo = hasVideo,
            Paused = message.Value<bool?>("paused") ?? true,
            CurrentTime = Number(message, "currentTime", 0, 1e7),
            Duration = Number(message, "duration", 0, 1e7),
            PlaybackRate = Number(message, "playbackRate", 0.05, 16, 1),
            Volume = Number(message, "volume", 0, 1, 1),
            VideoWidth = Number(message, "videoWidth", 0, 20000),
            VideoHeight = Number(message, "videoHeight", 0, 20000),
            Immersive = message.Value<bool?>("immersive") ?? false,
            EpisodeIndex = (int)Number(message, "episodeIndex", 0, 100000),
            EpisodeCount = (int)Number(message, "episodeCount", 0, 100000),
            HasPrevEpisode = message.Value<bool?>("hasPrev") ?? false,
            HasNextEpisode = message.Value<bool?>("hasNext") ?? false,
            Danmaku = message["danmaku"]?.Type == JTokenType.Boolean ? message.Value<bool>("danmaku") : null,
            ReceivedAt = Environment.TickCount64,
        };
    }

    /// <summary>
    /// Read the value and clamp it into the range. If it is missing or illegal, use the default value.
    /// </summary>
    private static double Number(JObject message, string name, double min, double max, double fallback = 0)
    {
        var token = message[name];
        if (token?.Type is not (JTokenType.Float or JTokenType.Integer))
        {
            return fallback;
        }

        var value = token.Value<double>();
        return double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
    }

    /// <summary>
    /// Truncate too long strings
    /// </summary>
    private static string Limit(string? value, int max) =>
        string.IsNullOrEmpty(value) ? string.Empty : value.Length > max ? value[..max] : value;

    /// <summary>
    /// The page event name is converted to event type, and unknown events are ignored.
    /// </summary>
    private static GuidePlayerEventKind? ParseEvent(string? name) => name switch
    {
        "ready" => GuidePlayerEventKind.Ready,
        "videoChanged" => GuidePlayerEventKind.VideoChanged,
        "ended" => GuidePlayerEventKind.Ended,
        "playRejected" => GuidePlayerEventKind.PlayRejected,
        "editFocus" => GuidePlayerEventKind.EditFocus,
        "editBlur" => GuidePlayerEventKind.EditBlur,
        "immersiveExited" => GuidePlayerEventKind.ImmersiveExited,
        _ => null,
    };

    /// <summary>
    /// Only http, https and blank page navigation are allowed, other protocols will be cancelled.
    /// </summary>
    private static void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https") && !e.Uri.StartsWith("about:", StringComparison.OrdinalIgnoreCase))
        {
            e.Cancel = true;
        }
    }

    /// <summary>
    /// The web page is canceled when trying to open bilibili:// and other client protocols.
    /// </summary>
    private static void OnLaunchingExternalUriScheme(object? sender, CoreWebView2LaunchingExternalUriSchemeEventArgs e)
    {
        e.Cancel = true;
    }

    /// <summary>
    /// Permissions for notifications, camera, microphone, reading clipboard, geolocation, etc. are all denied.
    /// </summary>
    private static void OnPermissionRequested(object? sender, CoreWebView2PermissionRequestedEventArgs e)
    {
        e.State = CoreWebView2PermissionState.Deny;
    }

    /// <summary>
    /// The web page process crashes repeatedly or the browser process exits
    /// </summary>
    private void OnProcessCrashed(CoreWebView2ProcessFailedKind kind)
    {
        EventRaised?.Invoke(this, new GuidePlayerEvent(kind == CoreWebView2ProcessFailedKind.BrowserProcessExited
            ? GuidePlayerEventKind.BrowserExited
            : GuidePlayerEventKind.Crashed));
    }

    /// <summary>
    /// Read embedded page script
    /// </summary>
    private static string ReadResource(string name)
    {
        using var stream = typeof(GuidePlayerBridge).Assembly.GetManifestResourceStream(name)
                           ?? throw new InvalidOperationException($"Embedded resource not found {name}");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    /// <summary>
    /// Release the web page, stop playing and end the web page process
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _webView.Dispose();
        }
        catch (Exception e)
        {
            _logger.LogDebug(e, "Failed to release the floating small window web page");
        }
    }
}
