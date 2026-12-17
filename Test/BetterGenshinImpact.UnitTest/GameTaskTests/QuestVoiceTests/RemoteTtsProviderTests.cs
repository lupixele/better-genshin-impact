using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Configuration;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Continuous;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Routing;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Routing;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Tts;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.QuestVoiceTests;

/// <summary>Remote server resource semantics and independent backend error propagation. </summary>
public sealed class RemoteTtsProviderTests
{
    /// <summary>Both the reverse proxy subpath and server filename should be entered unchanged into api_v2 requests. </summary>
    [Fact]
    public async Task RemoteGptUsesServerPathsAndPreservesProxyPrefix()
    {
        var paths = new List<string>();
        var settings = new AppSettings(".", new("https://tts.example.com/proxy/"), new(1, 2, 3),
            new("远程", "/models/甘雨 & test.ckpt", "/models/ganyu.pth", "/audio/ref.wav", "参考原文", ServerSidePaths: true),
            new("."));
        using var provider = new GptSovitsEngine(_ => new HttpClient(new Handler(async (message, token) =>
        {
            paths.Add(message.RequestUri!.PathAndQuery);
            if (message.Method == HttpMethod.Get) return new(HttpStatusCode.OK) { Content = new StringContent("{\"message\":\"success\"}") };
            using var json = JsonDocument.Parse(await message.Content!.ReadAsStringAsync(token));
            Assert.Equal("/audio/ref.wav", json.RootElement.GetProperty("ref_audio_path").GetString());
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent(WavAndReferenceTests.Wave(32000, [300, -300])) };
        })), new ReferenceAudioSelector(), new WavProcessor());
        var voice = settings.Voice;
        var result = await provider.SynthesizeAsync(settings, new("你好", new(voice.Name, voice.GptWeightsPath,
            voice.SovitsWeightsPath, [new(voice.ReferenceAudioPath, voice.PromptText)])), null, default);
        Assert.Equal("/proxy/set_gpt_weights?weights_path=" + Uri.EscapeDataString(voice.GptWeightsPath), paths[0]);
        Assert.Equal("/proxy/tts", paths[2]);
        Assert.Equal(32000, result.SampleRate);
    }

    /// <summary>Remote mapping supports Linux and Windows server paths and cannot be resolved or checked locally. </summary>
    [Fact]
    public async Task RemoteRoutingPreservesServerAssets()
    {
        using var fixture = new RoutingFixture();
        foreach (var item in fixture.Json["Voices"]!.AsArray())
        {
            item!["GptWeightsPath"] = "/server/ganyu.ckpt";
            item["SovitsWeightsPath"] = "Z:\\models\\ganyu.pth";
            item["ReferenceAudioPath"] = "references/ganyu.wav";
        }
        await fixture.WriteAsync();
        var service = new VoiceRoutingService(new SpeakerCatalogLoader(), new SpeakerRouter());
        var result = await service.ResolveAsync(new(new(fixture.CatalogPath, ServerSidePaths: true),
            new("甘雨", SpeakerNameStatus.Accepted), fixture.LegacyVoice), default);
        Assert.Equal("/server/ganyu.ckpt", result.Voice.GptWeightsPath);
        Assert.Equal("Z:\\models\\ganyu.pth", result.Voice.SovitsWeightsPath);
        Assert.Equal("references/ganyu.wav", result.Voice.References[0].Path);
    }

    /// <summary>Error codes cannot replace the Provider's explicit remote status determination. </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ContinuousEventsPublishActualBackendState(bool backendUnknown)
    {
        await using var fixture = new ContinuousVoiceFixture();
        await fixture.StartAsync();
        fixture.Offer(1, "你好");
        var synthesis = await fixture.Engine.NextAsync();
        synthesis.Result.SetException(new VoiceException(VoiceErrorCode.Timeout, "timeout", backendUnknown));
        var failed = await fixture.EventAsync(ContinuousVoiceEventKind.CandidateFailed, 1);
        Assert.Equal(backendUnknown, failed.BackendUnknown);
        Assert.Equal(backendUnknown, fixture.Session.Snapshot.BackendUnknown);
    }

    /// <summary>Only replaces the HTTP transport, all cutting/compositing logic still runs production code. </summary>
    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        /// <summary> Returns a controlled protocol response. </summary>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage message, CancellationToken token) => send(message, token);
    }
}
