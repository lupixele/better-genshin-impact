using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Service.Notification.Model;
using BetterGenshinImpact.Service.Notifier.Exception;
using BetterGenshinImpact.Service.Notifier.Interface;
using Microsoft.Extensions.Logging;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.PixelFormats;

namespace BetterGenshinImpact.Service.Notifier;

/// <summary>
/// Discord bot message format.
/// </summary>
public static class DiscordBotMessageFormats
{
    /// <summary>
    /// plain text message
    /// </summary>
    public const string Plain = "Plain";

    /// <summary>
    /// embed card
    /// </summary>
    public const string Embed = "Embed";

    /// <summary>
    /// Determine whether the configuration value is in embedded card format. The configuration may be from an older version or modified manually, so case is ignored.
    /// </summary>
    public static bool IsEmbed(string? format)
    {
        return string.Equals(format, Embed, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// Discord Bot Notifier: Use Bot Token to call the Discord REST API to push messages to multiple targets.
/// The target can be a channel or a user's private message, and the two can be mixed.
/// The difference from <see cref="DiscordWebhookNotifier"/> is the use of robot identity,
/// It can be pushed to any channel to which the robot has permission, and private messages are supported.
/// ref: https://discord.com/developers/docs/resources/message#create-message
/// </summary>
public class DiscordBotNotifier : INotifier
{
    private static readonly ILogger<DiscordBotNotifier> Logger = App.GetLogger<DiscordBotNotifier>();

    private const string ApiBase = "https://discord.com/api/v10";

    /// <summary>
    /// The upper limit of the text length of a single Discord message (in characters), exceeding which will be rejected by the API.
    /// </summary>
    public const int MaxContentLength = 2000;

    /// <summary>
    /// Discord embed description length limit in characters.
    /// </summary>
    public const int MaxEmbedDescriptionLength = 4096;

    /// <summary>
    /// Discord embedded footer maximum length in characters.
    /// </summary>
    public const int MaxEmbedFooterLength = 2048;

    /// <summary>
    /// Embed the color of the color bar on the left side of the card.
    /// </summary>
    private const int EmbedColor = 0x3B82F6;

    private const string TruncatedSuffix = "…";

    private readonly HttpClient _httpClient;
    private readonly string _botToken;
    private readonly List<TargetEntry> _targets;
    private readonly string _imageFormat;
    private readonly IImageEncoder _imageEncoder;
    private readonly DiscordBotApiClient _apiClient;

    /// <summary>
    /// Whether to send with embedded card. Embedded and plain text use different fields and cannot be used at the same time.
    /// </summary>
    private readonly bool _useEmbed;

    /// <summary>
    /// User ID → Private message channel ID cache. Discord will only have one private message channel for the same user, which can be reused for a long time.
    /// </summary>
    private readonly Dictionary<string, string> _directMessageChannels = new(StringComparer.Ordinal);

    private readonly SemaphoreSlim _directMessageLock = new(1, 1);

    /// <summary>
    /// Push target snapshot. The configuration is re-read when the notifier is rebuilt, so only necessary fields are saved here.
    /// </summary>
    private sealed record TargetEntry(string Type, string Id, string DisplayName);

    /// <summary>
    /// Create notifier by configuration: Filter out targets without ID and prepare encoder by screenshot encoding option.
    /// </summary>
    public DiscordBotNotifier(
        HttpClient httpClient,
        string botToken,
        IEnumerable<DiscordBotTarget> targets,
        string messageFormat,
        string imageFormat
    )
    {
        _httpClient = httpClient;
        _botToken = botToken?.Trim() ?? string.Empty;
        _useEmbed = DiscordBotMessageFormats.IsEmbed(messageFormat);
        _targets = targets?
            .Where(target => !string.IsNullOrWhiteSpace(target?.Id))
            .Select(target => new TargetEntry(target.Type, target.Id.Trim(), target.DisplayName))
            .ToList() ?? [];

        // Consistent with DiscordWebhookNotifier: screenshot encoding options come from the same drop-down box, falling back to JPEG when not recognized
        var format = string.IsNullOrWhiteSpace(imageFormat)
            ? nameof(DiscordWebhookNotifier.ImageEncoderEnum.Jpeg)
            : imageFormat;
        _imageFormat = format.ToLower();
        _imageEncoder = format switch
        {
            nameof(DiscordWebhookNotifier.ImageEncoderEnum.Png) => new PngEncoder(),
            nameof(DiscordWebhookNotifier.ImageEncoderEnum.WebP) => new WebpEncoder(),
            _ => new JpegEncoder(),
        };

        _apiClient = new DiscordBotApiClient(httpClient, _botToken);
    }

    public string Name { get; set; } = "Discord Bot";

    /// <summary>
    /// Sent target by target. If a single target fails, only a warning will be recorded and the process will continue. If all targets fail, an exception will be thrown to the caller.
    /// This prevents the notification manager from falsely reporting success, and also prevents one bad target from blocking other targets.
    /// </summary>
    public async Task SendAsync(BaseNotificationData content)
    {
        if (string.IsNullOrWhiteSpace(_botToken))
            throw new NotifierException("Discord bot Token not set");

        if (_targets.Count == 0)
            throw new NotifierException("Discord push target not set yet");

        // Screenshots are only encoded once and shared by multiple targets to avoid repeated compression.
        var fileName = content.Screenshot == null ? null : $"screenshot.{_imageFormat}";
        var attachment = content.Screenshot == null ? null : await EncodeScreenshotAsync(content.Screenshot);
        var payload = BuildPayload(content, fileName);

        var successCount = 0;
        var lastError = string.Empty;

        foreach (var target in _targets)
        {
            try
            {
                var channelId = DiscordBotTargetTypes.IsDirectMessage(target.Type)
                    ? await ResolveDirectMessageChannelAsync(target.Id)
                    : target.Id;
                await PostMessageAsync(channelId, payload, attachment, fileName);
                successCount++;
            }
            catch (System.Exception ex)
            {
                lastError = ex.Message;
                Logger.LogWarning("Discord push failed (target {target}), skipped the target: {ex}", DescribeTarget(target), ex.Message);
            }
        }

        if (successCount == 0)
            throw new NotifierException($"Discord push failed: {_targets.Count} targets all failed, final error: {lastError}");
    }

    /// <summary>
    /// Parse user's private message channel ID with caching and concurrency protection (double check + semaphore).
    /// </summary>
    private async Task<string> ResolveDirectMessageChannelAsync(string userId)
    {
        if (_directMessageChannels.TryGetValue(userId, out var cached))
        {
            return cached;
        }

        await _directMessageLock.WaitAsync();
        try
        {
            if (_directMessageChannels.TryGetValue(userId, out cached))
            {
                return cached;
            }

            var channelId = await _apiClient.CreateDirectMessageChannelAsync(userId);
            if (string.IsNullOrEmpty(channelId))
            {
                throw new NotifierException($"Unable to parse the private message channel of user {userId}");
            }

            _directMessageChannels[userId] = channelId;
            return channelId;
        }
        finally
        {
            _directMessageLock.Release();
        }
    }

    /// <summary>
    /// Send the message to the specified channel (either channel ID or private message channel ID works).
    /// </summary>
    private async Task PostMessageAsync(string channelId, Dictionary<string, object> payload, byte[]? attachment, string? fileName)
    {
        HttpContent requestContent;

        if (attachment != null && fileName != null)
        {
            var multipart = new MultipartFormDataContent("boundary");
            var imageContent = new ByteArrayContent(attachment);
            imageContent.Headers.ContentType = MediaTypeHeaderValue.Parse($"image/{_imageFormat}");
            multipart.Add(imageContent, "files[0]", fileName);
            multipart.Add(JsonContent.Create(payload), "payload_json");
            requestContent = multipart;
        }
        else
        {
            requestContent = JsonContent.Create(payload);
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, $"{ApiBase}/channels/{channelId}/messages")
        {
            Content = requestContent,
        };
        request.Headers.TryAddWithoutValidation("Authorization", $"Bot {_botToken}");

        using var response = await _httpClient.SendAsync(request);
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var body = await response.Content.ReadAsStringAsync();
        var detail = DiscordBotApiClient.ExtractErrorMessage(body) ?? response.ReasonPhrase ?? "unknown error";
        throw new NotifierException($"Discord push failed ({(int)response.StatusCode}): {detail}");
    }

    /// <summary>
    /// Encode the screenshot into a byte array according to the configured encoder.
    /// </summary>
    private async Task<byte[]> EncodeScreenshotAsync(Image<Rgb24> screenshot)
    {
        using var ms = new MemoryStream();
        await screenshot.SaveAsync(ms, _imageEncoder);
        return ms.ToArray();
    }

    /// <summary>
    /// The target name used in the log: the display name takes precedence, otherwise the ID is returned.
    /// </summary>
    private static string DescribeTarget(TargetEntry target)
    {
        return string.IsNullOrWhiteSpace(target.DisplayName) ? target.Id : target.DisplayName;
    }

    /// <summary>
    /// Assemble the message body. The content field is used for plain text and the embeds field is used for embedding. Both cannot appear in the same message at the same time.
    /// </summary>
    private Dictionary<string, object> BuildPayload(BaseNotificationData content, string? fileName)
    {
        var payload = _useEmbed
            ? BuildEmbedPayload(content, fileName)
            : new Dictionary<string, object> { ["content"] = BuildContent(content) };

        if (fileName != null)
        {
            payload["attachments"] = new List<object> { new { id = 0, filename = fileName } };
        }

        return payload;
    }

    /// <summary>
    /// Assemble the embedded card. Embeds have independent length limits, and body text and footers are truncated separately.
    /// </summary>
    private static Dictionary<string, object> BuildEmbedPayload(BaseNotificationData content, string? fileName)
    {
        var embed = new Dictionary<string, object>
        {
            ["description"] = BuildEmbedDescription(content),
            ["color"] = EmbedColor,
            ["footer"] = new { text = BuildFooter(content) },
            ["timestamp"] = content.Timestamp.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ"),
        };

        // Embedded images reference attachments in the same message via attachment://
        if (fileName != null)
        {
            embed["image"] = new { url = $"attachment://{fileName}" };
        }

        return new Dictionary<string, object> { ["embeds"] = new List<object> { embed } };
    }

    /// <summary>
    /// Embed text. The embed must have at least one non-empty field. If the text is empty, use events/results to avoid being rejected by Discord.
    /// </summary>
    private static string BuildEmbedDescription(BaseNotificationData content)
    {
        var message = content.Message?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(message))
        {
            return BuildFooter(content);
        }

        return message.Length > MaxEmbedDescriptionLength
            ? message[..(MaxEmbedDescriptionLength - TruncatedSuffix.Length)] + TruncatedSuffix
            : message;
    }

    /// <summary>
    /// Assemble footer text (event | result), truncated when upper limit is exceeded.
    /// </summary>
    private static string BuildFooter(BaseNotificationData content)
    {
        var footer = $"{content.Event} | {content.Result}";
        return footer.Length > MaxEmbedFooterLength ? footer[..MaxEmbedFooterLength] : footer;
    }

    /// <summary>
    /// Assemble the message body: body, event/result, and timestamp.
    /// Discord has a 2000-character upper limit for a single message body. If the text is too long, it will be truncated and the footer information will be retained.
    /// </summary>
    public static string BuildContent(BaseNotificationData content)
    {
        ArgumentNullException.ThrowIfNull(content);

        var footer = $"-# {content.Event} | {content.Result}\n-# {content.Timestamp}";
        var message = content.Message?.Trim() ?? string.Empty;

        // Reserve the footer length and truncate the text when it is too long to ensure that the entire message does not exceed the Discord limit
        var budget = MaxContentLength - footer.Length - 1;
        if (budget < 0)
        {
            budget = 0;
        }

        if (message.Length > budget)
        {
            message = budget > TruncatedSuffix.Length
                ? message[..(budget - TruncatedSuffix.Length)] + TruncatedSuffix
                : message[..budget];
        }

        var body = string.IsNullOrEmpty(message) ? footer : $"{message}\n{footer}";
        return body.Length > MaxContentLength ? body[..MaxContentLength] : body;
    }
}
