using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Configuration;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Tts;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.QuestVoiceTests;

/// <summary>Production HTTP adapter real protocol/audio contract testing; isolated response does not represent model inference acceptance. </summary>
public sealed class HttpSpeechProviderTests
{
    /// <summary>The request does not contain a GPT file. </summary>
    private static TtsRequest Request => new("你好，A&B？", new("普通声线", "", "", []));
    /// <summary>Reverse proxy sub-path and independent parameters. </summary>
    private static AppSettings Settings(string id) => new(".", new("https://service.test/proxy/"), new(1, 1, 4),
        new("普通", "", "", "", ""), new("."), Provider: new(id, "remote", id switch
        { "voicevox" => "4", "vits-simple-api" => "BERT-VITS2:7", _ => "custom" }),
        Extra: new(Language: "zh", Model: "custom-model", ApiKey: "test-secret", Rate: 1.25, Pitch: .05));
    /// <summary>Bounded non-silent PCM16 sample, protocol testing does not rely on private audio. </summary>
    private static byte[] Wav()
    {
        using var memory = new MemoryStream();
        using var writer = new BinaryWriter(memory);
        writer.Write("RIFF"u8); writer.Write(52); writer.Write("WAVEfmt "u8); writer.Write(16);
        writer.Write((short)1); writer.Write((short)1); writer.Write(24000); writer.Write(48000);
        writer.Write((short)2); writer.Write((short)16); writer.Write("data"u8); writer.Write(16);
        for (var i = 0; i < 8; i++) writer.Write((short)(i * 100));
        return memory.ToArray();
    }
    /// <summary>The HTTP response is owned and released by each call. </summary>
    private static HttpResponseMessage Audio() => new(HttpStatusCode.OK) { Content = new ByteArrayContent(Wav()) };
    /// <summary>JSON does not need to copy the server implementation. </summary>
    private static HttpResponseMessage Json(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
    /// <summary>The only isolated network boundary, the rest are production components. </summary>
    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        /// <summary>Observe the actual requests made. </summary>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => send(request, token);
    }
    /// <summary>Use production-derived classes to enforce the same set of lifecycle contracts. </summary>
    private static HttpSpeechProvider Create(string id, Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
    {
        HttpClient Client(TimeoutSettings _) => new(new Handler(send));
        return id switch { "voicevox" => new VoicevoxTtsProvider(Client), "vits-simple-api" => new VitsSimpleApiTtsProvider(Client),
            _ => new OpenAiSpeechTtsProvider(Client) };
    }

    /// <summary>VOICEVOX retains the queried accent data and synthesizes it with style ID without misuse of speaker UUID. </summary>
    [Fact]
    public async Task VoicevoxQueriesThenSynthesizesWithSelectedStyle()
    {
        var calls = 0;
        using var provider = Create("voicevox", async (message, ct) =>
        {
            Assert.Equal(HttpMethod.Post, message.Method);
            Assert.StartsWith("https://service.test/proxy/", message.RequestUri!.AbsoluteUri);
            if (++calls == 1)
            {
                Assert.Contains("audio_query?speaker=4&text=", message.RequestUri.AbsoluteUri);
                Assert.Contains("A%26B", message.RequestUri.AbsoluteUri);
                return Json("{\"accent_phrases\":[{\"marker\":42}],\"speedScale\":1}");
            }
            Assert.EndsWith("synthesis?speaker=4", message.RequestUri.AbsoluteUri);
            using var json = JsonDocument.Parse(await message.Content!.ReadAsStringAsync(ct));
            Assert.Equal(42, json.RootElement.GetProperty("accent_phrases")[0].GetProperty("marker").GetInt32());
            Assert.Equal(1.25, json.RootElement.GetProperty("speedScale").GetDouble());
            Assert.Equal(.05, json.RootElement.GetProperty("pitchScale").GetDouble());
            return Audio();
        });
        var result = await provider.SynthesizeAsync(Settings("voicevox"), Request, null, default);
        Assert.Equal(2, calls); Assert.Equal(Wav(), result.Wav); Assert.Equal(24000, result.SampleRate);
    }

    /// <summary>The sound list only contains synthesizable talk styles. </summary>
    [Fact]
    public async Task VoicevoxEnumeratesTalkStyles()
    {
        using var provider = Create("voicevox", (_, _) => Task.FromResult(Json("""
            [{"name":"話者","styles":[{"id":1,"name":"普通"},{"id":2,"name":"歌","type":"sing"}]}]
            """)));
        var voices = await provider.GetVoicesAsync(Settings("voicevox"), default);
        Assert.Equal("1", Assert.Single(voices).Id);
        Assert.Contains("話者", voices[0].DisplayName);
    }

    /// <summary>The model type is retained in the profile sound, and the POST JSON and X-API-KEY satisfy the current service interface. </summary>
    [Fact]
    public async Task VitsSendsModelIdLanguageAndInverseRateWithHeaderKey()
    {
        using var provider = Create("vits-simple-api", async (message, ct) =>
        {
            Assert.Equal("https://service.test/proxy/voice/bert-vits2", message.RequestUri!.AbsoluteUri);
            Assert.Equal("test-secret", Assert.Single(message.Headers.GetValues("X-API-KEY")));
            Assert.Equal("application/json", message.Content!.Headers.ContentType!.ToString());
            using var json = JsonDocument.Parse(await message.Content!.ReadAsStringAsync(ct));
            Assert.Equal(7, json.RootElement.GetProperty("id").GetInt32());
            Assert.Equal("zh", json.RootElement.GetProperty("lang").GetString());
            Assert.Equal(.8, json.RootElement.GetProperty("length").GetDouble());
            Assert.False(json.RootElement.GetProperty("streaming").GetBoolean());
            Assert.Equal("wav", json.RootElement.GetProperty("format").GetString());
            return Audio();
        });
        Assert.Equal(Wav(), (await provider.SynthesizeAsync(Settings("vits-simple-api"), Request, null, default)).Wav);
    }

    /// <summary>Do not publish unsupported conversion/special emotion models as available voices. </summary>
    [Fact]
    public async Task VitsEnumerationKeepsModelTypesDistinct()
    {
        using var provider = Create("vits-simple-api", (_, _) => Task.FromResult(Json("""
            {"VITS":[{"id":0,"name":"A","lang":["zh"]}],"BERT-VITS2":[{"id":0,"name":"B","lang":["ja","en"]}],"HUBERT-VITS":[]}
            """)));
        var voices = await provider.GetVoicesAsync(Settings("vits-simple-api"), default);
        Assert.Equal(new[] { "VITS:0", "BERT-VITS2:0" }, voices.Select(x => x.Id));
    }

    /// <summary>Custom sounds, optional authentication and clear format, no GPT assets uploaded. </summary>
    [Theory]
    [InlineData("")]
    [InlineData("test-secret")]
    public async Task OpenAiSpeechSendsOptionalAuthentication(string key)
    {
        using var provider = Create("openai-speech", async (message, ct) =>
        {
            Assert.Equal("https://service.test/proxy/audio/speech", message.RequestUri!.AbsoluteUri);
            Assert.Equal(string.IsNullOrEmpty(key) ? null : "Bearer " + key, message.Headers.Authorization?.ToString());
            using var json = JsonDocument.Parse(await message.Content!.ReadAsStringAsync(ct));
            Assert.Equal("custom", json.RootElement.GetProperty("voice").GetString());
            Assert.Equal("custom-model", json.RootElement.GetProperty("model").GetString());
            Assert.Equal(Request.Text, json.RootElement.GetProperty("input").GetString());
            Assert.Equal("wav", json.RootElement.GetProperty("response_format").GetString());
            return Audio();
        });
        var settings = Settings("openai-speech");
        await provider.SynthesizeAsync(settings with { Extra = settings.Extra! with { ApiKey = key } }, Request, null, default);
        Assert.DoesNotContain("test-secret", settings.Extra!.ToString());
    }

    /// <summary>The original PCM must be supplemented with WAV according to the official 24k mono protocol, and odd responses are rejected. </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OpenAiPcmIsWrappedOrRejected(bool odd)
    {
        using var provider = Create("openai-speech", (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new ByteArrayContent(odd ? new byte[] { 1, 2, 3 } : new byte[] { 1, 2, 3, 4 }) }));
        var settings = Settings("openai-speech");
        settings = settings with { Extra = settings.Extra! with { Format = "pcm" } };
        if (odd) Assert.Equal(VoiceErrorCode.InvalidAudio, (await Assert.ThrowsAsync<VoiceException>(() => provider.SynthesizeAsync(settings, Request, null, default))).Code);
        else
        {
            var result = await provider.SynthesizeAsync(settings, Request, null, default);
            Assert.Equal(24000, result.SampleRate);
            Assert.Equal("Pcm16", result.SourceEncoding.ToString());
        }
    }

    /// <summary>Failure/cancellation of each engine does not pollute the next request, nor does it enter GPT Unknown. </summary>
    [Theory]
    [InlineData("voicevox")]
    [InlineData("vits-simple-api")]
    [InlineData("openai-speech")]
    public async Task CancelThenRejectThenRecover(string id)
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        using var provider = Create(id, async (message, token) =>
        {
            if (Interlocked.Increment(ref calls) == 1) { entered.SetResult(); await Task.Delay(Timeout.InfiniteTimeSpan, token); }
            if (calls == 2) return new(HttpStatusCode.Unauthorized) { Content = new StringContent("test-secret private-error") };
            return message.RequestUri!.AbsolutePath.EndsWith("audio_query") ? Json("{\"accent_phrases\":[]}") : Audio();
        });
        var settings = Settings(id);
        using var cancellation = new CancellationTokenSource();
        var pending = provider.SynthesizeAsync(settings, Request, null, cancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(3)); cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        var rejected = await Assert.ThrowsAsync<VoiceException>(() => provider.SynthesizeAsync(settings, Request, null, default));
        Assert.False(rejected.BackendUnknown); Assert.Contains("401", rejected.Message); Assert.DoesNotContain("test-secret", rejected.ToString());
        Assert.Equal(Wav(), (await provider.SynthesizeAsync(settings, Request, null, default)).Wav);
    }

    /// <summary>The single request timeout must be shorter than the larger composite total period. </summary>
    [Fact]
    public async Task RequestTimeoutAppliesWithinSynthesisDeadline()
    {
        using var provider = Create("openai-speech", async (_, token) => { await Task.Delay(Timeout.InfiniteTimeSpan, token); return Audio(); });
        var task = provider.SynthesizeAsync(Settings("openai-speech"), Request, null, default);
        var completed = await Task.WhenAny(task, Task.Delay(2500));
        Assert.Same(task, completed);
        Assert.Equal(VoiceErrorCode.Timeout, (await Assert.ThrowsAsync<VoiceException>(() => task)).Code);
    }

    /// <summary>Format errors and oversized responses were blocked before the player. </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InvalidOrOversizedAudioIsRejected(bool oversized)
    {
        using var provider = Create("openai-speech", (_, _) =>
        {
            var response = Json("not audio");
            if (oversized) response.Content.Headers.ContentLength = TtsAudioDecoder.MaxEncodedBytes + 1;
            return Task.FromResult(response);
        });
        Assert.Equal(VoiceErrorCode.InvalidAudio, (await Assert.ThrowsAsync<VoiceException>(() => provider.SynthesizeAsync(Settings("openai-speech"), Request, null, default))).Code);
    }

    /// <summary>The official suggestion list for old models cannot provide sounds that are only supported by new models, and compatible services can still be entered manually. </summary>
    [Fact]
    public async Task OpenAiKnownModelRecommendationsMatchItsVoices()
    {
        using var provider = Create("openai-speech", (_, _) => throw new Exception("建议列表无需网络"));
        var settings = Settings("openai-speech") with { Extra = new(Model: "tts-1") };
        var voices = await provider.GetVoicesAsync(settings, default);
        Assert.Equal(9, voices.Count);
        Assert.DoesNotContain(voices, x => x.Id == "marin" || x.Id == "cedar" || x.Id == "ballad" || x.Id == "verse");
    }

    /// <summary>The complete audio time consumption and the first response byte are not the same indicators. </summary>
    [Fact]
    public async Task FirstResponseByteDoesNotIncludeTailDelay()
    {
        using var provider = Create("openai-speech", (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StreamContent(new DelayedTailStream(Wav())) }));
        var result = await provider.SynthesizeAsync(Settings("openai-speech"), Request, null, default);
        Assert.True(result.SynthesisSeconds - result.TimeToFirstByteSeconds > .1);
    }

    /// <summary>When the header has arrived and the body is hung, RequestSeconds must still be constrained to receive. </summary>
    [Fact]
    public async Task RequestDeadlineIncludesBodyRead()
    {
        using var provider = Create("openai-speech", (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StreamContent(new HangingBodyStream()) }));
        var pending = provider.SynthesizeAsync(Settings("openai-speech"), Request, null, default);
        Assert.Same(pending, await Task.WhenAny(pending, Task.Delay(2500)));
        Assert.Equal(VoiceErrorCode.Timeout, (await Assert.ThrowsAsync<VoiceException>(() => pending)).Code);
    }

    /// <summary>Requests with Key cannot be redirected by third-party Location to an address not configured by the user. </summary>
    [Fact]
    public async Task CredentialedProviderDoesNotFollowRedirects()
    {
        using var source = new TcpListener(IPAddress.Loopback, 0);
        using var destination = new TcpListener(IPAddress.Loopback, 0);
        source.Start(); destination.Start();
        var port = ((IPEndPoint)source.LocalEndpoint).Port;
        var destinationPort = ((IPEndPoint)destination.LocalEndpoint).Port;
        using var provider = TtsProviderRegistry.Create("vits-simple-api");
        var settings = Settings("vits-simple-api") with { TtsServiceUrl = new($"http://127.0.0.1:{port}/") };
        var redirected = destination.AcceptTcpClientAsync();
        var synthesis = provider.SynthesizeAsync(settings, Request, null, default);
        using var request = await source.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(3));
        using var reader = new StreamReader(request.GetStream(), Encoding.ASCII, leaveOpen: true);
        while (!string.IsNullOrEmpty(await reader.ReadLineAsync())) { }
        var header = Encoding.ASCII.GetBytes($"HTTP/1.1 302 Found\r\nLocation: http://127.0.0.1:{destinationPort}/\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
        await request.GetStream().WriteAsync(header);
        var error = await Assert.ThrowsAsync<VoiceException>(() => synthesis);
        try
        {
            Assert.Equal(VoiceErrorCode.SynthesisRejected, error.Code);
            Assert.Contains("302", error.Message);
            Assert.False(redirected.IsCompletedSuccessfully);
        }
        finally
        {
            destination.Stop();
            try { using var unexpected = await redirected; } catch (SocketException) { }
        }
    }

    /// <summary>The end delay is used to observe the complete reception and first byte time difference. </summary>
    private sealed class DelayedTailStream(byte[] bytes) : MemoryStream(bytes, false)
    {
        /// <summary> only delays before EOF and does not tamper with the sample. </summary>
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Position == Length) await Task.Delay(200, cancellationToken);
            return await base.ReadAsync(buffer, cancellationToken);
        }
    }
    /// <summary>Isolated simulation response body is delayed in returning data. </summary>
    private sealed class HangingBodyStream : MemoryStream
    {
        /// <summary>The request period to wait for cancellation to verify the body. </summary>
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        { await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken); return 0; }
    }
}
