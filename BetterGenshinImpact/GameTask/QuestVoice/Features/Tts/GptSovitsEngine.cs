// Ported from QuestVoice 1fc59d9c; retains Genshin Impact business algorithm, see QuestVoiceSessionFactory for host adaptation.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Configuration;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Audio;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;
using System.Diagnostics;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
namespace BetterGenshinImpact.GameTask.QuestVoice.Features.Tts;
/// <summary>GptSovitsEngine: The business type of automatic dubbing for Genshin Impact. </summary>
public sealed partial class GptSovitsEngine(Func<TimeoutSettings, HttpClient> clientFactory,
    ReferenceAudioSelector selector, IWavProcessor wavProcessor) : IStreamingTtsEngine, ITtsProvider
{
    /// <summary>Protect ownership of async operations and ensure you stop waiting for issued work. </summary>
    private readonly SemaphoreSlim _ownership = new(1, 1);
    /// <summary> Close the cancellation source for local HTTP connections. </summary>
    private readonly CancellationTokenSource _shutdown = new();
    /// <summary> marks the remote request status as unknown and prohibits continued overwriting of the backend weight. </summary>
    private bool _backendUnknown;

    /// <summary> Switch the voice weight serially and read the complete voice response. Discard the result after canceling. </summary>
    public Task<TtsResult> SynthesizeAsync(AppSettings settings, TtsRequest request, IProgress<TtsPhase>? progress,
        CancellationToken cancellationToken) => SynthesizeOwnedAsync(settings, request, progress, cancellationToken, null);

    /// <summary>Complete and streaming share the same cut/in-transit HTTP ownership, and Ready cannot release it early. </summary>
    private async Task<TtsResult> SynthesizeOwnedAsync(AppSettings settings, TtsRequest request, IProgress<TtsPhase>? progress,
        CancellationToken cancellationToken, Action<StreamingPcmAudio>? ready)
    {
        using var queueToken = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdown.Token);
        await _ownership.WaitAsync(queueToken.Token).ConfigureAwait(false);
        try
        {
            if (_backendUnknown)
                throw new VoiceException(VoiceErrorCode.BackendUnknown, "Backend status is unknown. Please restart GPT-SoVITS first, and then restart this program.", true);
            if (string.IsNullOrWhiteSpace(request.Text))
                throw new VoiceException(VoiceErrorCode.Configuration, "Please enter your lines.");
            var reference = selector.Select(request.Voice, request.Emotion);
            Validate(settings);
            await Task.Run(() => ValidateAssets(request.Voice, reference.Audio, settings.Voice.ServerSidePaths), queueToken.Token).ConfigureAwait(false);
            using var client = clientFactory(settings.Timeouts);
            client.BaseAddress = settings.TtsServiceUrl;
            client.Timeout = Timeout.InfiniteTimeSpan;
            queueToken.Token.ThrowIfCancellationRequested();
            // User cancellation discards output, but never cancels an issued HTTP request.
            // This registration lives inside the serial ownership, including body drainage.
            using var registration = cancellationToken.Register(() => progress?.Report(TtsPhase.Draining));
            progress?.Report(TtsPhase.SwitchingWeights);
            queueToken.Token.ThrowIfCancellationRequested();
            await SetWeightsAsync(client, "set_gpt_weights", request.Voice.GptWeightsPath, settings.Timeouts).ConfigureAwait(false);
            queueToken.Token.ThrowIfCancellationRequested();
            await SetWeightsAsync(client, "set_sovits_weights", request.Voice.SovitsWeightsPath, settings.Timeouts).ConfigureAwait(false);
            queueToken.Token.ThrowIfCancellationRequested();
            progress?.Report(TtsPhase.Synthesizing);
            queueToken.Token.ThrowIfCancellationRequested();
            var result = ready is null
                ? await ReadSynthesisAsync(client, settings, request, reference).ConfigureAwait(false)
                : await ReadStreamingAsync(client, settings, request, reference, ready, cancellationToken).ConfigureAwait(false);
            queueToken.Token.ThrowIfCancellationRequested();
            var audio = wavProcessor.ValidateCompletedResponse(result.Bytes);
            return new(audio.Bytes, result.Elapsed, result.FirstByte, audio.DurationSeconds,
                audio.SampleRate, audio.Channels, reference.Fallback);
        }
        catch (VoiceException exception) when (exception.BackendUnknown)
        {
            _backendUnknown = true;
            throw;
        }
        finally { _ownership.Release(); }
    }

    /// <summary>Request GPT-SoVITS to switch weight, and must receive success confirmation. </summary>
    private async Task SetWeightsAsync(HttpClient client, string endpoint, string path, TimeoutSettings timeouts)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(timeouts.RequestSeconds));
        try
        {
            using var response = await client.GetAsync(endpoint + "?weights_path=" + Uri.EscapeDataString(path),
                HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new VoiceException(VoiceErrorCode.WeightRejected, $"Switch weight rejected: HTTP {(int)response.StatusCode}, {body}");
            try
            {
                using var json = JsonDocument.Parse(body);
                if (json.RootElement.ValueKind != JsonValueKind.Object
                    || !json.RootElement.TryGetProperty("message", out var message)
                    || message.ValueKind != JsonValueKind.String || message.GetString() != "success")
                    throw new JsonException("Missing success acknowledgement");
            }
            catch (JsonException exception)
            {
                throw new VoiceException(VoiceErrorCode.WeightRejected, "Switching weights does not return a success confirmation.", false, exception);
            }
        }
        catch (OperationCanceledException exception) { throw TimeoutError(exception); }
        catch (HttpRequestException exception) { throw TransportError(exception); }
        catch (IOException exception) { throw Interrupted(exception); }
    }

    /// <summary>Read HTTP response to normal EOF, disable acceptance of truncated audio. </summary>
    private async Task<(byte[] Bytes, double Elapsed, double FirstByte)> ReadSynthesisAsync(HttpClient client,
        AppSettings settings, TtsRequest request, ReferenceSelection reference)
    {
        var protocol = settings.Protocol ?? new TtsProtocolSettings();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(settings.Timeouts.SynthesisSeconds));
        var watch = Stopwatch.StartNew();
        try
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, "tts")
            {
                Content = JsonContent.Create(new
                {
                    text = request.Text, text_lang = protocol.TextLanguage,
                    ref_audio_path = reference.Audio.Path, prompt_text = reference.Audio.PromptText,
                    prompt_lang = protocol.PromptLanguage, media_type = protocol.MediaType,
                    text_split_method = protocol.TextSplitMethod, streaming_mode = protocol.StreamingMode
                })
            };
            using var response = await client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
                throw new VoiceException(VoiceErrorCode.SynthesisRejected, $"Synthesis rejected: HTTP {(int)response.StatusCode}, {body}");
            }
            await using var bodyStream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            var block = new byte[16384];
            double? firstByte = null;
            while (true)
            {
                var count = await bodyStream.ReadAsync(block, timeout.Token).ConfigureAwait(false);
                if (count == 0) break;
                firstByte ??= watch.Elapsed.TotalSeconds;
                if (buffer.Length + count > 32 * 1024 * 1024)
                    throw new VoiceException(VoiceErrorCode.InvalidAudio, "Full WAV exceeds 32MiB budget; local connection closed, backend status unknown.", true);
                buffer.Write(block, 0, count);
            }
            var elapsed = watch.Elapsed.TotalSeconds;
            // Only normal EOF returns bytes. The ownership scope checks user cancellation
            // before validating or producing an accepted result.
            return (buffer.ToArray(), elapsed, firstByte ?? elapsed);
        }
        catch (OperationCanceledException exception) { throw TimeoutError(exception); }
        catch (HttpRequestException exception) { throw TransportError(exception); }
        catch (IOException exception) { throw Interrupted(exception); }
    }

    /// <summary>Confirm that weights, reference audio and verbatim reference text exist before synthesis. </summary>
    private static void ValidateAssets(VoiceBinding voice, ReferenceAudio reference, bool serverSidePaths)
    {
        foreach (var path in new[] { voice.GptWeightsPath, voice.SovitsWeightsPath, reference.Path })
            if (string.IsNullOrWhiteSpace(path) || (!serverSidePaths && !File.Exists(path)))
                throw new VoiceException(VoiceErrorCode.Configuration, $"The asset path is missing or the native file does not exist: {path}");
        if (string.IsNullOrWhiteSpace(reference.PromptText))
            throw new VoiceException(VoiceErrorCode.Configuration, "Reference audio text cannot be empty.");
    }

    /// <summary>Map timeouts or local shutdowns as errors with unknown backend status. </summary>
    private VoiceException TimeoutError(OperationCanceledException exception) => _shutdown.IsCancellationRequested
        ? new(VoiceErrorCode.Cancelled, "The connection has been closed locally; the end of the remote task cannot be confirmed.", true, exception)
        : new(VoiceErrorCode.Timeout, "Timeout waiting for backend; backend status unknown.", true, exception);
    /// <summary>Distinguish between connection unreachable and response interruption. </summary>
    private static VoiceException TransportError(HttpRequestException exception)
    {
        if (exception.InnerException is SocketException { SocketErrorCode: SocketError.ConnectionRefused or SocketError.HostNotFound })
            return new(VoiceErrorCode.Unreachable, "Unable to connect to GPT-SoVITS, please check the service address and service process.", false, exception);
        return Interrupted(exception);
    }
    /// <summary>Construction response is interrupted and the remote status is unknown. </summary>
    private static VoiceException Interrupted(Exception exception) => new(VoiceErrorCode.InterruptedResponse,
        "The backend response is interrupted and the complete audio or the end of the remote task cannot be confirmed; the backend status is unknown.", true, exception);
    /// <summary>Interrupt local HTTP wait and do not send a shutdown command to the backend. </summary>
    public void Shutdown() => _shutdown.Cancel();
    /// <summary>Release local resources owned by this instance. </summary>
    public void Dispose() => Shutdown();
}
