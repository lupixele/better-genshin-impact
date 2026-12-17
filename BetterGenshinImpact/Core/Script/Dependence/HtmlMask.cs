using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Script.Utils;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.View;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Core.Script.Dependence;

/// <summary>
/// HTML mask layer - JS script dependent class
/// Provide window management and message communication functions
/// </summary>
public class HtmlMask : IDisposable
{
    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    /// <summary>
    /// Communication message structure
    /// </summary>
    public class Message
    {
        public string Url { get; set; } = "";
        public JsonElement? Data { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? RequestId { get; set; }
    }

    /// <summary>
    /// Script to HTML queue to be pushed
    /// </summary>
    private static readonly ConcurrentDictionary<string, ConcurrentQueue<Message>> _toHtmlQueues = new();

    /// <summary>
    /// HTML to script message queue
    /// </summary>
    private static readonly ConcurrentDictionary<string, ConcurrentQueue<Message>> _fromHtmlQueues = new();

    /// <summary>
    /// Wait handle for JS to HTML requests, used for request-response matching
    /// </summary>
    private static readonly ConcurrentDictionary<string, TaskCompletionSource<string>> _jsPendingRequests = new();

    /// <summary>
    /// The mapping from requestId to windowId is used to cancel the corresponding pending request when the window is closed.
    /// </summary>
    private static readonly ConcurrentDictionary<string, string> _requestWindowMap = new();

    private readonly string _workDir;
    private readonly List<string> _openedWindows = [];
    private readonly object _openedWindowsLock = new();
    private bool _disposed;

    public HtmlMask(string workDir)
    {
        _workDir = workDir;
    }

    #region 窗口管理

    /// <summary>
    /// Show HTML mask window
    /// </summary>
    public string Show(string url, string? id = null)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(url))
                throw new ArgumentException("URL cannot be empty");

            string finalUrl;

            if (url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                finalUrl = url;
            }
            else
            {
                // Disable file:// absolute paths, only allow relative paths in the script directory
                string absPath = ScriptUtils.NormalizePath(_workDir, url);
                finalUrl = new Uri(absPath).AbsoluteUri;
            }

            string windowId = HtmlMaskWindow.Show(finalUrl, id, _workDir);

            _toHtmlQueues[windowId] = new ConcurrentQueue<Message>();
            _fromHtmlQueues[windowId] = new ConcurrentQueue<Message>();
            lock (_openedWindowsLock) { _openedWindows.Add(windowId); }

            return windowId;
        }
        catch (Exception ex)
        {
            TaskControl.Logger.LogError(ex, "Failed to open HTML mask: {Url}", url);
            throw;
        }
    }

    /// <summary>
    /// Close the specified window
    /// </summary>
    public bool Close(string id)
    {
        lock (_openedWindowsLock) { _openedWindows.Remove(id); }
        CleanupQueues(id);
        return HtmlMaskWindow.Close(id);
    }

    /// <summary>
    /// Close all windows opened by this instance
    /// </summary>
    public void CloseAll()
    {
        List<string> windows;
        lock (_openedWindowsLock)
        {
            windows = [.. _openedWindows];
            _openedWindows.Clear();
        }
        foreach (var windowId in windows)
        {
            CleanupQueues(windowId);
            HtmlMaskWindow.Close(windowId);
        }
    }

    /// <summary>
    /// Get all window IDs
    /// </summary>
    public string[] GetWindowIds() => HtmlMaskWindow.GetWindowIds();

    /// <summary>
    /// Does the window exist?
    /// </summary>
    public bool Exists(string id) => HtmlMaskWindow.Exists(id);

    /// <summary>
    /// Set the click-through mode of the window
    /// </summary>
    /// <param name="windowId">Window ID</param>
    /// <param name="enabled">true=Click to penetrate, false=Interactive </param>
    public void SetClickThrough(string windowId, bool enabled)
    {
        HtmlMaskWindow.SetClickThrough(windowId, enabled);
    }

    /// <summary>
    /// Get the click penetration status of the window
    /// </summary>
    /// <param name="windowId">Window ID</param>
    /// <returns>true=Click to penetrate, false=Interactive </returns>
    public bool GetClickThrough(string windowId)
    {
        return HtmlMaskWindow.GetClickThrough(windowId);
    }

    /// <summary>
    /// Switch the click-through mode of the window
    /// </summary>
    /// <param name="windowId">Window ID</param>
    public void ToggleClickThrough(string windowId)
    {
        HtmlMaskWindow.ToggleClickThrough(windowId);
    }

    #endregion

    #region 消息通信

    /// <summary>
    /// Send message to HTML (one-way push)
    /// </summary>
    public void Send(string windowId, string url, string jsonData)
    {
        if (!HtmlMaskWindow.Exists(windowId) || !_toHtmlQueues.TryGetValue(windowId, out var queue))
            throw new InvalidOperationException($"HTML mask window does not exist or is closed: {windowId}");

        queue.Enqueue(new Message
        {
            Url = url,
            Data = ParseData(jsonData)
        });

        HtmlMaskWindow.NotifyFlush(windowId);
    }

    /// <summary>
    /// Respond to requests made by HTML pages through window.htmlMask.request(...).
    /// </summary>
    /// <param name="windowId">HTML mask window ID. </param>
    /// <param name="requestId"> Obtained from the requestId field of the message returned by Receive/Poll/PollAll and cannot be generated by the script itself. </param>
    /// <param name="jsonData">Response data must be a legal JSON string. </param>
    public void Respond(string windowId, string requestId, string jsonData)
    {
        if (string.IsNullOrWhiteSpace(requestId))
            throw new ArgumentException("requestId cannot be empty", nameof(requestId));

        if (!HtmlMaskWindow.Exists(windowId) || !_toHtmlQueues.TryGetValue(windowId, out var queue))
            throw new InvalidOperationException($"HTML mask window does not exist or is closed: {windowId}");

        queue.Enqueue(new Message
        {
            Url = "/__response__",
            Data = ParseData(jsonData),
            RequestId = requestId
        });

        HtmlMaskWindow.NotifyFlush(windowId);
    }
    
    /// <summary>
    /// Send request to HTML and wait for response
    /// </summary>
    /// <param name="windowId">Target window ID</param>
    /// <param name="url">Interface path</param>
    /// <param name="jsonData">JSON data</param>
    /// <param name="timeoutMs">Timeout milliseconds, 0 means infinite waiting </param>
    public async Task<string?> Request(string windowId, string url, string jsonData, int timeoutMs = 0)
    {
        var requestId = Guid.NewGuid().ToString("N");
        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        _jsPendingRequests[requestId] = tcs;
        _requestWindowMap[requestId] = windowId;

        try
        {
            if (!HtmlMaskWindow.Exists(windowId) || !_toHtmlQueues.TryGetValue(windowId, out var queue))
                throw new InvalidOperationException($"HTML mask window does not exist or is closed: {windowId}");

            queue.Enqueue(new Message
            {
                Url = url,
                Data = ParseData(jsonData),
                RequestId = requestId
            });

            HtmlMaskWindow.NotifyFlush(windowId);

            if (timeoutMs > 0)
            {
                using var cts = new System.Threading.CancellationTokenSource(timeoutMs);
                await using var registration = cts.Token.Register(() =>
                {
                    if (_jsPendingRequests.TryRemove(requestId, out var pending))
                        pending.TrySetResult(null!);
                });
                return await tcs.Task;
            }

            return await tcs.Task;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        finally
        {
            _jsPendingRequests.TryRemove(requestId, out _);
            _requestWindowMap.TryRemove(requestId, out _);
        }
    }

    /// <summary>
    /// Waiting to receive a message from HTML
    /// </summary>
    /// <param name="windowId">Window ID</param>
    /// <param name="timeoutMs">Timeout milliseconds, 0 means infinite waiting </param>
    public async Task<string?> Receive(string windowId, int timeoutMs = 0)
    {
        if (!_fromHtmlQueues.TryGetValue(windowId, out var queue))
            return null;

        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            if (queue.TryDequeue(out var message))
                return JsonSerializer.Serialize(message, _jsonOptions);

            if (_disposed || !_fromHtmlQueues.ContainsKey(windowId) || !HtmlMaskWindow.Exists(windowId))
                return null;

            if (timeoutMs > 0 && sw.ElapsedMilliseconds > timeoutMs)
                return null;

            await Task.Delay(50);
        }
    }

    /// <summary>
    /// Polling for messages from HTML (non-blocking)
    /// </summary>
    public string? Poll(string windowId)
    {
        if (_fromHtmlQueues.TryGetValue(windowId, out var queue) &&
            queue.TryDequeue(out var message))
        {
            return JsonSerializer.Serialize(message, _jsonOptions);
        }
        return null;
    }

    /// <summary>
    /// Get all messages from HTML in batch
    /// </summary>
    public string PollAll(string windowId)
    {
        var messages = new List<Message>();
        if (_fromHtmlQueues.TryGetValue(windowId, out var queue))
        {
            while (queue.TryDequeue(out var message))
            {
                messages.Add(message);
            }
        }
        return JsonSerializer.Serialize(messages, _jsonOptions);
    }

    #endregion

    #region 内部方法

    /// <summary>
    /// Send messages in the queue to be pushed one by one through callbacks
    /// </summary>
    internal static void FlushPendingMessages(string windowId, Action<string> postAction)
    {
        if (_toHtmlQueues.TryGetValue(windowId, out var queue))
        {
            while (queue.TryDequeue(out var msg))
            {
                postAction(JsonSerializer.Serialize(msg, _jsonOptions));
            }
        }
    }

    /// <summary>
    /// The message sent from the HTML side is queued. If it is a response to a JS request, it is resolved directly.
    /// </summary>
    internal static void SendFromHtml(string windowId, string url, string data, string? requestId = null)
    {
        // Match the pending request on the JS side
        if (requestId != null && _jsPendingRequests.TryRemove(requestId, out var tcs))
        {
            var parsed = ParseData(data);
            tcs.TrySetResult(parsed != null ? parsed.Value.GetRawText() : "null");
            return;
        }

        // Ordinary messages are added to the queue
        if (_fromHtmlQueues.TryGetValue(windowId, out var queue))
        {
            queue.Enqueue(new Message
            {
                Url = url,
                Data = ParseData(data),
                RequestId = requestId
            });
        }
    }

    private static JsonElement? ParseData(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.Clone();
        }
        catch
        {
            // Not legal JSON, wrapped as plain text
            return JsonSerializer.SerializeToElement(json, _jsonOptions);
        }
    }

    private static void CleanupQueues(string windowId)
    {
        _toHtmlQueues.TryRemove(windowId, out _);
        _fromHtmlQueues.TryRemove(windowId, out _);

        // Cancel the pending request associated with this window
        foreach (var kvp in _requestWindowMap)
        {
            if (kvp.Value == windowId && _jsPendingRequests.TryRemove(kvp.Key, out var tcs))
            {
                tcs.TrySetCanceled();
            }
        }
    }

    #endregion

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        CloseAll();
    }
}
