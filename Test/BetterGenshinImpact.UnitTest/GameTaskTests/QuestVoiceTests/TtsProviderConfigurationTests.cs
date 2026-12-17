using System;
using System.IO;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.QuestVoice;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.QuestVoiceTests;

/// <summary> Covers old configuration upgrades, independent engine configurations and server path snapshots. </summary>
public sealed class TtsProviderConfigurationTests : IDisposable
{
    /// <summary>Each case only writes its own isolation directory. </summary>
    private readonly string _root = Path.Combine(Path.GetTempPath(), "MultiTts", Guid.NewGuid().ToString("N"));

    /// <summary>The upgrade must not change the engine or local assets selected by the old user. </summary>
    [Fact]
    public void LegacyDefaultsToGptWithoutChangingExistingVoice()
    {
        var config = JsonConvert.DeserializeObject<QuestVoiceConfig>("{\"GptWeightsPath\":\"old.ckpt\"}")!;
        var json = JObject.FromObject(config);
        Assert.Equal("gpt-sovits", (string?)json["ProviderId"]);
        Assert.Equal("old.ckpt", config.GptWeightsPath);
        Assert.False(json["UseRemoteService"]!.Value<bool>());
    }

    /// <summary>Ordinary engines do not read GPT assets and are not affected by configuration editing during operation. </summary>
    [Fact]
    public async Task PresetProviderNeedsNoGptAssetsAndFreezesSnapshot()
    {
        Directory.CreateDirectory(_root);
        await File.WriteAllBytesAsync(Path.Combine(_root, "ocr.onnx"), [1]);
        var config = JsonConvert.DeserializeObject<QuestVoiceConfig>(
            "{\"ProviderId\":\"openai-speech\",\"ExtraProviders\":{\"openai-speech\":{\"LocalUrl\":\"https://api.example/v1/\",\"VoiceId\":\"alloy\",\"Format\":\"mp3\"}},\"RoutingEnabled\":true,\"StreamingEnabled\":true,\"ServiceUrl\":\"invalid\"}")!;

        var result = await new QuestVoiceSessionFactory(config, _root).ValidateAsync(default);
        Assert.True(result.IsValid, result.Detail);
        var snapshot = JObject.FromObject(result.Settings!);
        Assert.Equal("openai-speech", (string?)snapshot["Provider"]?["ProviderId"]);
        Assert.Null(result.Settings!.Routing);
        Assert.False(result.Settings.Protocol!.StreamPlayback);
        JsonConvert.PopulateObject("{\"ProviderId\":\"gpt-sovits\"}", config);
        Assert.Equal("openai-speech", (string?)JObject.FromObject(result.Settings)["Provider"]?["ProviderId"]);
    }

    /// <summary>Remote resources maintain the original text of the server and cannot require the existence of these files on the client. </summary>
    [Fact]
    public async Task RemoteSnapshotPreservesLinuxPathsAndLocalConfiguration()
    {
        Directory.CreateDirectory(_root);
        await File.WriteAllBytesAsync(Path.Combine(_root, "ocr.onnx"), [1]);
        var config = JsonConvert.DeserializeObject<QuestVoiceConfig>(
            "{\"UseRemoteService\":true,\"RemoteServiceUrl\":\"https://tts.example.com/api/\",\"RemoteGptWeightsPath\":\"/models/ganyu.ckpt\",\"RemoteSovitsWeightsPath\":\"/models/ganyu.pth\",\"RemoteReferenceAudioPath\":\"/audio/ref.wav\",\"RemotePromptText\":\"你好\",\"GptWeightsPath\":\"local.ckpt\"}")!;

        var result = await new QuestVoiceSessionFactory(config, _root).ValidateAsync(default);
        Assert.True(result.IsValid, result.Detail);
        Assert.Equal("/models/ganyu.ckpt", result.Settings!.Voice.GptWeightsPath);
        Assert.Equal("https://tts.example.com/api/", result.Settings.TtsServiceUrl.AbsoluteUri);
        Assert.Equal("local.ckpt", config.GptWeightsPath);
    }

    /// <summary>Clean up the directory owned by this example. </summary>
    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }
}
