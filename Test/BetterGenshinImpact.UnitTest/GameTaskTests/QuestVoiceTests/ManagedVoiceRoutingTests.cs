using System;
using System.IO;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Routing;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Routing;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.QuestVoice;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;
using Xunit;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.QuestVoiceTests;

/// <summary>Character management upgrades must preserve identity and distinct engine voices in the real parsing and routing chain. </summary>
public sealed class ManagedVoiceRoutingTests
{
    /// <summary>The default voice line does not depend on GPT files; the same directory can host travelers, characters and tips. </summary>
    [Theory]
    [InlineData("甘雨", "genshin.ganyu", "voice.ganyu")]
    [InlineData("测试别名", "genshin.ganyu", "voice.ganyu")]
    [InlineData("测试错字", "genshin.ganyu", "voice.ganyu")]
    [InlineData("旅行者", "genshin.aether", "voice.ganyu")]
    [InlineData("未知NPC", "default_npc", "voice.fallback")]
    public async Task Version2_routes_preset_profiles_without_Gpt_assets(string name, string canonical, string voice)
    {
        using var fixture = new RoutingFixture();
        MakePresetCatalog(fixture);
        Directory.Delete(Path.Combine(fixture.Root, "assets"), true);
        var result = await fixture.ResolveAsync(new(name, SpeakerNameStatus.Accepted));
        Assert.Equal(canonical, result.Speaker.CanonicalId);
        Assert.Equal(voice, result.VoiceId);
        if (canonical == "genshin.ganyu") Assert.Equal("甘雨", result.CanonicalName);
    }

    /// <summary>Ying’s identity is separated from the sky, and the custom nickname only points to the selected traveler. </summary>
    [Fact]
    public async Task Lumine_and_Aether_keep_independent_voices_and_nickname_selection()
    {
        using var fixture = new RoutingFixture();
        MakePresetCatalog(fixture);
        fixture.Json["Speakers"]!.AsArray().Add(JsonNode.Parse("""
            {"Id":"genshin.lumine","Names":["荧"],"Aliases":[],"Corrections":[],"VoiceId":"voice.narrator"}
            """));
        fixture.Json["ProtagonistId"] = "genshin.lumine";
        fixture.Json["PlayerNames"] = new JsonArray("星海旅人", "旅行者");
        Assert.Equal("voice.narrator", (await fixture.ResolveAsync(new("星海旅人", SpeakerNameStatus.Accepted))).VoiceId);
        Assert.Equal("voice.ganyu", (await fixture.ResolveAsync(new("空", SpeakerNameStatus.Accepted))).VoiceId);
        Assert.Equal("voice.narrator", (await fixture.ResolveAsync(new("荧", SpeakerNameStatus.Accepted))).VoiceId);
    }

    /// <summary>Unknown or missing preset sounds must be clearly diagnosed and cannot be silently sent to the default engine. </summary>
    [Theory]
    [InlineData("ProviderId", "not-installed")]
    [InlineData("ProviderVoiceId", "")]
    [InlineData("InstanceId", "unconfigured-instance")]
    public async Task Invalid_provider_reference_is_rejected(string field, string value)
    {
        using var fixture = new RoutingFixture();
        MakePresetCatalog(fixture);
        fixture.Json["Voices"]![0]![field] = value;
        await fixture.WriteAsync();
        await Assert.ThrowsAsync<VoiceException>(() => new SpeakerCatalogLoader().LoadAsync(fixture.CatalogPath));
    }

    /// <summary>Nicknames may not silently preempt other characters’ canonical names, aliases, or corrected names. </summary>
    [Theory]
    [InlineData("甘雨")]
    [InlineData("测试别名")]
    [InlineData("测试错字")]
    public async Task Nickname_collision_with_other_character_is_rejected(string nickname)
    {
        using var fixture = new RoutingFixture();
        MakePresetCatalog(fixture);
        fixture.Json["PlayerNames"] = new JsonArray(nickname);
        await fixture.WriteAsync();
        var error = await Assert.ThrowsAsync<VoiceException>(() => new SpeakerCatalogLoader().LoadAsync(fixture.CatalogPath));
        Assert.Contains("PlayerNames", error.Message);
    }

    /// The <summary>version 2 directory actually enables routing under the default common Provider, and overrides the global selection on a per-profile instance basis. </summary>
    [Fact]
    public async Task Factory_enables_managed_routing_and_resolves_profile_instances_independently()
    {
        using var fixture = new RoutingFixture();
        MakePresetCatalog(fixture);
        await fixture.WriteAsync();
        await File.WriteAllBytesAsync(Path.Combine(fixture.Root, "ocr.onnx"), [1]);
        var config = new QuestVoiceConfig { ProviderId = "voicevox", RoutingEnabled = true, RoutingCatalogPath = fixture.CatalogPath,
            UseRemoteService = true, RemoteServiceUrl = "https://remote.example.com/api/",
            RemoteGptWeightsPath = "/unused", ServiceUrl = "http://localhost:9880/" };
        var factory = new QuestVoiceSessionFactory(config, fixture.Root);
        var validation = await factory.ValidateAsync(default);
        Assert.True(validation.IsValid, validation.Detail);
        Assert.NotNull(validation.Settings!.Routing);
        var local = factory.CreateVoiceSettings(new("local", "本机", fixture.Asset("ganyu.ckpt"), fixture.Asset("ganyu.pth"),
            fixture.Asset("ganyu.wav"), "本机原文", InstanceId: "local"));
        Assert.False(local.Voice.ServerSidePaths);
        Assert.Equal("http://localhost:9880/", local.TtsServiceUrl.AbsoluteUri);
        var remote = factory.CreateVoiceSettings(new("remote", "服务器", "/a.ckpt", "/a.pth", "/a.wav", "服务器原文", InstanceId: "remote"));
        Assert.True(remote.Voice.ServerSidePaths);
        Assert.Equal("/a.wav", remote.Voice.ReferenceAudioPath);
        Assert.Equal("https://remote.example.com/api/", remote.TtsServiceUrl.AbsoluteUri);
        Assert.Equal("voicevox", config.ProviderId);
    }

    /// <summary> Make a real version of the two-directory input without local models. </summary>
    internal static void MakePresetCatalog(RoutingFixture fixture)
    {
        fixture.Json["Version"] = 2;
        foreach (var voice in fixture.Json["Voices"]!.AsArray())
        {
            var profile = voice!.AsObject();
            foreach (var field in new[] { "GptWeightsPath", "SovitsWeightsPath", "ReferenceAudioPath", "PromptText" }) profile.Remove(field);
            profile["ProviderId"] = "voicevox";
            profile["InstanceId"] = "local";
            profile["ProviderVoiceId"] = "4";
        }
    }
}
