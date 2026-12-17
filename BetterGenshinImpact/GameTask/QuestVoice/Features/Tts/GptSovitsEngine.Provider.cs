using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Configuration;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;

namespace BetterGenshinImpact.GameTask.QuestVoice.Features.Tts;

/// <summary>Only supplements the ordinary Provider capabilities, and the rights to cut, Unknown and emptying are still owned by the original engine. </summary>
public sealed partial class GptSovitsEngine
{
    /// <summary>Describe actual supported full and streaming features. </summary>
    public TtsProviderInfo Info => TtsProviderRegistry.GetInfo("gpt-sovits");
    /// <summary>Reject non-HTTP addresses and service URLs with credentials/queries/fragments. </summary>
    public void Validate(AppSettings settings)
    {
        var url = settings.TtsServiceUrl;
        if (!url.IsAbsoluteUri || url.Scheme is not ("http" or "https") || string.IsNullOrEmpty(url.Host)
            || !string.IsNullOrEmpty(url.UserInfo) || !string.IsNullOrEmpty(url.Query) || !string.IsNullOrEmpty(url.Fragment))
            throw new VoiceException(VoiceErrorCode.Configuration, "GPT-SoVITS 地址必须为完整 HTTP/HTTPS 服务地址，不带凭据、查询或片段。");
        if (settings.Timeouts.ConnectSeconds is < 1 or > 120 || settings.Timeouts.RequestSeconds is < 1 or > 600
            || settings.Timeouts.SynthesisSeconds is < 1 or > 600)
            throw new VoiceException(VoiceErrorCode.Configuration, "连接超时应为 1～120 秒，请求/合成超时应为 1～600 秒。");
    }
    /// <summary>api_v2 does not have a general voice list and returns the currently configured default voice. </summary>
    public Task<IReadOnlyList<TtsVoiceInfo>> GetVoicesAsync(AppSettings settings, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Task.FromResult<IReadOnlyList<TtsVoiceInfo>>(new[] { new TtsVoiceInfo("configured", settings.Voice.Name, "zh") });
    }
    /// <summary>Only detect docs, and will never cancel Unknown or issue a cutoff due to successful detection. </summary>
    public async Task<string> ProbeAsync(AppSettings settings, CancellationToken token)
    {
        Validate(settings);
        using var client = clientFactory(settings.Timeouts);
        client.Timeout = TimeSpan.FromSeconds(settings.Timeouts.RequestSeconds);
        using var response = await client.GetAsync(new Uri(settings.TtsServiceUrl, "docs"),
            HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new VoiceException(VoiceErrorCode.Unreachable, $"GPT-SoVITS connection detection failed: HTTP {(int)response.StatusCode}.");
        return $"HTTP {(int)response.StatusCode} responded; actual composition and backend idle status need to be verified.";
    }
}
