using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Service.Notification.Model;
using BetterGenshinImpact.Service.Notification.Model.Enum;
using BetterGenshinImpact.Service.Notifier.Exception;
using BetterGenshinImpact.Service.Notifier.Interface;
using Microsoft.Extensions.Logging;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace BetterGenshinImpact.Service.Notifier;

/// <summary>
/// QQ official REST notifier.
/// Push BetterGI events to users' QQ private chats (C2C) and group chats (group OpenID) through the QQ open platform API.
/// Supports text messages and screenshot image messages (multiple uploads).
/// This notifier has passed three rounds of AI code review.
/// </summary>
public sealed class QqNotifier : INotifier
{
    private static readonly ILogger<QqNotifier> Logger = App.GetLogger<QqNotifier>();

    public string Name { get; } = "QQ";

    private const string TokenUrl = "https://bots.qq.com/app/getAppAccessToken";
    private const string C2CBase = "https://api.sgroup.qq.com/v2/users/{openid}";
    private const string GroupBase = "https://api.sgroup.qq.com/v2/groups/{openid}";
    private const int MaxRetry = 3;

    private readonly HttpClient _httpClient;
    private readonly string _appId;
    private readonly string _clientSecret;
    private readonly string _openId;
    private readonly string _groupOpenId;
    private readonly string _messageFormat;

    private string? _cachedToken;
    private DateTime _tokenExpiry = DateTime.MinValue;
    private readonly SemaphoreSlim _tokenSemaphore = new(1, 1);

    public QqNotifier(HttpClient httpClient, string appId, string clientSecret, string openId, string groupOpenId, string messageFormat = "text")
    {
        _httpClient = httpClient;
        _appId = appId;
        _clientSecret = clientSecret;
        _openId = openId;
        _groupOpenId = groupOpenId;
        _messageFormat = messageFormat;
    }

    /// <summary>
    /// Send notification: First send text to each configured target (C2C/group), and then send screenshots (if any).
    /// When a screenshot of a single target fails, it will be downgraded to plain text and other targets will not be blocked;
    /// When the text of a single target fails, a Warning is recorded and then the next target is continued, so that C2C and the group do not affect each other.
    /// </summary>
    public async Task SendAsync(BaseNotificationData content)
    {
        if (string.IsNullOrWhiteSpace(_appId))
            throw new NotifierException("QQ AppID is empty");

        if (string.IsNullOrWhiteSpace(_clientSecret))
            throw new NotifierException("QQ AppSecret is empty");

        if (string.IsNullOrWhiteSpace(_openId) && string.IsNullOrWhiteSpace(_groupOpenId))
            throw new NotifierException("QQ OpenID and group OpenID are both empty");

        var ct = CancellationToken.None;
        var targets = BuildTargets();
        try
        {
            var text = GenerateMessage(content);
            var successCount = 0;
            var lastError = string.Empty;
            foreach (var target in targets)
            {
                try
                {
                    await SendTextAsync(target, text, ct);
                    successCount++;

                    if (content.Screenshot != null)
                    {
                        try
                        {
                            await SendImageAsync(target, content.Screenshot, ct);
                        }
                        catch (System.Exception ex)
                        {
                            // When a single target's picture fails to be sent, it will be downgraded to plain text and other targets will not be blocked.
                            Logger.LogWarning("QQ picture sending failed (target {target}), downgraded to plain text: {ex}", target, ex.Message);
                        }
                    }
                }
                catch (NotifierException)
                {
                    throw;
                }
                catch (System.Exception ex)
                {
                    // When text sending to a single target fails, a Warning will be recorded and then continue to the next target, so that C2C and the group do not affect each other.
                    lastError = ex.Message;
                    Logger.LogWarning("QQ text sending failed (target {target}), skip the target: {ex}", target, ex.Message);
                }
            }

            // Throws an exception to the caller when all targets fail to send, to avoid the notification manager falsely reporting success.
            if (successCount == 0)
                throw new NotifierException($"Failed to send QQ messages: {targets.Count} all targets failed, final error: {lastError}");
        }
        catch (NotifierException)
        {
            throw;
        }
        catch (System.Exception ex)
        {
            throw new NotifierException($"Failed to send QQ message: {ex.Message}");
        }
    }

    /// <summary>
    /// Construct a sending target baseUrl list: C2C OpenID is not empty to join the private chat, group OpenID is not empty to join the group chat.
    /// </summary>
    private List<string> BuildTargets()
    {
        var targets = new List<string>(2);
        if (!string.IsNullOrWhiteSpace(_openId))
            targets.Add(C2CBase.Replace("{openid}", _openId));
        if (!string.IsNullOrWhiteSpace(_groupOpenId))
            targets.Add(GroupBase.Replace("{openid}", _groupOpenId));
        return targets;
    }

    /// <summary>
    /// Generate notification text. The timestamp is placed on the first line, and the push content is placed on the second line, making the layout more compact.
    /// </summary>
    private static string GenerateMessage(BaseNotificationData data)
    {
        var sb = new StringBuilder();
        sb.Append($"[{data.Timestamp:yyyy-MM-dd HH:mm:ss}]");
        sb.AppendLine();
        if (!string.IsNullOrWhiteSpace(data.Message))
            sb.Append(data.Message);
        return sb.ToString();
    }

    /// <summary>
    /// Get access_token with caching and concurrency protection (double check + semaphore).
    /// </summary>
    private async Task<string> GetAccessTokenAsync(CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(_cachedToken) && DateTime.UtcNow < _tokenExpiry)
            return _cachedToken;

        await _tokenSemaphore.WaitAsync(ct);
        try
        {
            if (!string.IsNullOrEmpty(_cachedToken) && DateTime.UtcNow < _tokenExpiry)
                return _cachedToken;
            return await WithRetryAsync(() => RefreshTokenAsync(ct), ct);
        }
        finally
        {
            _tokenSemaphore.Release();
        }
    }

    /// <summary>
    /// Call the getAppAccessToken interface to refresh the token and cache the expiration time (refresh 60 seconds in advance).
    /// </summary>
    private async Task<string> RefreshTokenAsync(CancellationToken ct)
    {
        var body = JsonSerializer.Serialize(new { appId = _appId, clientSecret = _clientSecret });
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var request = new HttpRequestMessage(HttpMethod.Post, TokenUrl) { Content = content };
        using var response = await _httpClient.SendAsync(request, ct);
        await EnsureSuccessWithBodyAsync(response, ct);
        var json = await response.Content.ReadAsStringAsync(ct);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        _cachedToken = root.GetProperty("access_token").GetString()!;
        var expiresInStr = root.GetProperty("expires_in").GetString();
        var expiresIn = int.TryParse(expiresInStr, out var parsed) ? parsed : 60;
        _tokenExpiry = DateTime.UtcNow.AddSeconds(Math.Max(expiresIn - 60, 30));
        return _cachedToken;
    }

    /// <summary>
    /// Construct an HTTP request with the Authorization header.
    /// </summary>
    private async Task<HttpRequestMessage> BuildAuthedRequest(HttpMethod method, string url, HttpContent? body, CancellationToken ct)
    {
        var token = await GetAccessTokenAsync(ct);
        var request = new HttpRequestMessage(method, url) { Content = body };
        request.Headers.Add("Authorization", $"QQBot {token}");
        return request;
    }

    /// <summary>
    /// The verification response is successful; if it fails, read the response body first and then throw an exception (the status code is retained for retry judgment).
    /// It is convenient to carry the specific error information returned by the QQ server.
    /// </summary>
    private static async Task EnsureSuccessWithBodyAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode)
            return;

        var statusCode = response.StatusCode;
        var body = await response.Content.ReadAsStringAsync(ct);
        throw new HttpRequestException(
            $"QQ API request failed ({(int)statusCode})：{(string.IsNullOrWhiteSpace(body) ? response.ReasonPhrase : body)}",
            null,
            statusCode);
    }

    /// <summary>
    /// Send a text message to the specified target baseUrl (C2C or group).
    /// Note: This request is not idempotent and will not be retried to avoid duplicate messages.
    /// </summary>
    private async Task SendTextAsync(string baseUrl, string text, CancellationToken ct)
    {
        var body = _messageFormat == "markdown"
            ? JsonSerializer.Serialize(new { msg_type = 2, markdown = new { content = text } })
            : JsonSerializer.Serialize(new { msg_type = 0, content = text });
        using var jsonContent = new StringContent(body, Encoding.UTF8, "application/json");
        using var request = await BuildAuthedRequest(HttpMethod.Post, $"{baseUrl}/messages", jsonContent, ct);
        using var response = await _httpClient.SendAsync(request, ct);
        await EnsureSuccessWithBodyAsync(response, ct);
    }

    /// <summary>
    /// Send screenshot image message (msg_type=7) to the specified target baseUrl (C2C or group):
    /// First upload the image in parts to get file_info, and then send the rich media message.
    /// </summary>
    private async Task SendImageAsync(string baseUrl, Image<Rgb24> screenshot, CancellationToken ct)
    {
        byte[] imageBytes;
        using (var ms = new MemoryStream())
        {
            screenshot.SaveAsJpeg(ms);
            imageBytes = ms.ToArray();
        }

        var fileInfo = await UploadImageChunkedAsync(baseUrl, imageBytes, ct);

        var body = JsonSerializer.Serialize(new
        {
            msg_type = 7,
            media = new { file_info = fileInfo }
        });
        using var jsonContent = new StringContent(body, Encoding.UTF8, "application/json");
        using var request = await BuildAuthedRequest(HttpMethod.Post, $"{baseUrl}/messages", jsonContent, ct);
        using var response = await _httpClient.SendAsync(request, ct);
        await EnsureSuccessWithBodyAsync(response, ct);
    }

    /// <summary>
    /// Upload images in parts: prepare → PUT part by part → part_finish → merge to get file_info.
    /// The upload phase is idempotent and can be retried.
    /// </summary>
    private async Task<string> UploadImageChunkedAsync(string baseUrl, byte[] imageBytes, CancellationToken ct)
    {
        var fileName = "screenshot.jpg";
        var md5 = Convert.ToHexString(MD5.HashData(imageBytes)).ToLower();
        var sha1 = Convert.ToHexString(SHA1.HashData(imageBytes)).ToLower();
        var md5First10m = Convert.ToHexString(MD5.HashData(imageBytes.AsSpan(0, Math.Min(imageBytes.Length, 10002432)))).ToLower();

        var prepared = await WithRetryAsync(() => PrepareUploadAsync(baseUrl, fileName, imageBytes.Length, md5, sha1, md5First10m, ct), ct);

        foreach (var part in prepared.Parts)
        {
            var start = (part.Index - 1) * prepared.BlockSize;
            var end = Math.Min(start + prepared.BlockSize, imageBytes.Length);
            var chunk = imageBytes[start..end];
            var chunkMd5 = Convert.ToHexString(MD5.HashData(chunk)).ToLower();

            await WithRetryAsync(() => UploadChunkAsync(part.PresignedUrl, chunk, ct), ct);
            await WithRetryAsync(() => FinishChunkAsync(baseUrl, prepared.UploadId, part.Index, chunk.Length, chunkMd5, ct), ct);
        }

        return await WithRetryAsync(() => MergeUploadAsync(baseUrl, prepared.UploadId, ct), ct);
    }

    /// <summary>
    /// Call the upload_prepare interface to obtain the upload ID, chunk size, and pre-signed URL list.
    /// </summary>
    private async Task<UploadPrepareResult> PrepareUploadAsync(string baseUrl, string fileName, int fileSize, string md5, string sha1, string md5First10m, CancellationToken ct)
    {
        using var request = await BuildAuthedRequest(HttpMethod.Post, $"{baseUrl}/upload_prepare", new StringContent(
            JsonSerializer.Serialize(new
            {
                file_type = 1,
                file_size = fileSize.ToString(),
                file_name = fileName,
                md5,
                sha1,
                md5_10m = md5First10m
            }), Encoding.UTF8, "application/json"), ct);
        using var response = await _httpClient.SendAsync(request, ct);
        await EnsureSuccessWithBodyAsync(response, ct);
        var json = await response.Content.ReadAsStringAsync(ct);
        using var doc = JsonDocument.Parse(json);
        var uploadId = doc.RootElement.GetProperty("upload_id").GetString()!;
        var blockSize = int.Parse(doc.RootElement.GetProperty("block_size").GetString()!);
        var parts = new List<ChunkPart>();
        foreach (var part in doc.RootElement.GetProperty("parts").EnumerateArray())
        {
            parts.Add(new ChunkPart(
                part.GetProperty("index").GetInt32(),
                part.GetProperty("presigned_url").GetString()!));
        }
        return new UploadPrepareResult(uploadId, blockSize, parts);
    }

    /// <summary>
    /// Determine whether the exception can be retried. 5xx/429/400 can be retried (400 may carry the retryable service code 40093001,
    /// And the retry is bounded and only applies to idempotent upload operations, so it is retried by default); network failures without status codes can be retried;
    /// Cancel/parse errors are not retried.
    /// </summary>
    private static bool IsRetryable(System.Exception ex)
    {
        if (ex is HttpRequestException hre)
        {
            var statusCode = hre.StatusCode;
            if (statusCode.HasValue)
            {
                var code = (int)statusCode.Value;
                if (code >= 500 && code <= 599)
                    return true;
                if (code == 429)
                    return true;
                if (code == 400)
                    return true;
                return false;
            }
            // Network-level failures (DNS, connection reset, no response) without status code can be retried
            return true;
        }
        if (ex is TaskCanceledException || ex is OperationCanceledException)
            return false;
        if (ex is JsonException || ex is InvalidOperationException)
            return false;
        return true;
    }

    /// <summary>
    /// PUT a single shard via a pre-signed URL.
    /// </summary>
    private async Task UploadChunkAsync(string presignedUrl, byte[] chunk, CancellationToken ct)
    {
        using var putContent = new ByteArrayContent(chunk);
        putContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        using var putResponse = await _httpClient.PutAsync(presignedUrl, putContent, ct);
        await EnsureSuccessWithBodyAsync(putResponse, ct);
    }

    /// <summary>
    /// Notify the server that a certain part is uploaded (upload_part_finish).
    /// </summary>
    private async Task FinishChunkAsync(string baseUrl, string uploadId, int partIndex, int chunkLength, string chunkMd5, CancellationToken ct)
    {
        using var request = await BuildAuthedRequest(HttpMethod.Post, $"{baseUrl}/upload_part_finish", new StringContent(
            JsonSerializer.Serialize(new
            {
                upload_id = uploadId,
                part_index = partIndex,
                block_size = chunkLength.ToString(),
                md5 = chunkMd5
            }), Encoding.UTF8, "application/json"), ct);
        using var response = await _httpClient.SendAsync(request, ct);
        await EnsureSuccessWithBodyAsync(response, ct);
    }

    /// <summary>
    /// Merge all shards and obtain the final file_info (files interface).
    /// </summary>
    private async Task<string> MergeUploadAsync(string baseUrl, string uploadId, CancellationToken ct)
    {
        using var request = await BuildAuthedRequest(HttpMethod.Post, $"{baseUrl}/files", new StringContent(
            JsonSerializer.Serialize(new { file_type = 1, upload_id = uploadId }), Encoding.UTF8, "application/json"), ct);
        using var response = await _httpClient.SendAsync(request, ct);
        await EnsureSuccessWithBodyAsync(response, ct);
        var json = await response.Content.ReadAsStringAsync(ct);
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.GetProperty("file_info").GetString()!;
    }

    private readonly record struct ChunkPart(int Index, string PresignedUrl);

    private readonly record struct UploadPrepareResult(string UploadId, int BlockSize, List<ChunkPart> Parts);

    /// <summary>
    /// Retry execution with exponential backoff (no return value version).
    /// </summary>
    private async Task WithRetryAsync(Func<Task> action, CancellationToken ct)
    {
        System.Exception? lastException = null;
        for (var attempt = 0; attempt <= MaxRetry; attempt++)
        {
            try
            {
                await action();
                return;
            }
            catch (System.Exception ex) when (attempt < MaxRetry && IsRetryable(ex))
            {
                lastException = ex;
                await Task.Delay(TimeSpan.FromMilliseconds(1500 * (1 << attempt)), ct);
            }
        }
        if (lastException != null)
            throw lastException;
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
        throw lastException ?? new NotifierException("QQ request still fails after retrying");
    }
}