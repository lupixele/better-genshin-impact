using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Audio;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Continuous;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Ocr;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Configuration;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Continuous;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Ocr;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Routing;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Tts;
using OpenCvSharp;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.QuestVoiceTests;

/// <summary>Real scene determination→preprocessing→acceptance→routing→HTTP protocol→WAV→playback boundary penetration verification. </summary>
public sealed class SyntheticFramePipelineTests
{
    /// <summary>Only replaces the external OCR inference, HTTP server and physical sound card, and all other business paths run production implementation. </summary>
    [Fact]
    public async Task StableImageFlowsThroughRoutingRealTransportAndValidatedAudioExactlyOnce()
    {
        using var fixture = new RoutingFixture();
        await fixture.WriteAsync();
        var settings = new AppSettings(fixture.Root, new("http://localhost:19001/"), new(1, 2, 2), fixture.LegacyVoice,
            new(Path.Combine(fixture.Root, "audio")),
            Ocr: new(), Scene: new(SceneSelectionTests.CatalogPath), Routing: new(fixture.CatalogPath));
        var requests = new List<string>();
        using var engine = new GptSovitsEngine(_ => new HttpClient(new RoutingTransportTests.Handler((request, _) =>
        {
            requests.Add(request.RequestUri!.AbsolutePath);
            return Task.FromResult(request.Method == HttpMethod.Get ? RoutingTransportTests.Success() : RoutingTransportTests.Audio());
        })), new ReferenceAudioSelector(), new WavProcessor());
        var player = new ControlledAudio();
        var voice = new ContinuousVoiceSession(settings, engine, new WavProcessor(), new AudioArtifactStore(), player,
            new VoiceRoutingService(new SpeakerCatalogLoader(), new SpeakerRouter()));
        var catalog = new SceneCatalog();
        var selector = new GenshinSceneSelector(catalog);
        var ocr = new ControlledOcr();
        var images = new ImageOcrService(new ImagePreprocessor(), ocr);
        await using var frames = new ContinuousFrameSession(QuestVoiceSessionFactory.ContinuousDefaults,
            new ContinuousFrameInspector(QuestVoiceSessionFactory.ContinuousDefaults, settings.Scene!, catalog, selector),
            new ContinuousFrameRecognizer(images, settings), voice);
        var routed = new TaskCompletionSource<ContinuousVoiceEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        voice.Event += value => { if (value.Kind == ContinuousVoiceEventKind.Routed) routed.TrySetResult(value); };
        await frames.StartAsync();
        var bytes = SceneSelectionTests.Draw();
        await frames.ObserveAsync(1, TimeSpan.Zero, bytes);
        await frames.ObserveAsync(2, TimeSpan.FromMilliseconds(200), bytes);
        await frames.ObserveAsync(3, TimeSpan.FromMilliseconds(400), bytes);
        var audio = await player.Played.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await frames.CompleteAsync().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("voice.ganyu", (await routed.Task).Work!.Routing!.VoiceId);
        Assert.Equal(new[] { "/set_gpt_weights", "/set_sovits_weights", "/tts" }, requests);
        Assert.Equal(1, ocr.Calls);
        Assert.True(new WavProcessor().ValidateCompletedResponse(audio).DurationSeconds > 0);
        Assert.Single(Directory.GetFiles(settings.Output.AudioDirectory, "*.wav"));
    }

    /// <summary>Explicitly marked external inference alias, check that the production preprocessing does provide the name and body two-line images. </summary>
    private sealed class ControlledOcr : IOcrEngine
    {
        /// <summary>The actual number of inference calls. </summary>
        public int Calls { get; private set; }
        /// <summary>Returns acceptable Chinese characters and text, and does not claim to have run real models. </summary>
        public Task<(IReadOnlyList<OcrText> Texts, OcrModelInfo Model)> RecognizeAsync(IReadOnlyList<Mat> lines,
            CancellationToken token)
        {
            token.ThrowIfCancellationRequested(); Calls++;
            Assert.Equal(2, lines.Count);
            Assert.All(lines, line => Assert.False(line.Empty()));
            return Task.FromResult<(IReadOnlyList<OcrText>, OcrModelInfo)>((new[] { new OcrText("甘雨", .99),
                new OcrText("你好，旅行者。", .99) }, new("controlled", "TestDouble")));
        }
    }
    /// <summary>Receive authentically verified WAV to avoid opening physical devices. </summary>
    private sealed class ControlledAudio : IAudioPlayer
    {
        /// <summary>Audio that actually reaches the playback boundary. </summary>
        public TaskCompletionSource<byte[]> Played { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        /// <summary>Reports reaching the playback boundary after validating the stop token. </summary>
        public Task PlayAsync(byte[] wav, CancellationToken token) { token.ThrowIfCancellationRequested(); Played.TrySetResult(wav); return Task.CompletedTask; }
        /// <summary>This avatar completes playback immediately and does not own the device. </summary>
        public void Stop() { }
    }
}
