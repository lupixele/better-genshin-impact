using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using BetterGenshinImpact.Service.Notification.Model;
using BetterGenshinImpact.Service.Notifier;
using BetterGenshinImpact.Service.Notifier.Exception;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace BetterGenshinImpact.UnitTest.ServiceTests.NotificationTests;

/// <summary>
/// Check the real image content and message sequence of Telegram notifications at HTTP boundaries and do not send notifications externally.
/// </summary>
public class TelegramNotifierTests
{
    /// <summary>
    /// After the PNG limit for high-resolution, high-entropy screenshots is exceeded, an image that meets the sendPhoto size limit should be uploaded.
    /// </summary>
    [Theory]
    [InlineData(3840, 2160)]
    [InlineData(6000, 4000)]
    public async Task SendAsync_OversizedScreenshot_UploadsPhotoWithinLimit(int width, int height)
    {
        using var screenshot = CreateNoiseImage(width, height);
        using var originalPng = new MemoryStream();
        await screenshot.SaveAsPngAsync(originalPng);
        Assert.True(originalPng.Length > 10 * 1024 * 1024);
        var originalPixel = screenshot[0, 0];
        using var handler = new RecordingHandler();
        using var client = new HttpClient(handler);
        using var notifier = new TelegramNotifier(client, "test-token", "test-chat");

        await notifier.SendAsync(new BaseNotificationData { Message = "截图通知", Screenshot = screenshot });

        var request = Assert.Single(handler.Requests);
        Assert.Equal("/bottest-token/sendPhoto", request.Path);
        Assert.Equal("test-chat", request.ChatId);
        Assert.Equal("截图通知", request.Caption);
        Assert.InRange(request.Photo!.Length, 1, 10 * 1024 * 1024);
        Assert.Equal("JPEG", Image.DetectFormat(request.Photo).Name);
        Assert.Equal("image.jpg", request.FileName);
        using var uploaded = Image.Load<Rgb24>(request.Photo);
        Assert.True(uploaded.Width <= width && uploaded.Height <= height);
        Assert.Equal(width, screenshot.Width);
        Assert.Equal(height, screenshot.Height);
        Assert.Equal(originalPixel, screenshot[0, 0]);
    }

    /// <summary>
    /// Screenshots within the limit continue to use lossless PNG, retaining the original pixels and short text caption.
    /// </summary>
    [Fact]
    public async Task SendAsync_SmallScreenshot_PreservesPngAndCaption()
    {
        using var screenshot = new Image<Rgb24>(64, 32, new Rgb24(12, 34, 56));
        using var handler = new RecordingHandler();
        using var client = new HttpClient(handler);
        using var notifier = new TelegramNotifier(client, "test-token", "test-chat");

        await notifier.SendAsync(new BaseNotificationData { Message = "test", Screenshot = screenshot });

        var request = Assert.Single(handler.Requests);
        Assert.Equal("PNG", Image.DetectFormat(request.Photo!).Name);
        Assert.Equal("image.png", request.FileName);
        Assert.Equal("test", request.Caption);
        using var uploaded = Image.Load<Rgb24>(request.Photo!);
        Assert.Equal(64, uploaded.Width);
        Assert.Equal(32, uploaded.Height);
        Assert.Equal(screenshot[0, 0], uploaded[0, 0]);
    }

    /// <summary>
    /// Long text should continue to be sent separately after the image to avoid losing the text or exceeding the caption limit.
    /// </summary>
    [Fact]
    public async Task SendAsync_LongMessage_SendsPhotoThenText()
    {
        using var screenshot = new Image<Rgb24>(32, 32);
        var message = new string('a', 1024);
        using var handler = new RecordingHandler();
        using var client = new HttpClient(handler);
        using var notifier = new TelegramNotifier(client, "test-token", "test-chat");

        await notifier.SendAsync(new BaseNotificationData { Message = message, Screenshot = screenshot });

        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal("/bottest-token/sendPhoto", handler.Requests[0].Path);
        Assert.Null(handler.Requests[0].Caption);
        Assert.Equal("/bottest-token/sendMessage", handler.Requests[1].Path);
        using var body = JsonDocument.Parse(handler.Requests[1].Body!);
        Assert.Equal(message, body.RootElement.GetProperty("text").GetString());
    }

    /// <summary>
    /// Notifications without screenshots will still only send text.
    /// </summary>
    [Fact]
    public async Task SendAsync_WithoutScreenshot_SendsTextOnly()
    {
        using var handler = new RecordingHandler();
        using var client = new HttpClient(handler);
        using var notifier = new TelegramNotifier(client, "test-token", "test-chat");

        await notifier.SendAsync(new BaseNotificationData { Message = "text only" });

        var request = Assert.Single(handler.Requests);
        Assert.Equal("/bottest-token/sendMessage", request.Path);
        Assert.Null(request.Photo);
    }

    /// <summary>
    /// When the picture interface fails to return, it still reports an exception to the caller, and the failure cannot be regarded as a successful transmission.
    /// </summary>
    [Fact]
    public async Task SendAsync_PhotoRequestFails_PropagatesError()
    {
        using var screenshot = new Image<Rgb24>(32, 32);
        using var handler = new RecordingHandler { StatusCode = HttpStatusCode.Forbidden };
        using var client = new HttpClient(handler);
        using var notifier = new TelegramNotifier(client, "test-token", "test-chat");

        await Assert.ThrowsAsync<NotifierException>(() => notifier.SendAsync(
            new BaseNotificationData { Message = "test", Screenshot = screenshot }));

        Assert.Single(handler.Requests);
    }

    /// <summary>
    /// Random RGB pixels with a fixed seed are used to reliably reproduce PNGs larger than 10 MiB.
    /// </summary>
    private static Image<Rgb24> CreateNoiseImage(int width, int height)
    {
        var pixels = new byte[width * height * 3];
        new Random(42).NextBytes(pixels);
        return Image.LoadPixelData<Rgb24>(pixels, width, height);
    }

    /// <summary>
    /// Save the actual request encoded and simulate Telegram's image size rejection conditions.
    /// </summary>
    private sealed class RecordingHandler : HttpMessageHandler
    {
        /// <summary>Record requests in the order they were actually sent. </summary>
        public List<CapturedRequest> Requests { get; } = [];

        /// <summary>The HTTP status code returned when the limit has not been exceeded. </summary>
        public HttpStatusCode StatusCode { get; init; } = HttpStatusCode.OK;

        /// <summary>Only intercepts the network layer, and uses production implementation for image encoding and notification sending processes. </summary>
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var captured = new CapturedRequest { Path = request.RequestUri!.AbsolutePath };
            if (request.Content is MultipartFormDataContent multipart)
            {
                foreach (var part in multipart)
                {
                    switch (part.Headers.ContentDisposition!.Name!.Trim('"'))
                    {
                        case "photo":
                            captured.Photo = await part.ReadAsByteArrayAsync(cancellationToken);
                            captured.FileName = part.Headers.ContentDisposition.FileName!.Trim('"');
                            break;
                        case "chat_id":
                            captured.ChatId = await part.ReadAsStringAsync(cancellationToken);
                            break;
                        case "caption":
                            captured.Caption = await part.ReadAsStringAsync(cancellationToken);
                            break;
                    }
                }
            }
            else
            {
                captured.Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            }

            Requests.Add(captured);
            var oversized = captured.Photo?.Length > 10 * 1024 * 1024;
            var status = oversized ? HttpStatusCode.BadRequest : StatusCode;
            return new HttpResponseMessage(status)
            {
                Content = new StringContent(status == HttpStatusCode.OK
                    ? "{\"ok\":true,\"result\":{}}"
                    : "{\"ok\":false,\"error_code\":400,\"description\":\"photo rejected\"}", Encoding.UTF8, "application/json")
            };
        }
    }

    /// <summary>Fields in the actual HTTP request for assertion checking. </summary>
    private sealed class CapturedRequest
    {
        /// <summary>Request path. </summary>
        public string Path { get; init; } = "";
        /// <summary>The actual encoding bytes of the image. </summary>
        public byte[]? Photo { get; set; }
        /// <summary>Upload file name. </summary>
        public string? FileName { get; set; }
        /// <summary>Target chat ID. </summary>
        public string? ChatId { get; set; }
        /// <summary>Picture caption. </summary>
        public string? Caption { get; set; }
        /// <summary>The JSON body of the plain text request. </summary>
        public string? Body { get; set; }
    }
}
