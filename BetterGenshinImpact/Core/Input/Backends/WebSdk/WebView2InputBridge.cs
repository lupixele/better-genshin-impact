using Microsoft.Extensions.Logging;
using Microsoft.Web.WebView2.Core;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace BetterGenshinImpact.Core.Input.Backends.WebSdk;

/// <summary>
/// SDK call bridge based on WebView2: responsible for injecting SDK into the page, delivering calls to the page, and querying the SDK status.
/// <para>
/// The host only needs to call <see cref="InstallAsync"/>. This class does not hold the life cycle of WebView2 and is created and released by the host.
/// </para>
/// </summary>
public sealed class WebView2InputBridge : IWebInputBridge, IDisposable
{
    private const string RequestChannel = "bgi.input";
    private const string ErrorChannel = "bgi.input.error";
    private const string SdkResourceName = "BetterGenshinImpact.Resources.JavaScript.ys-input-inject.js";

    /// <summary>
    /// Minimum interval for similar warns to avoid flushing logs every time a key is pressed
    /// </summary>
    private const long WarnIntervalMs = 10_000;

    /// <summary>
    /// Page-side distribution script: Call functions on window.__ysInputInject serially in order of arrival, and only report on failure.
    /// Only takes effect in top-level documents: the injected script will also be executed in the sub-frame, and the sub-frame does not have chrome.webview
    /// </summary>
    private const string BootstrapScript = """
        (() => {
          if (window.top !== window || !window.chrome?.webview || window.__bgiInputBridge) return;
          window.__bgiInputBridge = true;
          let queue = Promise.resolve();
          window.chrome.webview.addEventListener("message", ({ data }) => {
            if (!data || data.channel !== "bgi.input") return;
            const { method, args = [] } = data;
            // 串行执行：tapKey、click 等是异步函数，并发执行会打乱按键顺序
            queue = queue
              .then(() => {
                const sdk = window.__ysInputInject;
                if (!sdk || !Object.hasOwn(sdk, method) || typeof sdk[method] !== "function") {
                  throw new Error(`unknown sdk method: ${method}`);
                }
                return sdk[method](...args);
              })
              .catch(e => window.chrome.webview.postMessage({
                channel: "bgi.input.error", method, error: String(e?.message ?? e)
              }));
          });
        })();
        """;

    /// <summary>
    /// Status query script: status() will throw an error when the SDK has not been injected or the page has not been loaded into the game, and will be converted into the error field.
    /// </summary>
    private const string StatusScript = """
        (() => {
          try {
            const s = window.__ysInputInject?.status();
            if (!s) return { error: "sdk not installed" };
            return { rtcDataChannelState: s.rtcDataChannelState ?? null, gameDataStarted: s.gameDataStarted ?? null };
          } catch (e) {
            return { error: String(e?.message ?? e) };
          }
        })()
        """;

    private static ILogger? _logger;
    private static string? _sdkScript;

    private readonly CoreWebView2 _core;
    private readonly Dispatcher _dispatcher;
    private long _lastPostWarnTicks = long.MinValue;
    private long _lastErrorWarnTicks = long.MinValue;
    private volatile bool _disposed;

    private WebView2InputBridge(CoreWebView2 core, Dispatcher dispatcher)
    {
        _core = core;
        _dispatcher = dispatcher;
        _core.WebMessageReceived += OnWebMessageReceived;
    }

    private static ILogger Logger => _logger ??= App.GetLogger<WebView2InputBridge>();

    /// <summary>
    /// Inject the SDK and distribution script (effective for every subsequent navigation), then return to the bridge.
    /// Must be called on the UI thread where CoreWebView2 resides, before first navigation
    /// </summary>
    public static async Task<WebView2InputBridge> InstallAsync(CoreWebView2 core)
    {
        ArgumentNullException.ThrowIfNull(core);
        var dispatcher = Dispatcher.CurrentDispatcher;

        // The SDK itself does not change, and the outer layer is only executed in the top-level document.
        await core.AddScriptToExecuteOnDocumentCreatedAsync($"if (window.top === window) {{\n{GetSdkScript()}\n}}");
        await core.AddScriptToExecuteOnDocumentCreatedAsync(BootstrapScript);
        return new WebView2InputBridge(core, dispatcher);
    }

    /// <summary>
    /// Deliver an SDK call without waiting for page execution. Can be called from any thread:
    /// Other threads are delivered to the UI thread via Dispatcher.BeginInvoke and executed in order with the same priority. The task thread does not block or deadlock with the UI thread waiting for the task;
    /// Delivered directly on the UI thread. Thrown when the bridge has been released <see cref="InvalidOperationException"/>
    /// </summary>
    public void Invoke(string method, params object[] args)
    {
        ArgumentException.ThrowIfNullOrEmpty(method);
        if (_disposed)
        {
            throw new InvalidOperationException("Yunyuanshen WebView2 input bridge has been released");
        }

        var json = JsonConvert.SerializeObject(new { channel = RequestChannel, method, args });
        if (_dispatcher.CheckAccess())
        {
            // UI thread direct delivery: ensure that releaseAll issued before the host is closed (during Closing) can be delivered before the page is destroyed
            Post(method, json);
        }
        else
        {
            _dispatcher.BeginInvoke(() => Post(method, json));
        }
    }

    /// <summary>
    /// Query SDK status. When called on the UI thread (the host's DispatcherTimer), other threads will be switched to the UI thread for execution.
    /// </summary>
    public async Task<WebSdkStatus> GetStatusAsync()
    {
        if (_disposed)
        {
            return new WebSdkStatus(null, null, "bridge disposed");
        }

        try
        {
            var json = _dispatcher.CheckAccess()
                ? await _core.ExecuteScriptAsync(StatusScript)
                : await _dispatcher.InvokeAsync(() => _core.ExecuteScriptAsync(StatusScript)).Task.Unwrap();
            var result = JToken.Parse(json) as JObject;
            return new WebSdkStatus(
                result?.Value<string>("rtcDataChannelState"),
                result?.Value<bool?>("gameDataStarted"),
                result?.Value<string>("error"));
        }
        catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException or JsonException
                                      or System.Runtime.InteropServices.COMException)
        {
            // The page is being navigated or WebView2 has been closed
            return new WebSdkStatus(null, null, e.Message);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _core.WebMessageReceived -= OnWebMessageReceived;
    }

    private void Post(string method, string json)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _core.PostWebMessageAsJson(json);
        }
        catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException
                                      or System.Runtime.InteropServices.COMException)
        {
            // The page is closed or being navigated. The caller has returned and can only be recorded
            if (ShouldWarn(ref _lastPostWarnTicks))
            {
                Logger.LogWarning("Yuanyuanshen SDK call delivery failed: {Method}, {Error}", method, e.Message);
            }
        }
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        JObject message;
        try
        {
            message = JObject.Parse(e.WebMessageAsJson);
        }
        catch (JsonException)
        {
            // Messages that are not JSON objects have nothing to do with this bridge
            return;
        }

        if (!string.Equals(message.Value<string>("channel"), ErrorChannel, StringComparison.Ordinal))
        {
            return;
        }

        // Page disconnection is detected by the host's status polling. Only call errors are recorded here.
        if (ShouldWarn(ref _lastErrorWarnTicks))
        {
            Logger.LogWarning("Yuanyuanshen SDK call failed: {Method}, {Error}",
                message.Value<string>("method") ?? string.Empty,
                message.Value<string>("error") ?? "unknown error");
        }
    }

    private static bool ShouldWarn(ref long lastTicks)
    {
        var now = Environment.TickCount64;
        var last = Interlocked.Read(ref lastTicks);
        if (last != long.MinValue && now - last < WarnIntervalMs)
        {
            return false;
        }

        Interlocked.Exchange(ref lastTicks, now);
        return true;
    }

    private static string GetSdkScript()
    {
        if (_sdkScript != null)
        {
            return _sdkScript;
        }

        using var stream = typeof(WebView2InputBridge).Assembly.GetManifestResourceStream(SdkResourceName)
                           ?? throw new InvalidOperationException($"Embedded resource not found {SdkResourceName}");
        using var reader = new StreamReader(stream);
        return _sdkScript = reader.ReadToEnd();
    }
}

/// <summary>
/// State snapshot of Pages SDK
/// </summary>
/// <param name="RtcDataChannelState">RTC data channel status, input can be sent to the cloud only when open </param>
/// <param name="GameDataStarted">Whether the game data channel has started, that is, the game screen has been entered</param>
/// <param name="Error">The reason why the SDK is not injected, the page is not loaded into the game or the query fails</param>
public sealed record WebSdkStatus(string? RtcDataChannelState, bool? GameDataStarted, string? Error)
{
    public bool IsReady => RtcDataChannelState == "open" && GameDataStarted == true;
}
