using System;
using System.Collections.Generic;
using System.Net.Http;
using BetterGenshinImpact.Infrastructure.Network;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Service.Notifier.Exception;

namespace BetterGenshinImpact.Service.Notifier;

/// <summary>
/// WeChat Clawbot (iLink protocol) helper class, built-in implementation of BetterGI, does not depend on OpenClaw.
///
/// Complete process:
/// 1. Log in (get_bot_qrcode → poll get_qrcode_status) → get bot_token, base_url, user ID
/// 2. Binding (long polling getupdates → user sends one-time verification code → capture to_user_id + context_token)
/// 3. Send (sendmessage) + image upload (getuploadurl → AES-128-ECB encryption → CDN POST → sendmessage)
///
/// For the protocol, refer to the official npm package @tencent-weixin/openclaw-weixin (v2.4.6). For the request header format, see AddCommonHeaders.
/// </summary>
public static class WechatClawbotHelper
{
    /// <summary>
    /// Create notification client and set timeout; client follows network and proxy settings
    /// </summary>
    private static HttpClient CreateNotificationClient(TimeSpan timeout)
    {
        var client = App.GetService<IHttpClientFactory>()!.CreateClient(HttpClientNames.Notification);
        client.Timeout = timeout;
        return client;
    }

    internal const string ApiBase = "https://ilinkai.weixin.qq.com";
    internal const string CdnBase = "https://novac2c.cdn.weixin.qq.com/c2c";
    internal const string ChannelVersion = "1.0.2";
    internal const string BotAgent = "BetterGI/0.64.0";
    internal const string AppId = "bot";
    internal const string AppClientVersion = "65538"; // 0x00010002 = 1.0.2

    private const int VerifyCodeLength = 4;
    private const int LoginTimeoutSeconds = 300;
    private const int BindTimeoutSeconds = 90;
    private const int DefaultLongPollTimeoutMs = 35000;

    /// <summary>
    /// Scan code to log in: Get the QR code and poll the code scanning status. After confirmation, return bot_token, base_url, user ID, etc.
    ///
    /// Process: POST get_bot_qrcode → GET get_qrcode_status (long polling ~30s/time) → confirmed.
    /// Overall timeout is 300 seconds. ilink_user_id (scan QR code user identity) must be returned when confirmed, otherwise it will be refused to continue.
    /// </summary>
    /// <param name="onQrCodeUrl">Callback after obtaining the QR code link, used for UI display/opening the browser</param>
    /// <param name="cancellationToken">Cancel token (triggered when user clicks cancel) </param>
    public static async Task<WechatClawbotLoginResult> LoginAsync(
        Action<string> onQrCodeUrl,
        CancellationToken cancellationToken)
    {
        using var httpClient = CreateNotificationClient(TimeSpan.FromSeconds(60));
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(LoginTimeoutSeconds));
        var ct = timeoutCts.Token;

        var (qrcode, qrCodeUrl) = await GetBotQrCodeAsync(httpClient, ct);
        onQrCodeUrl(qrCodeUrl);

        while (!ct.IsCancellationRequested)
        {
            WechatClawbotQrStatus status;
            try
            {
                status = await GetQrCodeStatusAsync(httpClient, qrcode, ct);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // User actively cancels
                throw;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // Internal login timeout (triggered by timeoutCts), converted to clear error instead of "cancelled"
                throw new NotifierException("Login timeout, please try again");
            }
            catch (OperationCanceledException)
            {
                // If a single long poll times out, it is regarded as wait and continues; back off for 1 second and then check again to avoid idling.
                await Task.Delay(1000, CancellationToken.None);
                continue;
            }

            switch (status.Status)
            {
                case "confirmed":
                    if (string.IsNullOrWhiteSpace(status.BotToken))
                        throw new NotifierException("Login confirmed but bot_token not returned");
                    // Identity verification relies on ilink_user_id; refuse to continue if missing to avoid binding to the wrong account
                    if (string.IsNullOrWhiteSpace(status.UserId))
                        throw new NotifierException("Login confirmation but no user ID returned, identity verification cannot be completed, please scan the code again");
                    return new WechatClawbotLoginResult(
                        status.BotToken!,
                        status.BotId ?? string.Empty,
                        status.UserId!,
                        status.BaseUrl ?? ApiBase);
                case "expired":
                    throw new NotifierException("The QR code has expired, please log in again");
                case "need_verifycode":
                case "verify_code_blocked":
                    throw new NotifierException("Login requires a mobile phone verification code, which is not supported by the current version. Please try again later.");
                case "binded_redirect":
                    throw new NotifierException("This robot has been bound to other instances, please scan the code again");
                case "wait":
                case "scaned":
                case "scaned_but_redirect":
                default:
                    break;
            }

            try
            {
                await Task.Delay(1000, ct);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // User cancels
                throw;
            }
            catch (OperationCanceledException)
            {
                // Login timeout (timeoutCts fires during polling interval) → Go to clear error
                throw new NotifierException("Login timeout, please try again");
            }
        }

        throw new NotifierException("Login timeout, please try again");
    }

    /// <summary>
    /// One-time verification code binding: long polling getupdates, waiting for the user who scanned the code to send the verification code, and returning to_user_id and context_token.
    /// Only messages sent by expectedUserId are accepted in the binding window (security verification) to prevent other users from binding by mistake.
    /// </summary>
    /// <param name="botToken">Scan the QR code to log in and get the bot_token</param>
    /// <param name="baseUrl">The API base address returned by the login response (returns to the default host if empty) </param>
    /// <param name="expectedUserId">The user ID (ilink_user_id) returned by scanning the QR code to log in. Must be non-empty,
    /// Only accept the verification code sent by this user to prevent other users in the binding window from accidentally sending it and binding the wrong account. </param>
    /// <param name="onVerifyCode">Callback after generating the verification code, used by the UI to prompt the user to send the verification code</param>
    /// <param name="cancellationToken">Cancel token (triggered when user clicks cancel) </param>
    public static async Task<WechatClawbotBindResult> BindAsync(
        string botToken,
        string baseUrl,
        string expectedUserId,
        Action<string> onVerifyCode,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(botToken))
            throw new NotifierException("WeChat Clawbot BotToken is empty");

        // The identity of the user who scanned the code must be verified, otherwise other users in the binding window can be bound to the wrong account with the verification code.
        if (string.IsNullOrWhiteSpace(expectedUserId))
            throw new NotifierException("Login did not return the user ID, and the bound identity cannot be verified. Please scan the QR code to log in again.");

        var normalizeBaseUrl = NormalizeBaseUrl(baseUrl);
        var verifyCode = GenerateVerifyCode();
        using var httpClient = CreateNotificationClient(TimeSpan.FromSeconds(60));
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(BindTimeoutSeconds));
        var ct = timeoutCts.Token;

        onVerifyCode(verifyCode);

        var buf = string.Empty;
        var timeoutMs = DefaultLongPollTimeoutMs;
        while (!ct.IsCancellationRequested)
        {
            WechatClawbotGetUpdatesResponse resp;
            try
            {
                resp = await GetUpdatesAsync(httpClient, normalizeBaseUrl, botToken, buf, timeoutMs, ct);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                // Long poll timed out, continue
                continue;
            }

            if (resp.Ret != 0 || resp.ErrCode != 0)
                throw new NotifierException($"getupdates failed: ret={resp.Ret} errcode={resp.ErrCode} errmsg={resp.ErrMsg}");

            if (!string.IsNullOrWhiteSpace(resp.GetUpdatesBuf))
                buf = resp.GetUpdatesBuf;
            if (resp.LongPollingTimeoutMs is > 0)
                timeoutMs = resp.LongPollingTimeoutMs.Value;

            foreach (var msg in resp.Msgs ?? [])
            {
                var text = ExtractText(msg);
                // Only verification code messages sent by users who scan the code are accepted, and must carry context_token to prevent other users from mistakenly binding
                var isExpectedSender = string.Equals(msg.FromUserId, expectedUserId, StringComparison.Ordinal);
                if (text != null && text.Contains(verifyCode) && isExpectedSender
                    && !string.IsNullOrWhiteSpace(msg.ContextToken))
                {
                    return new WechatClawbotBindResult(msg.FromUserId!, msg.ContextToken!, buf);
                }
            }
        }

        throw new NotifierException("Binding timed out, please try again");
    }

    /// <summary>
    /// Build the base_info block included with all POST request bodies (required by the protocol).
    /// channel_version is the iLink protocol version; bot_agent is used for background observation and traffic attribution.
    /// This block is sent with every request and is used by the server to identify the client type and version.
    /// </summary>
    internal static object BuildBaseInfo() => new
    {
        channel_version = ChannelVersion,
        bot_agent = BotAgent,
    };

    /// <summary>
    /// X-WECHAT-UIN request header: random uint32 (big-endian) → decimal string → base64 encoding.
    /// Each request is randomly generated to prevent request replay attacks (the server uses UIN + timestamp to deduplicate).
    /// </summary>
    internal static string RandomWechatUin()
    {
        Span<byte> bytes = stackalloc byte[4];
        RandomNumberGenerator.Fill(bytes);
        var value = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes);
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(value.ToString()));
    }

    /// <summary>
    /// Generate a unique message client ID (openclaw-weixin- + 32 bit random hex).
    /// The client_id field used in sendmessage allows the server to distinguish between different senders.
    /// </summary>
    internal static string GenerateClientId()
    {
        Span<byte> bytes = stackalloc byte[16];
        RandomNumberGenerator.Fill(bytes);
        return "openclaw-weixin-" + Convert.ToHexString(bytes).ToLowerInvariant();
    }

    /// <summary>
    /// Normalized API base address: A null value falls back to the default host (ilinkai.weixin.qq.com) and removes the trailing slash.
    /// The host of the WeChat ClawBot protocol may change due to IDC redirection, and the base_url is provided by the login response.
    /// </summary>
    internal static string NormalizeBaseUrl(string? baseUrl)
    {
        var url = string.IsNullOrWhiteSpace(baseUrl) ? ApiBase : baseUrl.Trim();
        return url.TrimEnd('/');
    }

    /// <summary>
    /// Add full request headers (Content-Type / AuthorizationType / X-WECHAT-UIN / iLink Identity / Authorization) for POST requests.
    /// </summary>
    internal static void AddCommonHeaders(HttpRequestMessage request, string? botToken)
    {
        request.Headers.TryAddWithoutValidation("AuthorizationType", "ilink_bot_token");
        request.Headers.TryAddWithoutValidation("X-WECHAT-UIN", RandomWechatUin());
        request.Headers.TryAddWithoutValidation("iLink-App-Id", AppId);
        request.Headers.TryAddWithoutValidation("iLink-App-ClientVersion", AppClientVersion);
        if (!string.IsNullOrWhiteSpace(botToken))
            request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {botToken}");
    }

    /// <summary>
    /// Add request headers to GET requests. In the official implementation, get_qrcode_status only carries the iLink header.
    /// Carrying additional X-WECHAT-UIN / AuthorizationType will cause the server to return wait immediately and the QR code will expire quickly.
    /// </summary>
    internal static void AddGetHeaders(HttpRequestMessage request)
    {
        request.Headers.TryAddWithoutValidation("iLink-App-Id", AppId);
        request.Headers.TryAddWithoutValidation("iLink-App-ClientVersion", AppClientVersion);
    }

    /// <summary>
    /// Long polling getupdates: The server holds for 35s, and the client cancels the timeout as recommended by the server through linked CTS.
    /// OperationCanceledException (non-user cancellation) is treated as a normal poll timeout and the caller can safely continue.
    /// Business failure code ret/errcode non-zero is considered a protocol error; errcode -14 indicates that the session has expired and requires re-login.
    /// </summary>
    internal static async Task<WechatClawbotGetUpdatesResponse> GetUpdatesAsync(
        HttpClient httpClient,
        string baseUrl,
        string botToken,
        string getUpdatesBuf,
        int timeoutMs,
        CancellationToken ct)
    {
        var body = JsonSerializer.Serialize(new
        {
            get_updates_buf = getUpdatesBuf,
            base_info = BuildBaseInfo(),
        });
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{NormalizeBaseUrl(baseUrl)}/ilink/bot/getupdates")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        AddCommonHeaders(request, botToken);

        // Long polling timeout: The server holds for about 35s, and the client cancels this request according to the value recommended by the server.
        // The caller treats OperationCanceledException (not user cancellation) as a normal timeout and continues polling.
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeoutMs);
        using var response = await httpClient.SendAsync(request, timeoutCts.Token);
        var text = await response.Content.ReadAsStringAsync(timeoutCts.Token);
        if (!response.IsSuccessStatusCode)
            throw new NotifierException($"getupdates HTTP {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<WechatClawbotGetUpdatesResponse>(text)
               ?? throw new NotifierException("getupdates response parsing failed");
    }

    internal static string? ExtractText(WechatClawbotMessage msg)
    {
        if (msg.ItemList == null)
            return null;
        foreach (var item in msg.ItemList)
        {
            if (item.Type == 1 && item.TextItem?.Text != null)
                return item.TextItem.Text;
        }
        return null;
    }

    private static string GenerateVerifyCode()
    {
        Span<byte> bytes = stackalloc byte[VerifyCodeLength];
        RandomNumberGenerator.Fill(bytes);
        var code = new char[VerifyCodeLength];
        for (var i = 0; i < VerifyCodeLength; i++)
            code[i] = (char)('0' + bytes[i] % 10);
        return new string(code);
    }

    private static async Task<(string Qrcode, string QrCodeUrl)> GetBotQrCodeAsync(HttpClient httpClient, CancellationToken ct)
    {
        var body = JsonSerializer.Serialize(new { local_token_list = Array.Empty<string>() });
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{ApiBase}/ilink/bot/get_bot_qrcode?bot_type=3")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        AddCommonHeaders(request, null);
        using var response = await httpClient.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw new NotifierException($"Failed to obtain login QR code HTTP {(int)response.StatusCode}: {text}");
        using var doc = JsonDocument.Parse(text);
        var root = doc.RootElement;
        var qrcode = root.TryGetProperty("qrcode", out var q) ? q.GetString() : null;
        if (string.IsNullOrWhiteSpace(qrcode))
            throw new NotifierException("Failed to obtain login QR code: response is missing qrcode");
        var url = root.TryGetProperty("qrcode_img_content", out var u) ? u.GetString() : null;
        if (string.IsNullOrWhiteSpace(url))
            url = $"https://liteapp.weixin.qq.com/q/{qrcode}?bot_type=3";
        return (qrcode!, url!);
    }

    private static async Task<WechatClawbotQrStatus> GetQrCodeStatusAsync(HttpClient httpClient, string qrcode, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{ApiBase}/ilink/bot/get_qrcode_status?qrcode={Uri.EscapeDataString(qrcode)}");
        AddGetHeaders(request);
        using var response = await httpClient.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw new NotifierException($"Failed to query QR code scanning status HTTP {(int)response.StatusCode}: {text}");
        using var doc = JsonDocument.Parse(text);
        var root = doc.RootElement;
        return new WechatClawbotQrStatus(
            root.TryGetProperty("status", out var s) ? s.GetString() ?? "wait" : "wait",
            root.TryGetProperty("bot_token", out var bt) ? bt.GetString() : null,
            root.TryGetProperty("ilink_bot_id", out var bid) ? bid.GetString() : null,
            root.TryGetProperty("ilink_user_id", out var uid) ? uid.GetString() : null,
            root.TryGetProperty("baseurl", out var bu) ? bu.GetString() : null,
            root.TryGetProperty("redirect_host", out var rh) ? rh.GetString() : null);
    }
}

public sealed class WechatClawbotLoginResult
{
    public string BotToken { get; }
    public string BotId { get; }
    public string UserId { get; }
    public string BaseUrl { get; }

    public WechatClawbotLoginResult(string botToken, string botId, string userId, string baseUrl)
    {
        BotToken = botToken;
        BotId = botId;
        UserId = userId;
        BaseUrl = baseUrl;
    }
}

public sealed class WechatClawbotBindResult
{
    public string ToUserId { get; }
    public string ContextToken { get; }
    public string GetUpdatesBuf { get; }

    public WechatClawbotBindResult(string toUserId, string contextToken, string getUpdatesBuf)
    {
        ToUserId = toUserId;
        ContextToken = contextToken;
        GetUpdatesBuf = getUpdatesBuf;
    }
}

internal sealed record WechatClawbotQrStatus(
    string Status,
    string? BotToken,
    string? BotId,
    string? UserId,
    string? BaseUrl,
    string? RedirectHost);

internal sealed class WechatClawbotGetUpdatesResponse
{
    [JsonPropertyName("ret")] public int Ret { get; set; }
    [JsonPropertyName("errcode")] public int ErrCode { get; set; }
    [JsonPropertyName("errmsg")] public string? ErrMsg { get; set; }
    [JsonPropertyName("msgs")] public List<WechatClawbotMessage>? Msgs { get; set; }
    [JsonPropertyName("get_updates_buf")] public string? GetUpdatesBuf { get; set; }
    [JsonPropertyName("longpolling_timeout_ms")] public int? LongPollingTimeoutMs { get; set; }
}

internal sealed class WechatClawbotMessage
{
    [JsonPropertyName("from_user_id")] public string? FromUserId { get; set; }
    [JsonPropertyName("to_user_id")] public string? ToUserId { get; set; }
    [JsonPropertyName("context_token")] public string? ContextToken { get; set; }
    [JsonPropertyName("item_list")] public List<WechatClawbotMessageItem>? ItemList { get; set; }
}

internal sealed class WechatClawbotMessageItem
{
    [JsonPropertyName("type")] public int Type { get; set; }
    [JsonPropertyName("text_item")] public WechatClawbotTextItem? TextItem { get; set; }
}

internal sealed class WechatClawbotTextItem
{
    [JsonPropertyName("text")] public string? Text { get; set; }
}
