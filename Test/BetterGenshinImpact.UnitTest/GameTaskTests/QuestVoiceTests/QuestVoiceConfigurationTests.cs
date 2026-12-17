using System;
using System.IO;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.QuestVoice;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.QuestVoiceTests;

/// <summary>To actually run the configuration verification, external resources only write to the isolated test directory. </summary>
public sealed class QuestVoiceConfigurationTests : IDisposable
{
    /// <summary>The resource directory of this example. </summary>
    private readonly string _root = Path.Combine(Path.GetTempPath(), "QuestVoiceMigration", Guid.NewGuid().ToString("N"));

    /// <summary>The ported production defaults must be consistent with the parameters used by the source tests. </summary>
    [Fact]
    public void ContinuousDefaultsPreserveValidatedSourceTimingAndInkThreshold()
        => Assert.Equal(ContinuousFrameGateTests.Settings, QuestVoiceSessionFactory.ContinuousDefaults);

    /// <summary>The old configuration turns off streaming by default, and the new switch continues to use unified JSON persistence. </summary>
    [Fact]
    public void StreamingSwitchDefaultsOffAndRoundTripsThroughExistingConfiguration()
    {
        var legacy = JsonConvert.DeserializeObject<QuestVoiceConfig>("{}")!;
        var off = JObject.FromObject(legacy)["StreamingEnabled"];
        Assert.NotNull(off);
        Assert.False(off!.Value<bool>());
        var enabled = JsonConvert.DeserializeObject<QuestVoiceConfig>("{\"StreamingEnabled\":true}")!;
        Assert.True(JObject.Parse(JsonConvert.SerializeObject(enabled))["StreamingEnabled"]!.Value<bool>());
    }

    /// The <summary> switch only enters the startup snapshot, and the full/streaming request parameters must be consistent with the playback method. </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StreamingSwitchIsFrozenIntoValidatedProtocol(bool enabled)
    {
        Directory.CreateDirectory(_root);
        foreach (var name in new[] { "ocr.onnx", "voice.ckpt", "voice.pth", "ref.wav" })
            await File.WriteAllBytesAsync(Path.Combine(_root, name), [1]);
        var config = JsonConvert.DeserializeObject<QuestVoiceConfig>("{\"StreamingEnabled\":" + (enabled ? "true" : "false") + "}")!;
        config.GptWeightsPath = "voice.ckpt";
        config.SovitsWeightsPath = "voice.pth"; config.ReferenceAudioPath = "ref.wav"; config.PromptText = "参考原文";
        var validated = await new QuestVoiceSessionFactory(config, _root).ValidateAsync(default);
        Assert.True(validated.IsValid, validated.Detail);
        Assert.NotNull(validated.Settings!.Protocol);
        var snapshot = JObject.FromObject(validated.Settings.Protocol!);
        Assert.Equal(enabled, snapshot["StreamingMode"]!.Value<bool>());
        Assert.Equal(enabled, snapshot["StreamPlayback"]!.Value<bool>());
        JsonConvert.PopulateObject("{\"StreamingEnabled\":" + (!enabled ? "true" : "false") + "}", config);
        Assert.Equal(enabled, JObject.FromObject(validated.Settings.Protocol!)["StreamPlayback"]!.Value<bool>());
    }

    /// <summary>Missing models and voices cannot be reported as runnable. </summary>
    [Fact]
    public async Task MissingAssetsAreActionableAndNeverReportedReady()
    {
        var factory = new QuestVoiceSessionFactory(new QuestVoiceConfig(), _root);
        var result = await factory.ValidateAsync(default);
        Assert.False(result.IsValid);

        Assert.Contains("GPT", result.Detail);
    }

    /// <summary>External configuration must not be overwritten by repeated checks. </summary>
    [Fact]
    public async Task SeedPreservesUserRoutingAndSnapshotUsesProgramRelativePaths()
    {
        Directory.CreateDirectory(_root);
        foreach (var name in new[] { "ocr.onnx", "voice.ckpt", "voice.pth", "ref.wav" })
            await File.WriteAllBytesAsync(Path.Combine(_root, name), [1]);
        var config = new QuestVoiceConfig { GptWeightsPath = "voice.ckpt",
            SovitsWeightsPath = "voice.pth", ReferenceAudioPath = "ref.wav", PromptText = "参考原文" };
        var factory = new QuestVoiceSessionFactory(config, _root);
        var first = await factory.ValidateAsync(default);
        Assert.True(first.IsValid, first.Detail);
        Assert.NotNull(first.Settings!.Ocr);
        var routing = Path.Combine(_root, "User", "QuestVoice", "routing.json");
        await File.WriteAllTextAsync(routing, "user-owned");
        var second = await factory.ValidateAsync(default);
        Assert.True(second.IsValid, second.Detail);
        Assert.Equal("user-owned", await File.ReadAllTextAsync(routing));
    }

    /// <summary>Wrong addresses and sampling times are blocked before starting the device. </summary>
    [Theory]
    [InlineData("file:///tmp", 150)]
    [InlineData("http://localhost:9880", 0)]
    public async Task RejectsUnsupportedEndpointOrSampling(string endpoint, int interval)
    {
        var config = new QuestVoiceConfig { ServiceUrl = endpoint, SampleIntervalMilliseconds = interval };
        var result = await new QuestVoiceSessionFactory(config, _root).ValidateAsync(default);
        Assert.False(result.IsValid);
    }

    /// <summary>Only delete the independent test directory you created. </summary>
    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }
}
