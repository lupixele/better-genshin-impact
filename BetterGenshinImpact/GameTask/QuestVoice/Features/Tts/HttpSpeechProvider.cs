using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Configuration;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;

namespace BetterGenshinImpact.GameTask.QuestVoice.Features.Tts;

/// <summary>Bounded reception and life cycle of ordinary HTTP voice; does not participate in GPT emptying or incremental playback. </summary>
public abstract class HttpSpeechProvider(Func<TimeoutSettings, HttpClient> clientFactory) : ITtsProvider
{
    /// <summary>This example exits the cancellation source; canceling sentence by sentence does not pollute the next sentence. </summary>
    private readonly CancellationTokenSource _shutdown = new();
    /// <summary> Timing belongs to the asynchronous request context, and concurrent requests for the same instance will not cover each other. </summary>
    private static readonly AsyncLocal<ResponseTiming?> Timing = new();
    /// <summary> distinguishes the first response byte and the complete decoding readiness; the first byte of JSON query only represents the HTTP response. </summary>
    private sealed class ResponseTiming
    {
        /// <summary>Timer for this synthesis. </summary>
        public Stopwatch Watch { get; } = Stopwatch.StartNew();
        /// <summary>The time when data was first read from any protocol response. </summary>
        public double? FirstByte { get; set; }
    }
    /// <summary>The actual engine capabilities are exposed by derived classes. </summary>
    public abstract TtsProviderInfo Info { get; }
    /// <summary>Verified sounds and exclusive parameters. </summary>
    protected abstract void ValidateVoice(AppSettings settings);
    /// <summary>Get the engine sound and do not actively connect to the Internet during initialization. </summary>
    protected abstract Task<IReadOnlyList<TtsVoiceInfo>> ReadVoicesAsync(AppSettings settings, HttpClient client, CancellationToken token);
    /// The <summary> engine is only responsible for its own protocol and returns complete and normalized audio. </summary>
    protected abstract Task<(WavAudio Audio, TtsAudioEncoding Encoding)> ReadSpeechAsync(AppSettings settings, TtsRequest request, HttpClient client, CancellationToken token);

    /// <summary>Reject root address with credentials, query or fragment, key only request headers allowed. </summary>
    protected void ValidateConnection(AppSettings settings)
    {
        var uri = settings.TtsServiceUrl;
        if (uri.Scheme is not ("http" or "https") || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
            throw Configuration("服务地址必须为 HTTP/HTTPS 根路径，不能包含凭据、查询或片段。");
        if (settings.Timeouts.ConnectSeconds is < 1 or > 120 || settings.Timeouts.RequestSeconds is < 1 or > 600
            || settings.Timeouts.SynthesisSeconds is < 1 or > 600) throw Configuration("The timeout parameter is outside the allowed range.");
    }
    /// <summary>After unified connection verification, it is handed over to each engine to verify the sound parameters. </summary>
    public void Validate(AppSettings settings) { ValidateConnection(settings); ValidateVoice(settings); }
    /// <summary>The enumeration does not require a valid sound to be selected first. </summary>
    public Task<IReadOnlyList<TtsVoiceInfo>> GetVoicesAsync(AppSettings settings, CancellationToken token)
    {
        ValidateConnection(settings);
        return ExecuteAsync(settings, false, token, (client, ct) => ReadVoicesAsync(settings, client, ct));
    }
    /// <summary>Read-only sound enumeration success is not equivalent to inference success. </summary>
    public virtual async Task<string> ProbeAsync(AppSettings settings, CancellationToken token)
    {
        var voices = await GetVoicesAsync(settings, token).ConfigureAwait(false);
        return $"{Info.DisplayName}: Available voice {voices.Count} items; please test the voice for actual synthesis.";
    }
    /// <summary>Only verify that the service can respond, and do not pretend that the static suggestion list is used for online voice discovery. </summary>
    protected Task CheckEndpointAsync(AppSettings settings, Uri endpoint, CancellationToken token)
        => ExecuteAsync(settings, false, token, async (client, ct) =>
        {
            using var message = new HttpRequestMessage(HttpMethod.Head, endpoint);
            using var response = await client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if ((int)response.StatusCode >= 500 || (int)response.StatusCode is 401 or 403)
                throw new VoiceException(VoiceErrorCode.Unreachable, $"Voice service detection failed: HTTP {(int)response.StatusCode}.");
            return true;
        });
    /// <summary>Ordinary complete audio synthesis, without exposing pseudo-streaming capabilities. </summary>
    public Task<TtsResult> SynthesizeAsync(AppSettings settings, TtsRequest request, IProgress<TtsPhase>? progress, CancellationToken cancellationToken)
    {
        Validate(settings);
        if (string.IsNullOrWhiteSpace(request.Text) || request.Text.Length > 4000) throw Configuration("Line length must be 1 to 4000 characters.");
        return ExecuteAsync(settings, true, cancellationToken, async (client, token) =>
        {
            var timing = new ResponseTiming();
            Timing.Value = timing;
            try
            {
                progress?.Report(TtsPhase.Synthesizing);
                var result = await ReadSpeechAsync(settings, request, client, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                return new TtsResult(result.Audio.Bytes, timing.Watch.Elapsed.TotalSeconds, timing.FirstByte ?? timing.Watch.Elapsed.TotalSeconds,
                    result.Audio.DurationSeconds, result.Audio.SampleRate, result.Audio.Channels, ReferenceFallback.None, result.Encoding);
            }
            finally { Timing.Value = null; }
        });
    }
    /// <summary>Timeout covering the entire process of network, reception and decoding; the error does not contain the original response or URL. </summary>
    private async Task<T> ExecuteAsync<T>(AppSettings settings, bool synthesis, CancellationToken cancellation, Func<HttpClient, CancellationToken, Task<T>> operation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation, _shutdown.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(synthesis ? settings.Timeouts.SynthesisSeconds : settings.Timeouts.RequestSeconds));
        try
        {
            timeout.Token.ThrowIfCancellationRequested();
            using var client = clientFactory(settings.Timeouts);
            client.Timeout = TimeSpan.FromSeconds(settings.Timeouts.RequestSeconds);
            return await operation(client, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested || _shutdown.IsCancellationRequested)
        { throw new OperationCanceledException(cancellation.IsCancellationRequested ? cancellation : _shutdown.Token); }
        catch (OperationCanceledException) { throw new VoiceException(VoiceErrorCode.Timeout, "The voice request times out. You can try again or switch engines."); }
        catch (HttpRequestException) { throw new VoiceException(VoiceErrorCode.Unreachable, "Voice service connection failed, please check address and network."); }
        catch (IOException) { throw new VoiceException(VoiceErrorCode.InterruptedResponse, "Voice response reception interrupted."); }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException or KeyNotFoundException)
        { throw new VoiceException(VoiceErrorCode.InvalidAudio, "The speech service response structure or audio format is invalid."); }
    }
    /// <summary>Each request retains ownership of its own message/response/stream, limiting length declaration and actual number of bytes. </summary>
    protected static async Task<byte[]> SendAsync(HttpClient client, HttpRequestMessage message, CancellationToken token, int limit = TtsAudioDecoder.MaxEncodedBytes)
    {
        // ResponseHeadersRead will end HttpClient's built-in deadline early and cover subsequent audio body reading alone.
        using var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        requestTimeout.CancelAfter(client.Timeout);
        token = requestTimeout.Token;
        using (message)
        using (var response = await client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
        {
            if (!response.IsSuccessStatusCode)
                throw new VoiceException(VoiceErrorCode.SynthesisRejected, $"Voice service rejected request: HTTP {(int)response.StatusCode}, please check service permissions or parameters.");
            if (response.Content.Headers.ContentLength > limit) throw Invalid("Voice response exceeds size limit.");
            await using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            using var output = new MemoryStream();
            var block = new byte[16384];
            int count;
            while ((count = await input.ReadAsync(block, token).ConfigureAwait(false)) != 0)
            {
                if (Timing.Value is { } timing) timing.FirstByte ??= timing.Watch.Elapsed.TotalSeconds;
                if (output.Length + count > limit) throw Invalid("Voice response exceeds size limit.");
                output.Write(block, 0, count);
            }
            return output.ToArray();
        }
    }
    /// <summary>Bounded JSON is used for sound lists and queries, and unlimited server data is not accepted. </summary>
    protected static async Task<JsonDocument> JsonAsync(HttpClient client, HttpRequestMessage message, CancellationToken token)
        => JsonDocument.Parse(await SendAsync(client, message, token, 2 * 1024 * 1024).ConfigureAwait(false));
    /// <summary>Keep user-specified proxy path. </summary>
    protected static Uri Endpoint(AppSettings settings, string path) => new(settings.TtsServiceUrl, path);
    /// <summary>Explicitly decoding is executed in the background thread and cancels through-decoding. </summary>
    protected static Task<WavAudio> DecodeAsync(byte[] bytes, TtsAudioEncoding encoding, CancellationToken token)
        => Task.Run(() => new TtsAudioDecoder().Decode(bytes, encoding, token), token);
    /// <summary>Configuration errors do not affect other engines. </summary>
    protected static VoiceException Configuration(string message) => new(VoiceErrorCode.Configuration, message);
    /// <summary>Format error Cannot mark the backend as GPT Unknown. </summary>
    protected static VoiceException Invalid(string message) => new(VoiceErrorCode.InvalidAudio, message);
    /// <summary>Exit only cancels local operations. </summary>
    public void Shutdown() => _shutdown.Cancel();
    /// <summary>The caller waits for the in-flight operation to be released after completion. </summary>
    public void Dispose() { _shutdown.Cancel(); _shutdown.Dispose(); }
}
