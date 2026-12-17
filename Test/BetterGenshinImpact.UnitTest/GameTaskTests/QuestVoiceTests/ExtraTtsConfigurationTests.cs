using System;
using System.Linq;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.QuestVoice;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Routing;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Tts;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.QuestVoiceTests;

/// <summary>New engine registration, independent instance and persistence, cannot overwrite old voices. </summary>
public sealed class ExtraTtsConfigurationTests
{
    /// <summary>Each registration entry must have real implementation and normal full audio capabilities. </summary>
    [Theory]
    [InlineData("voicevox")]
    [InlineData("vits-simple-api")]
    [InlineData("openai-speech")]
    public void RegisteredProviderHasImplementation(string id)
    {
        using var provider = TtsProviderRegistry.Create(id);
        Assert.Equal(id, provider.Info.Id);
        Assert.True(provider.Info.Capabilities.PresetVoices);
        Assert.False(provider.Info.Capabilities.Streaming);
        Assert.False(provider.Info.Capabilities.RequiresDrain);
    }

    /// <summary>JSON retains the addresses and exclusive parameters of both ends after restarting, and the profile sound is not affected by the default sound. </summary>
    [Fact]
    public void IndependentInstancesSurviveRestartAndProfileSnapshot()
    {
        var config = JsonConvert.DeserializeObject<QuestVoiceConfig>("""
            {"ProviderId":"voicevox","ServiceUrl":"invalid-gpt","GptWeightsPath":"keep.ckpt",
             "ExtraProviders":{"voicevox":{"LocalUrl":"http://localhost:50021/proxy/","RemoteUrl":"https://voice.example/engine/",
               "VoiceId":"8","Rate":1.2,"Pitch":0.05},"openai-speech":{"Model":"custom","VoiceId":"reader"}}}
            """)!;
        var restored = JsonConvert.DeserializeObject<QuestVoiceConfig>(JsonConvert.SerializeObject(config))!;
        var factory = new QuestVoiceSessionFactory(restored, AppContext.BaseDirectory);
        var settings = factory.CreateTtsSettings();
        Assert.Equal("http://localhost:50021/proxy/", settings.TtsServiceUrl.AbsoluteUri);
        Assert.Equal("8", settings.Provider!.VoiceId);
        Assert.Equal(1.2, JObject.FromObject(settings)["Extra"]!["Rate"]!.Value<double>());
        var profile = new RoutingVoice("vv", "声音", "", "", "", "", ProviderId: "voicevox", InstanceId: "remote", ProviderVoiceId: "10");
        var selected = factory.CreateVoiceSettings(profile);
        Assert.Equal("https://voice.example/engine/", selected.TtsServiceUrl.AbsoluteUri);
        Assert.Equal("10", selected.Provider!.VoiceId);
        Assert.Equal("keep.ckpt", restored.GptWeightsPath);
        Assert.Equal("8", factory.CreateTtsSettings().Provider!.VoiceId);
        Assert.Equal("custom", JObject.FromObject(restored)["ExtraProviders"]!["openai-speech"]!["Model"]!.Value<string>());
        Assert.False(selected.Protocol!.StreamingMode);
    }

    /// <summary>Add a safe fallback when the removed engine is selected in the old configuration to prevent automatic dubbing from being unable to start after the upgrade. </summary>
    [Theory]
    [InlineData("huoshan")]
    [InlineData("windows-sapi")]
    [InlineData("google-translate")]
    public void RemovedProviderFallsBackToGpt(string providerId)
    {
        var config = new QuestVoiceConfig { ProviderId = providerId };
        var settings = new QuestVoiceSessionFactory(config, AppContext.BaseDirectory).CreateTtsSettings(validateProvider: false);
        Assert.Equal("gpt-sovits", settings.Provider!.ProviderId);
        Assert.DoesNotContain(TtsProviderRegistry.Providers, x => x.Id == providerId);
    }

    /// <summary>The production host's STJ serialization and recursive tracing must recognize the new nested dictionary setting. </summary>
    [Fact]
    public void HostSerializerAndChangeTrackerKeepNestedSettings()
    {
        var all = new AllConfig();
        var changes = 0;
        all.OnAnyChangedAction = () => changes++;
        all.InitEvent();
        all.QuestVoiceConfig.ExtraProviders["openai-speech"].Model = "local-reader";
        Assert.True(changes > 0);
        var serialized = System.Text.Json.JsonSerializer.Serialize(all.QuestVoiceConfig, BetterGenshinImpact.Service.ConfigService.JsonOptions);
        var restored = System.Text.Json.JsonSerializer.Deserialize<QuestVoiceConfig>(serialized, BetterGenshinImpact.Service.ConfigService.JsonOptions)!;
        Assert.Equal("local-reader", restored.ExtraProviders["openai-speech"].Model);
        all.QuestVoiceConfig.ExtraProviders = new();
        var factory = new QuestVoiceSessionFactory(all.QuestVoiceConfig, AppContext.BaseDirectory);
        var added = factory.ExtraConfig("voicevox")!;
        var before = changes;
        added.Rate = 1.3;
        Assert.True(changes > before);
    }
}
