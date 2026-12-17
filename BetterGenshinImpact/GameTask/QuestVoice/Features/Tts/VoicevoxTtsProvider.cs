using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Configuration;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;

namespace BetterGenshinImpact.GameTask.QuestVoice.Features.Tts;

/// <summary>VOICEVOX Official two-phase HTTP protocol; does not install models or start services. </summary>
public sealed class VoicevoxTtsProvider(Func<TimeoutSettings, HttpClient> clientFactory) : HttpSpeechProvider(clientFactory)
{
    /// <summary>Description of independent abilities. </summary>
    public override TtsProviderInfo Info => TtsProviderRegistry.GetInfo("voicevox");
    /// <summary>style ID and official normal voice parameter range. </summary>
    protected override void ValidateVoice(AppSettings settings)
    {
        var extra = settings.Extra ?? new();
        if (!int.TryParse(settings.Provider?.VoiceId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id < 0)
            throw Configuration("VOICEVOX sound must be a valid style ID.");
        if (!double.IsFinite(extra.Rate) || extra.Rate is < .5 or > 2 || !double.IsFinite(extra.Pitch) || extra.Pitch is < -.15 or > .15)
            throw Configuration("VOICEVOX speed should be 0.5~2 and pitch should be -0.15~0.15.");
    }
    /// <summary>Distinguish between the speaker display name and the actual style ID used for synthesis. </summary>
    protected override async Task<IReadOnlyList<TtsVoiceInfo>> ReadVoicesAsync(AppSettings settings, HttpClient client, CancellationToken token)
    {
        using var json = await JsonAsync(client, new(HttpMethod.Get, Endpoint(settings, "speakers")), token).ConfigureAwait(false);
        var result = new List<TtsVoiceInfo>();
        foreach (var speaker in json.RootElement.EnumerateArray())
            foreach (var style in speaker.GetProperty("styles").EnumerateArray())
                if (!style.TryGetProperty("type", out var type) || type.GetString() == "talk")
                    result.Add(new(style.GetProperty("id").GetInt32().ToString(CultureInfo.InvariantCulture),
                        speaker.GetProperty("name").GetString() + " · " + style.GetProperty("name").GetString(), "ja"));
        return result.AsReadOnly();
    }
    /// <summary>Keep the accent/phone field in the query intact and only replace the user-tunable parameters. </summary>
    protected override async Task<(WavAudio, TtsAudioEncoding)> ReadSpeechAsync(AppSettings settings, TtsRequest request, HttpClient client, CancellationToken token)
    {
        var speaker = settings.Provider!.VoiceId;
        var query = await SendAsync(client, new(HttpMethod.Post, Endpoint(settings, "audio_query?speaker=" + speaker + "&text=" + Uri.EscapeDataString(request.Text))), token, 2 * 1024 * 1024).ConfigureAwait(false);
        var body = JsonNode.Parse(query) as JsonObject ?? throw Invalid("VOICEVOX audio_query did not return an object.");
        body["speedScale"] = settings.Extra?.Rate ?? 1;
        body["pitchScale"] = settings.Extra?.Pitch ?? 0;
        var audio = await SendAsync(client, new(HttpMethod.Post, Endpoint(settings, "synthesis?speaker=" + speaker))
            { Content = JsonContent.Create(body) }, token).ConfigureAwait(false);
        return (await DecodeAsync(audio, TtsAudioEncoding.Pcm16Wav, token).ConfigureAwait(false), TtsAudioEncoding.Pcm16Wav);
    }
}
