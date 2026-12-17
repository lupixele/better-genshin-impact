using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using BetterGenshinImpact.Service.Notification.Model;
using BetterGenshinImpact.Service.Notifier.Exception;
using BetterGenshinImpact.Service.Notifier.Interface;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace BetterGenshinImpact.Service.Notifier;

public class TelegramNotifier : INotifier, IDisposable
{
    // Standard URL prefix for the default Telegram API
    private const string DefaultApiUrl = "https://api.telegram.org/bot";

    /// <summary>
    /// Telegram sendPhoto has a size limit (10 MiB) for uploaded images.
    /// </summary>
    private const int MaxPhotoSize = 10 * 1024 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new()
        { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;

    /// <summary>
    ///     Telegram Robot Token
    /// </summary>
    public string TelegramBotToken { get; set; }

    /// <summary>
    ///     Telegram chat ID
    /// </summary>
    public string TelegramChatId { get; set; }

    /// <summary>
    ///     Telegram API base URL
    /// </summary>
    public string TelegramApiBaseUrl { get; set; }

    /// <summary>
    ///     Proxy Address
    /// </summary>
    public string ProxyUrl { get; set; }

    /// <summary>
    ///     Whether to enable proxy
    /// </summary>
    public bool ProxyEnabled { get; set; }

    /// <summary>
    ///     Notifier name
    /// </summary>
    public string Name { get; set; } = "Telegram";

    /// <summary>
    ///     Create a new Telegram notifier instance
    /// </summary>
    /// <param name="httpClient"> Optional HttpClient, if not provided a new one will be created </param>
    /// <param name="telegramBotToken">Telegram Robot Token</param>
    /// <param name="telegramChatId">Telegram Chat ID</param>
    /// <param name="telegramApiBaseUrl">Customize the Telegram API basic URL (you can only fill in the domain name, such as "xxx.xxx.xxx"), if it is empty, the default URL will be used</param>
    /// <param name="proxyUrl">Proxy address (optional, format: http://127.0.0.1:7890）</param>
    /// <param name="proxyEnabled">Whether to enable proxy</param>
    public TelegramNotifier(
        HttpClient? httpClient = null,
        string telegramBotToken = "",
        string telegramChatId = "",
        string telegramApiBaseUrl = "",
        string proxyUrl = "",
        bool proxyEnabled = false)
    {
        TelegramBotToken = telegramBotToken;
        TelegramChatId = telegramChatId;
        ProxyUrl = proxyUrl;
        ProxyEnabled = proxyEnabled;

        if (httpClient != null)
        {
            _httpClient = httpClient;
            _ownsHttpClient = false;
        }
        else
        {
            var handler = new HttpClientHandler();
            if (proxyEnabled && !string.IsNullOrEmpty(proxyUrl))
                try
                {
                    handler.Proxy = new WebProxy(proxyUrl);
                    handler.UseProxy = true;
                }
                catch (UriFormatException ex)
                {
                    // Throws an exception to notify the caller of a configuration error
                    throw new NotifierException($"Invalid Telegram proxy URL format: {proxyUrl}. Details: {ex.Message}");
                }

            _httpClient = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
            _ownsHttpClient = true;
        }

        TelegramApiBaseUrl = FormatApiBaseUrl(telegramApiBaseUrl);
    }

    public void Dispose()
    {
        if (_ownsHttpClient) _httpClient.Dispose();
    }

    public async Task SendAsync(BaseNotificationData content)
    {
        if (string.IsNullOrEmpty(TelegramBotToken)) throw new NotifierException("Telegram bot token is not set");
        if (string.IsNullOrEmpty(TelegramChatId)) throw new NotifierException("Telegram chat ID is not set");
        if (string.IsNullOrEmpty(content.Message)) throw new NotifierException("No message content to send");

        try
        {
            if (content.Screenshot != null)
            {
                await SendImageMessageAsync(content.Screenshot, content.Message.Length < 1024 ? content.Message : null);
                if (content.Message.Length < 1024) return;
            }

            await SendTextMessageAsync(content.Message);
        }
        catch (HttpRequestException ex)
        {
            throw new NotifierException("Network error sending Telegram notification: " + ex.Message);
        }
        catch (TaskCanceledException)
        {
            throw new NotifierException("Telegram API request timed out. Check your internet connection.");
        }
        catch (System.Exception ex) when (ex is not NotifierException)
        {
            throw new NotifierException("Error sending Telegram notification: " + ex.Message);
        }
    }

    private async Task SendImageMessageAsync(Image<Rgb24> image, string? caption)
    {
        var endpoint = $"{TelegramApiBaseUrl}{TelegramBotToken}/sendPhoto";
        using var memoryStream = new MemoryStream();
        await image.SaveAsPngAsync(memoryStream);
        var fileName = "image.png";
        var mediaType = "image/png";

        // Ordinary screenshots are retained as PNG; when the limit is exceeded, they are converted to JPEG, and whether to continue reducing is determined based on the actual encoding length.
        if (memoryStream.Length > MaxPhotoSize)
        {
            // Notification screenshots may be shared by multiple channels, and only copies are processed to avoid changing the original image received by other notifiers.
            using var photo = image.Clone();
            var encoder = new JpegEncoder { Quality = 85, SkipMetadata = true };
            while (true)
            {
                memoryStream.SetLength(0);
                memoryStream.Position = 0;
                await photo.SaveAsJpegAsync(memoryStream, encoder);
                if (memoryStream.Length <= MaxPhotoSize) break;

                // Higher resolution screenshots may still be oversized after JPEG encoding, keeping the ratio and gradually reducing the size.
                photo.Mutate(context => context.Resize(
                    Math.Max(1, (int)(photo.Width * 0.8)), Math.Max(1, (int)(photo.Height * 0.8))));
            }

            fileName = "image.jpg";
            mediaType = "image/jpeg";
        }

        memoryStream.Position = 0;

        var photoContent = new StreamContent(memoryStream);
        photoContent.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        using var content = new MultipartFormDataContent
        {
            { photoContent, "photo", fileName },
            { new StringContent(TelegramChatId), "chat_id" }
        };
        if (!string.IsNullOrEmpty(caption)) content.Add(new StringContent(caption), "caption");

        await SendRequestAsync(endpoint, content, "image");
    }

    private async Task SendTextMessageAsync(string message)
    {
        var endpoint = $"{TelegramApiBaseUrl}{TelegramBotToken}/sendMessage";
        var json = JsonSerializer.Serialize(new
        {
            chat_id = TelegramChatId,
            text = message,
            disable_web_page_preview = true
        }, JsonOptions);

        var content = new StringContent(json, Encoding.UTF8, "application/json");
        await SendRequestAsync(endpoint, content, "text");
    }

    private async Task SendRequestAsync(string endpoint, HttpContent content, string type)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = content };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("BetterGenshinImpact", "1.0"));

        var response = await _httpClient.SendAsync(request);
        var responseContent = await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode)
            throw new NotifierException($"Telegram {type} message failed: {response.StatusCode}, {responseContent}");

        var (isSuccess, errorCode, errorDescription) = ValidateApiResponse(responseContent);
        if (!isSuccess)
        {
            var msg = errorCode switch
            {
                400 => "Please send a message to the bot first and check that the chat ID is correct.",
                401 => "Telegram bot token is incorrect.",
                404 => $"Telegram API not found (404). Please verify your bot token is correct. URL: {endpoint}",
                _ => $"Telegram API error: {errorDescription} (Code: {errorCode})"
            };
            throw new NotifierException(msg);
        }
    }

    private static string FormatApiBaseUrl(string apiBaseUrl)
    {
        if (string.IsNullOrEmpty(apiBaseUrl)) return DefaultApiUrl;
        var url = apiBaseUrl.Trim();
        if (!url.StartsWith("http://") && !url.StartsWith("https://")) url = "https://" + url;
        if (!url.EndsWith("/")) url += "/";
        if (!url.EndsWith("/bot")) url += "bot";
        return url;
    }

    private static (bool isSuccess, int errorCode, string errorDescription) ValidateApiResponse(string responseJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(responseJson);
            var root = doc.RootElement;
            if (root.TryGetProperty("ok", out var okElement) && okElement.GetBoolean())
                return (true, 0, string.Empty);

            var errorDescription = root.TryGetProperty("description", out var desc)
                ? desc.GetString()
                : "Unknown Telegram API error";
            var errorCode = root.TryGetProperty("error_code", out var code) ? code.GetInt32() : 0;
            return (false, errorCode, errorDescription ?? "");
        }
        catch (JsonException ex)
        {
            return (false, 0, "Failed to parse API response: " + ex.Message);
        }
    }

    
}
