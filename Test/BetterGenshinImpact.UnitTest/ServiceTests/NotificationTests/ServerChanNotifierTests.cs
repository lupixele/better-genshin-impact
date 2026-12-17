using System.Net;
using System.Net.Http;
using System.Text;
using BetterGenshinImpact.Service.Notification.Model;
using BetterGenshinImpact.Service.Notifier;
using BetterGenshinImpact.Service.Notifier.Exception;

namespace BetterGenshinImpact.UnitTest.ServiceTests.NotificationTests;

/// <summary>
/// Checks the ServerChan notifier's constraints on Max/SC3/Turbo routing, form payload, and error handling at HTTP boundaries and does not send notifications externally.
/// </summary>
public class ServerChanNotifierTests
{
    /// <summary>
    /// ServerChan Max SendKey should be routed to max.ft07.com and be strictly case-preserving while sending a compatible form payload.
    /// </summary>
    [Fact]
    public async Task SendAsync_MaxSendKey_PostsToMaxEndpointAndPreservesCase()
    {
        const string sendKey = "scx-12345-AbCdEfGhIjKlMnOpQrStUvWx";
        using var handler = new RecordingHandler();
        using var client = new HttpClient(handler);
        var notifier = new ServerChanNotifier(client, sendKey);
        var timestamp = new DateTime(2026, 12, 5, 17, 30, 0);

        await notifier.SendAsync(new BaseNotificationData
        {
            Message = "测试通知消息 & 特殊字符",
            Timestamp = timestamp
        });

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://12345.max.ft07.com/scx-12345-AbCdEfGhIjKlMnOpQrStUvWx.send", request.Url);
        Assert.Equal("application/x-www-form-urlencoded", request.MediaType);
        Assert.Equal("utf-8", request.CharSet);

        var form = ParseFormUrlEncoded(request.Body!);
        Assert.Equal("BetterGI·更好的原神", form["title"]);
        Assert.Contains("**时间**: 2026-12-05 17:30:00", form["desp"]);
        Assert.Contains("**消息**: 测试通知消息 & 特殊字符", form["desp"]);
    }

    /// <summary>
    /// When SendKey contains whitespace characters before and after, it should be trimmed before routing.
    /// </summary>
    [Fact]
    public async Task SendAsync_MaxSendKeyWithWhitespace_TrimsAndPostsToMaxEndpoint()
    {
        using var handler = new RecordingHandler();
        using var client = new HttpClient(handler);
        var notifier = new ServerChanNotifier(client, "  \t scx-12345-AbCdEfGhIjKlMnOpQrStUvWx \r\n ");

        await notifier.SendAsync(new BaseNotificationData { Message = "trim test" });

        var request = Assert.Single(handler.Requests);
        Assert.Equal("https://12345.max.ft07.com/scx-12345-AbCdEfGhIjKlMnOpQrStUvWx.send", request.Url);
    }

    /// <summary>
    /// ServerChan Max SendKey's UID boundaries (1 to 20 digit positive integers) should be routed correctly and case preserved.
    /// </summary>
    [Theory]
    [InlineData("scx-1-a", "https://1.max.ft07.com/scx-1-a.send")]
    [InlineData("scx-12345678901234567890-AbC-123", "https://12345678901234567890.max.ft07.com/scx-12345678901234567890-AbC-123.send")]
    public async Task SendAsync_MaxSendKeyUidBoundaries_PostsToExpectedEndpoint(string sendKey, string expectedUrl)
    {
        using var handler = new RecordingHandler();
        using var client = new HttpClient(handler);
        var notifier = new ServerChanNotifier(client, sendKey);

        await notifier.SendAsync(new BaseNotificationData { Message = "boundary test" });

        var request = Assert.Single(handler.Requests);
        Assert.Equal(expectedUrl, request.Url);
    }

    /// <summary>
    /// ServerChan3 (sctp) SendKey should continue routing to push.ft07.com.
    /// </summary>
    [Fact]
    public async Task SendAsync_Sc3SendKey_PostsToSc3Endpoint()
    {
        const string sendKey = "sctp12345tAbCdEf";
        using var handler = new RecordingHandler();
        using var client = new HttpClient(handler);
        var notifier = new ServerChanNotifier(client, sendKey);

        await notifier.SendAsync(new BaseNotificationData { Message = "sc3 test" });

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://12345.push.ft07.com/send/sctp12345tAbCdEf.send", request.Url);
    }

    /// <summary>
    /// ServerChan Turbo (SCT) SendKey should continue to be routed to sctapi.ftqq.com.
    /// </summary>
    [Fact]
    public async Task SendAsync_TurboSendKey_PostsToTurboEndpoint()
    {
        const string sendKey = "SCT12345TAbCdEf";
        using var handler = new RecordingHandler();
        using var client = new HttpClient(handler);
        var notifier = new ServerChanNotifier(client, sendKey);

        await notifier.SendAsync(new BaseNotificationData { Message = "turbo test" });

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://sctapi.ftqq.com/SCT12345TAbCdEf.send", request.Url);
    }

    /// <summary>
    /// Illegal scx-SendKey must explicitly throw an exception, never fall back silently to sctapi.ftqq.com, and must not reveal the original Key in the error message.
    /// </summary>
    [Theory]
    [InlineData("scx-0-abc")]
    [InlineData("scx-01-abc")]
    [InlineData("scx-abc-def")]
    [InlineData("scx-1-")]
    [InlineData("scx-1")]
    [InlineData("scx-")]
    [InlineData("scx-123456789012345678901-abc")]
    [InlineData("scx-123-abc\ndef")]
    public async Task SendAsync_InvalidMaxSendKey_ThrowsWithoutFallbackOrKeyLeak(string invalidKey)
    {
        using var handler = new RecordingHandler();
        using var client = new HttpClient(handler);
        var notifier = new ServerChanNotifier(client, invalidKey);

        var exception = await Assert.ThrowsAsync<NotifierException>(() =>
            notifier.SendAsync(new BaseNotificationData { Message = "invalid max test" }));

        Assert.Empty(handler.Requests);
        Assert.DoesNotContain(invalidKey, exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("sctapi.ftqq.com", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Illegal sctp SendKey must explicitly throw an exception, never fall back to sctapi.ftqq.com, and must not leak the original Key.
    /// </summary>
    [Theory]
    [InlineData("sctpabc")]
    [InlineData("sctp12345")]
    [InlineData("sctptabc")]
    [InlineData("sctp")]
    public async Task SendAsync_InvalidSc3SendKey_ThrowsWithoutFallbackOrKeyLeak(string invalidKey)
    {
        using var handler = new RecordingHandler();
        using var client = new HttpClient(handler);
        var notifier = new ServerChanNotifier(client, invalidKey);

        var exception = await Assert.ThrowsAsync<NotifierException>(() =>
            notifier.SendAsync(new BaseNotificationData { Message = "invalid sc3 test" }));

        Assert.Empty(handler.Requests);
        Assert.DoesNotContain(invalidKey, exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// An empty string or a SendKey containing only whitespace characters should throw an exception without making a network request.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\r\n")]
    public async Task SendAsync_EmptyOrWhitespaceSendKey_ThrowsNotifierException(string emptyKey)
    {
        using var handler = new RecordingHandler();
        using var client = new HttpClient(handler);
        var notifier = new ServerChanNotifier(client, emptyKey);

        await Assert.ThrowsAsync<NotifierException>(() =>
            notifier.SendAsync(new BaseNotificationData { Message = "empty key test" }));

        Assert.Empty(handler.Requests);
    }

    /// <summary>
    /// The server should throw an exception when returning a non-successful status code, and the error message must not contain SendKey.
    /// </summary>
    [Fact]
    public async Task SendAsync_HttpErrorStatus_ThrowsNotifierExceptionWithoutKeyLeak()
    {
        const string sendKey = "scx-12345-AbCdEfGhIjKlMnOpQrStUvWx";
        using var handler = new RecordingHandler { StatusCode = HttpStatusCode.InternalServerError };
        using var client = new HttpClient(handler);
        var notifier = new ServerChanNotifier(client, sendKey);

        var exception = await Assert.ThrowsAsync<NotifierException>(() =>
            notifier.SendAsync(new BaseNotificationData { Message = "http error test" }));

        Assert.Single(handler.Requests);
        Assert.Contains("InternalServerError", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(sendKey, exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// If the underlying HTTP exception message contains SendKey, it should be desensitized when packaged as NotifierException to avoid credential leakage.
    /// </summary>
    [Fact]
    public async Task SendAsync_TransportExceptionContainingSendKey_MasksKeyInNotifierException()
    {
        const string sendKey = "scx-12345-AbCdEfGhIjKlMnOpQrStUvWx";
        using var handler = new RecordingHandler
        {
            ExceptionToThrow = new HttpRequestException($"Request failed for https://12345.max.ft07.com/{sendKey}.send")
        };
        using var client = new HttpClient(handler);
        var notifier = new ServerChanNotifier(client, sendKey);

        var exception = await Assert.ThrowsAsync<NotifierException>(() =>
            notifier.SendAsync(new BaseNotificationData { Message = "transport error test" }));

        Assert.DoesNotContain(sendKey, exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Parse application/x-www-form-urlencoded form payloads for field-by-field assertions.
    /// </summary>
    private static Dictionary<string, string> ParseFormUrlEncoded(string body)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in body.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var idx = pair.IndexOf('=');
            if (idx < 0)
            {
                result[Uri.UnescapeDataString(pair)] = string.Empty;
            }
            else
            {
                var key = Uri.UnescapeDataString(pair[..idx]);
                var value = Uri.UnescapeDataString(pair[(idx + 1)..]);
                result[key] = value;
            }
        }

        return result;
    }

    /// <summary>
    /// Intercept and record the actual HTTP requests made to avoid accessing external networks during testing.
    /// </summary>
    private sealed class RecordingHandler : HttpMessageHandler
    {
        /// <summary>A list of requests recorded in the order they were sent. </summary>
        public List<CapturedRequest> Requests { get; } = [];

        /// <summary>The HTTP status code of the simulated response. </summary>
        public HttpStatusCode StatusCode { get; init; } = HttpStatusCode.OK;

        /// <summary> Optional underlying transmission exception, used to verify exception desensitization logic. </summary>
        public System.Exception? ExceptionToThrow { get; init; }

        /// <summary>Record the request information and return the preset response. </summary>
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content == null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add(new CapturedRequest
            {
                Method = request.Method,
                Url = request.RequestUri?.AbsoluteUri ?? string.Empty,
                MediaType = request.Content?.Headers.ContentType?.MediaType,
                CharSet = request.Content?.Headers.ContentType?.CharSet,
                Body = body
            });

            if (ExceptionToThrow != null)
            {
                throw ExceptionToThrow;
            }

            return new HttpResponseMessage(StatusCode)
            {
                Content = new StringContent("{\"code\":0,\"message\":\"\",\"data\":{}}", Encoding.UTF8, "application/json")
            };
        }
    }

    /// <summary>A snapshot of captured HTTP requests for use in testing assertions. </summary>
    private sealed class CapturedRequest
    {
        /// <summary>HTTP request method. </summary>
        public HttpMethod Method { get; init; } = HttpMethod.Post;

        /// <summary>Full request URL. </summary>
        public string Url { get; init; } = string.Empty;

        /// <summary>The media type of the request body. </summary>
        public string? MediaType { get; init; }

        /// <summary>The character set of the request body. </summary>
        public string? CharSet { get; init; }

        /// <summary>Original request body content. </summary>
        public string? Body { get; init; }
    }
}
