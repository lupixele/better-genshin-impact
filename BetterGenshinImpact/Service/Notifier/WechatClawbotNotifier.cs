using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Service.Notification;
using BetterGenshinImpact.Service.Notification.Model;
using BetterGenshinImpact.Service.Notification.Model.Enum;
using BetterGenshinImpact.Service.Notifier.Exception;
using BetterGenshinImpact.Service.Notifier.Interface;
using Microsoft.Extensions.Logging;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace BetterGenshinImpact.Service.Notifier;

/// <summary>
/// WeChat Clawbot Notifier.
/// Push BetterGI events to users' WeChat through the WeChat iLink protocol (ilinkai.weixin.qq.com).
/// Supports text messages and screenshot image messages (CDN AES-128-ECB encrypted upload).
/// Built-in implementation, does not rely on OpenClaw; after scanning the QR code to log in, the context_token is maintained by background long polling.
/// </summary>
public sealed class WechatClawbotNotifier : INotifier, IDisposable
{
    private static readonly ILogger<WechatClawbotNotifier> Logger = App.GetLogger<WechatClawbotNotifier>();

    /// <summary>
    /// Push session expiration event (static). Triggered when sendmessage detects ret=-2 prepare failed,
    /// For UI (notification settings page) to subscribe to display expired activation prompts.
    /// </summary>
    public static event Action<string>? SessionExpired;

    public string Name { get; } = "WeChat Clawbot";

    private const int MaxRetry = 3;

    private readonly HttpClient _httpClient;
    private readonly string _botToken;
    private readonly string _toUserId;
    private readonly string _baseUrl;
    private readonly WechatClawbotSession _session;
    private readonly CancellationTokenSource _cts = new();

    /// <summary>
    /// Construct the WeChat notifier and fix the credential snapshot (bot_token, user_id, base_url) during construction,
    /// Even if the configuration is rebinded during sending, the old instance will not mix old and new credentials.
    /// </summary>
    /// <param name="httpClient">Shared HttpClient instance (30s timeout) </param>
    /// <param name="config">Notification configuration (read binding credentials, no longer read during runtime) </param>
    /// <param name="startSession">Only the main instance starts a long polling session; sub-instances (desktop clones, etc.) retain sending capabilities but do not push cursors. </param>
    public WechatClawbotNotifier(HttpClient httpClient, NotificationConfig config, bool startSession = true)
    {
        _httpClient = httpClient;
        _botToken = config.WechatClawbotBotToken;
        _toUserId = config.WechatClawbotToUserId;
        _baseUrl = WechatClawbotHelper.NormalizeBaseUrl(config.WechatClawbotBaseUrl);
        _session = new WechatClawbotSession(_botToken, _baseUrl, _toUserId);
        if (startSession)
            _ = _session.StartAsync();
    }

    /// <summary>
    /// Send notification: send text first, then screenshot (if any).
    /// Screenshot upload link: JPEG encoding → getuploadurl to obtain pre-signature → AES-128-ECB encryption → CDN POST upload → sendmessage.
    /// When the picture fails to be sent, it is automatically downgraded to plain text (the text has been successfully sent) without blocking the main process.
    /// </summary>
    public async Task SendAsync(BaseNotificationData content)
    {
        if (string.IsNullOrWhiteSpace(_botToken))
            throw new NotifierException("WeChat Clawbot BotToken is empty, please scan the code to log in first");

        if (string.IsNullOrWhiteSpace(_toUserId))
            throw new NotifierException("WeChat Clawbot is not bound to the user, please complete the binding first");

        var ct = _cts.Token;
        try
        {
            var text = GenerateMessage(content);
            await SendTextAsync(text, ct);

            if (content.Screenshot != null)
            {
                try
                {
                    await SendImageAsync(content.Screenshot, ct);
                }
                catch (System.Exception ex)
                {
                    // When the picture fails to be sent, it will be downgraded to plain text and notifications will not be blocked.
                    Logger.LogWarning("WeChat Clawbot image sending failed and downgraded to plain text: {Ex}", ex.Message);
                }
            }
        }
        catch (NotifierException)
        {
            throw;
        }
        catch (System.Exception ex)
        {
            throw new NotifierException($"Failed to send WeChat Clawbot message: {ex.Message}");
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _session.Dispose();
        _cts.Dispose();
    }

    /// <summary>
    /// Generate notification text, including result tag (success/failure/warning) and timestamp.
    /// </summary>
    private static string GenerateMessage(BaseNotificationData data)
    {
        var sb = new StringBuilder();
        var mark = data.Result switch
        {
            NotificationEventResult.Success => "\u2705",
            NotificationEventResult.Fail => "\u274C",
            _ => "\u26A0\uFE0F"
        };
        sb.Append($"[BetterGI] {mark} ");
        if (!string.IsNullOrWhiteSpace(data.Message))
            sb.Append(data.Message);
        sb.AppendLine();
        sb.Append($"\uD83D\uDD50 {data.Timestamp:yyyy-MM-dd HH:mm:ss}");
        return sb.ToString();
    }

    /// <summary>
    /// Send plain text messages. Note: This request is not idempotent and will not be retried to avoid duplicate messages.
    /// </summary>
    private async Task SendTextAsync(string text, CancellationToken ct)
    {
        var contextToken = await _session.GetContextTokenAsync(ct);
        var body = JsonSerializer.Serialize(new
        {
            msg = new
            {
                from_user_id = string.Empty,
                to_user_id = _toUserId,
                client_id = WechatClawbotHelper.GenerateClientId(),
                message_type = 2,
                message_state = 2,
                context_token = contextToken,
                item_list = new[]
                {
                    new { type = 1, text_item = new { text } }
                }
            },
            base_info = WechatClawbotHelper.BuildBaseInfo(),
        });
        await SendMessageAsync(body, ct);
    }

    /// <summary>
    /// Send screenshot image messages: Upload the image first to get CDN reference, and then send the image message.
    /// </summary>
    private async Task SendImageAsync(Image<Rgb24> screenshot, CancellationToken ct)
    {
        byte[] imageBytes;
        using (var ms = new MemoryStream())
        {
            screenshot.SaveAsJpeg(ms);
            imageBytes = ms.ToArray();
        }

        var uploaded = await UploadImageAsync(imageBytes, ct);
        var contextToken = await _session.GetContextTokenAsync(ct);

        var body = JsonSerializer.Serialize(new
        {
            msg = new
            {
                from_user_id = string.Empty,
                to_user_id = _toUserId,
                client_id = WechatClawbotHelper.GenerateClientId(),
                message_type = 2,
                message_state = 2,
                context_token = contextToken,
                item_list = new[]
                {
                    new
                    {
                        type = 2,
                        image_item = new
                        {
                            media = new
                            {
                                encrypt_query_param = uploaded.DownloadParam,
                                // Note: aes_key does base64 on a hex string (ASCII text), not on the raw key bytes.
                                // The official implementation of UploadedFileInfo.aeskey is a hex string, when sending
                                // Buffer.from(hexString).toString("base64"); the receiving end presses
                                // base64 decoding → ASCII → hex decoding to restore the 16-byte key.
                                aes_key = Convert.ToBase64String(Encoding.UTF8.GetBytes(uploaded.AesKeyHex)),
                                encrypt_type = 1,
                            },
                            mid_size = uploaded.CiphertextSize,
                        }
                    }
                }
            },
            base_info = WechatClawbotHelper.BuildBaseInfo(),
        });
        await SendMessageAsync(body, ct);
    }

    /// <summary>
    /// Call the sendmessage interface. Non-idempotent, no retries; read the response body and check the business return code.
    /// </summary>
    private async Task SendMessageAsync(string body, CancellationToken ct)
    {
        var baseUrl = _baseUrl;
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/ilink/bot/sendmessage")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        WechatClawbotHelper.AddCommonHeaders(request, _botToken);
        using var response = await _httpClient.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw new NotifierException($"sendmessage HTTP {(int)response.StatusCode}: {text}");

        using var doc = JsonDocument.Parse(text);
        var root = doc.RootElement;
        var ret = root.TryGetProperty("ret", out var retElement) ? retElement.GetInt32() : 0;
        var errcode = root.TryGetProperty("errcode", out var errcodeElement) ? errcodeElement.GetInt32() : 0;
        // Consistent with getupdates, any non-zero ret/errcode is considered a business failure
        if (ret != 0 || errcode != 0)
        {
            var errmsg = root.TryGetProperty("errmsg", out var errElement) ? errElement.GetString() : null;

            // WeChat Clawbot platform limitation: If you have not sent a private message to Clawbot in WeChat for more than 12~24 hours, the push session will expire (ret=-2 prepare failed).
            // This is the server push permission restriction of the WeChat ClawBot protocol, not the expiration of the client token;
            // Users need to be prompted to privately message Clawbot any content on WeChat to activate the push port.
            if (ret == -2 && errmsg != null && errmsg.Contains("prepare", StringComparison.OrdinalIgnoreCase))
            {
                const string hint = "The WeChat Clawbot push permission has expired. Please privately message Clawbot any content on WeChat to activate the push port.";
                Logger.LogWarning("{Hint}", hint);
                try
                {
                    // Isolate event subscriber exceptions (such as Dispatcher unavailable during application shutdown),
                    // Ensure that exceptions thrown by subscribers do not swallow domain-specific exceptions thrown below.
                    SessionExpired?.Invoke(hint);
                }
                catch (System.Exception eventEx)
                {
                    Logger.LogWarning("WeChat Clawbot session expiration event notification subscriber exception: {Ex}", eventEx.Message);
                }
                throw new WechatClawbotSessionExpiredException(hint);
            }

            throw new NotifierException($"sendmessage returns error ret={ret} errcode={errcode} errmsg={errmsg}");
        }
    }

    /// <summary>
    /// Upload images to WeChat CDN (idempotent operation, full link retry):
    /// 1. Calculate plaintext MD5, PKCS7 padded ciphertext size, random filekey/aeskey
    /// 2. POST getuploadurl → Get upload_full_url or upload_param
    /// 3. AES-128-ECB encrypts plaintext → POST ciphertext to CDN → Get x-encrypted-param
    /// 4. Return downloadParam for reference by image_item.media of sendmessage
    /// </summary>
    private async Task<WechatClawbotUploadedImage> UploadImageAsync(byte[] imageBytes, CancellationToken ct)
    {
        var rawsize = imageBytes.Length;
        var rawfilemd5 = Convert.ToHexString(MD5.HashData(imageBytes)).ToLowerInvariant();
        var filesize = AesEcbPaddedSize(rawsize);
        var filekey = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var aeskey = RandomNumberGenerator.GetBytes(16);
        var aeskeyHex = Convert.ToHexString(aeskey).ToLowerInvariant();

        var uploadUrl = await WithRetryAsync(() => GetUploadUrlAsync(filekey, rawsize, rawfilemd5, filesize, aeskeyHex, ct), ct);
        var downloadParam = await WithRetryAsync(() => UploadToCdnAsync(uploadUrl, filekey, imageBytes, aeskey, ct), ct);

        return new WechatClawbotUploadedImage(downloadParam, aeskeyHex, filesize);
    }

    /// <summary>
    /// Call the getuploadurl interface to obtain the CDN upload address.
    /// </summary>
    private async Task<WechatClawbotUploadUrl> GetUploadUrlAsync(
        string filekey, int rawsize, string rawfilemd5, int filesize, string aeskeyHex, CancellationToken ct)
    {
        var body = JsonSerializer.Serialize(new
        {
            filekey,
            media_type = 1,
            to_user_id = _toUserId,
            rawsize,
            rawfilemd5,
            filesize,
            no_need_thumb = true,
            aeskey = aeskeyHex,
            base_info = WechatClawbotHelper.BuildBaseInfo(),
        });
        var baseUrl = _baseUrl;
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/ilink/bot/getuploadurl")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        WechatClawbotHelper.AddCommonHeaders(request, _botToken);
        using var response = await _httpClient.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw new WechatClawbotHttpException((int)response.StatusCode, $"getuploadurl HTTP {(int)response.StatusCode}: {text}");

        using var doc = JsonDocument.Parse(text);
        var root = doc.RootElement;
        var uploadParam = root.TryGetProperty("upload_param", out var up) ? up.GetString() : null;
        var uploadFullUrl = root.TryGetProperty("upload_full_url", out var ufu) ? ufu.GetString() : null;
        if (string.IsNullOrWhiteSpace(uploadParam) && string.IsNullOrWhiteSpace(uploadFullUrl))
            throw new NotifierException("getuploadurl did not return the upload address");
        return new WechatClawbotUploadUrl(uploadParam, uploadFullUrl);
    }

    /// <summary>
    /// Encrypt the image with AES-128-ECB and POST it to CDN, and return the download encryption parameter (x-encrypted-param).
    /// </summary>
    private async Task<string> UploadToCdnAsync(
        WechatClawbotUploadUrl uploadUrl, string filekey, byte[] imageBytes, byte[] aeskey, CancellationToken ct)
    {
        var ciphertext = AesEcbEncrypt(imageBytes, aeskey);
        var cdnUrl = !string.IsNullOrWhiteSpace(uploadUrl.UploadFullUrl)
            ? uploadUrl.UploadFullUrl!
            : $"{WechatClawbotHelper.CdnBase}/upload?encrypted_query_param={Uri.EscapeDataString(uploadUrl.UploadParam!)}&filekey={Uri.EscapeDataString(filekey)}";

        using var request = new HttpRequestMessage(HttpMethod.Post, cdnUrl)
        {
            Content = new ByteArrayContent(ciphertext),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        using var response = await _httpClient.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            var errText = await response.Content.ReadAsStringAsync(ct);
            throw new WechatClawbotHttpException((int)response.StatusCode, $"CDN upload failed HTTP {(int)response.StatusCode}: {errText}");
        }

        var downloadParam = response.Headers.TryGetValues("x-encrypted-param", out var values)
            ? string.Join(string.Empty, values)
            : null;
        if (string.IsNullOrWhiteSpace(downloadParam))
            throw new NotifierException("CDN upload response is missing x-encrypted-param");
        return downloadParam!;
    }

    /// <summary>
    /// AES-128-ECB encryption (PKCS7 padding).
    /// </summary>
    private static byte[] AesEcbEncrypt(byte[] plaintext, byte[] key)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        aes.Mode = CipherMode.ECB;
        aes.Padding = PaddingMode.PKCS7;
        using var encryptor = aes.CreateEncryptor();
        return encryptor.TransformFinalBlock(plaintext, 0, plaintext.Length);
    }

    /// <summary>
    /// Calculate the ciphertext size after AES-128-ECB (PKCS7) encryption.
    /// </summary>
    private static int AesEcbPaddedSize(int plaintextSize) => ((plaintextSize + 16) / 16) * 16;

    /// <summary>
    /// Determine whether the exception can be retried. Classification strategy:
    /// - WechatClawbotHttpException: Only 5xx/429/400 can be retried (401/403/404 client errors are not retried)
    /// - HttpRequestException (no status code): network failure can be retried
    /// - OperationCanceledException: User cancellation is not retryable (timeout has been handled on the caller)
    /// - JsonException/InvalidOperationException: Data error does not retry
    /// - NotifierException: Business error does not retry
    /// Note: It is only used for idempotent operations (getuploadurl, CDN upload), non-idempotent sendmessage does not take this path.
    /// </summary>
    private static bool IsRetryable(System.Exception ex)
    {
        if (ex is WechatClawbotHttpException whe)
            return (whe.StatusCode >= 500 && whe.StatusCode <= 599) || whe.StatusCode == 429 || whe.StatusCode == 400;
        if (ex is HttpRequestException hre)
        {
            var statusCode = hre.StatusCode;
            if (statusCode.HasValue)
            {
                var code = (int)statusCode.Value;
                return (code >= 500 && code <= 599) || code == 429 || code == 400;
            }
            return true;
        }
        if (ex is TaskCanceledException || ex is OperationCanceledException)
            return false;
        if (ex is JsonException || ex is InvalidOperationException)
            return false;
        // NotifierException is a business error (such as getuploadurl missing upload address, CDN response missing x-encrypted-param),
        // It is a deterministic failure and should not be retried to avoid repeatedly uploading screenshots and accumulating backoff delays.
        if (ex is NotifierException)
            return false;
        return true;
    }

    /// <summary>
    /// Retry execution with exponential backoff (version with return value).
    /// </summary>
    private async Task<T> WithRetryAsync<T>(Func<Task<T>> action, CancellationToken ct)
    {
        System.Exception? lastException = null;
        for (var attempt = 0; attempt <= MaxRetry; attempt++)
        {
            try
            {
                return await action();
            }
            catch (System.Exception ex) when (attempt < MaxRetry && IsRetryable(ex))
            {
                lastException = ex;
                await Task.Delay(TimeSpan.FromMilliseconds(1500 * (1 << attempt)), ct);
            }
        }
        throw lastException ?? new NotifierException("WeChat Clawbot request still fails after retrying");
    }

    private sealed record WechatClawbotUploadUrl(string? UploadParam, string? UploadFullUrl);

    private sealed record WechatClawbotUploadedImage(string DownloadParam, string AesKeyHex, int CiphertextSize);

    /// <summary>
    /// Notification exceptions carrying HTTP status codes are used for retry determination (to avoid treating client errors such as 401/403/404 as retryable).
    /// </summary>
    private sealed class WechatClawbotHttpException(int statusCode, string message) : NotifierException(message)
    {
        public int StatusCode { get; } = statusCode;
    }
}
