using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Configuration;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;

namespace BetterGenshinImpact.GameTask.QuestVoice.Features.Tts;

/// <summary>Centrally registers built-in engines; no DLLs are loaded dynamically, and no active sessions are held. </summary>
public static class TtsProviderRegistry
{
    /// <summary>Each entry provides a description and constructor for an independent instance of each round. </summary>
    private static readonly (TtsProviderInfo Info, Func<ITtsProvider> Create)[] Entries =
    [
        (new("gpt-sovits", "GPT-SoVITS", new(true, true, true, false, true),
            "本地或远程 api_v2；完整/流式合成，沿用安全切权与取消排空。"),
            () => new GptSovitsEngine(CreateHttpClient, new ReferenceAudioSelector(), new WavProcessor())),
        (new("voicevox", "VOICEVOX", new(ServerConnection: true, PresetVoices: true, Rate: true, Pitch: true),
            "连接用户已有的VOICEVOX引擎；speaker/style、两阶段查询/完整WAV；遵守声音条款及署名。"), () => new VoicevoxTtsProvider(CreateSpeechHttpClient)),
        (new("vits-simple-api", "vits-simple-api", new(ServerConnection: true, PresetVoices: true, Rate: true, Language: true, ApiKey: true),
            "连接已有VITS/BERT-VITS2服务；声音为模型类型:id，完整WAV；不安装模型。"), () => new VitsSimpleApiTtsProvider(CreateSpeechHttpClient)),
        (new("openai-speech", "OpenAI Compatible Speech API", new(ServerConnection: true, PresetVoices: true, Rate: true, Model: true, ApiKey: true, AudioFormat: true),
            "用户指定Base URL（例如含/v1/）、可选Key和模型；内置声音为建议，可手输兼容服务ID。完整接收后播放。"), () => new OpenAiSpeechTtsProvider(CreateSpeechHttpClient))
    ];

    /// <summary>Page readable list, does not expose the modification permission of the registration array. </summary>
    public static IReadOnlyList<TtsProviderInfo> Providers { get; } = Array.AsReadOnly(Entries.Select(x => x.Info).ToArray());
    /// <summary> Determine whether the persistent engine identifier is still supported by the current version. </summary>
    public static bool IsRegistered(string id) => Entries.Any(x => x.Info.Id == id);
    /// <summary>Unknown engines are rejected and existing users cannot be switched silently. </summary>
    public static TtsProviderInfo GetInfo(string id) => Entries.FirstOrDefault(x => x.Info.Id == id).Info
        ?? throw new VoiceException(VoiceErrorCode.Configuration, "Unknown TTS engine:" + id);
    /// <summary>The caller releases the engine of this round after the synthesis is completely completed. </summary>
    public static ITtsProvider Create(string id)
    {
        GetInfo(id);
        return Entries.Single(x => x.Info.Id == id).Create();
    }
    /// <summary>New HTTP engine does not follow redirects to prevent custom authentication headers from being forwarded to unconfigured addresses. </summary>
    private static HttpClient CreateSpeechHttpClient(TimeoutSettings timeouts) => new(new SocketsHttpHandler
        { ConnectTimeout = TimeSpan.FromSeconds(timeouts.ConnectSeconds), AllowAutoRedirect = false });
    /// <summary>All HTTP clients explicitly use connection timeouts, retaining system proxies. </summary>
    private static HttpClient CreateHttpClient(TimeoutSettings timeouts) => new(new SocketsHttpHandler
        { ConnectTimeout = TimeSpan.FromSeconds(timeouts.ConnectSeconds) });
}
