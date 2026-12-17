using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Configuration;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;

namespace BetterGenshinImpact.GameTask.QuestVoice.Features.Tts;

/// <summary>Current VITS/BERT-VITS2 text synthesis for vits-simple-api; does not include transformations or GPT bypass. </summary>
public sealed class VitsSimpleApiTtsProvider(Func<TimeoutSettings, HttpClient> clientFactory) : HttpSpeechProvider(clientFactory)
{
    /// <summary>Description of independent abilities. </summary>
    public override TtsProviderInfo Info => TtsProviderRegistry.GetInfo("vits-simple-api");
    /// <summary>The model type and ID together form a stable voice reference to avoid string binding of different models with id=0. </summary>
    private static (string Model, int Id) ParseVoice(string? voice)
    {
        var parts = voice?.Split(':');
        if (parts?.Length != 2 || parts[0] is not ("VITS" or "BERT-VITS2")
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id < 0)
            throw Configuration("vits-simple-api sound format should be VITS:0 or BERT-VITS2:0.");
        return (parts[0], id);
    }
    /// <summary>Only publishes the implemented language and speed, and does not guess the necessary parameters of other models. </summary>
    protected override void ValidateVoice(AppSettings settings)
    {
        ParseVoice(settings.Provider?.VoiceId);
        var extra = settings.Extra ?? new();
        if (extra.Language is not ("auto" or "zh" or "ja" or "en") || !double.IsFinite(extra.Rate) || extra.Rate is < .5 or > 2)
            throw Configuration("VITS语言应为 auto/zh/ja/en，速度应为 0.5～2。");
    }
    /// <summary>The key is only in the request header and never spelled into the URL. </summary>
    private static HttpRequestMessage Authorize(AppSettings settings, HttpRequestMessage message)
    {
        if (!string.IsNullOrEmpty(settings.Extra?.ApiKey)) message.Headers.Add("X-API-KEY", settings.Extra.ApiKey);
        return message;
    }
    /// <summary>Only enumerate the model types that can be synthesized by this client. </summary>
    protected override async Task<IReadOnlyList<TtsVoiceInfo>> ReadVoicesAsync(AppSettings settings, HttpClient client, CancellationToken token)
    {
        using var json = await JsonAsync(client, Authorize(settings, new(HttpMethod.Get, Endpoint(settings, "voice/speakers"))), token).ConfigureAwait(false);
        var result = new List<TtsVoiceInfo>();
        foreach (var group in json.RootElement.EnumerateObject())
        {
            if (group.Name is not ("VITS" or "BERT-VITS2")) continue;
            foreach (var item in group.Value.EnumerateArray())
            {
                var id = group.Name + ":" + item.GetProperty("id").GetInt32().ToString(CultureInfo.InvariantCulture);
                var languages = new List<string>();
                foreach (var language in item.GetProperty("lang").EnumerateArray()) languages.Add(language.GetString() ?? "");
                result.Add(new(id, group.Name + " · " + item.GetProperty("name").GetString(), string.Join('/', languages)));
            }
        }
        return result.AsReadOnly();
    }
    /// <summary>POST JSON avoids writing dialogue to the proxy URL log and forces complete WAV. </summary>
    protected override async Task<(WavAudio, TtsAudioEncoding)> ReadSpeechAsync(AppSettings settings, TtsRequest request, HttpClient client, CancellationToken token)
    {
        var (model, id) = ParseVoice(settings.Provider!.VoiceId);
        var extra = settings.Extra ?? new(Language: "auto");
        var message = Authorize(settings, new(HttpMethod.Post, Endpoint(settings, "voice/" + model.ToLowerInvariant()))
        { Content = JsonContent.Create(new { text = request.Text, id, lang = extra.Language, length = 1 / extra.Rate, format = "wav", streaming = false }) });
        // Upstream currently matches JSON by the full Content-Type string and cannot be accompanied by a default charset.
        message.Content!.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        var bytes = await SendAsync(client, message, token).ConfigureAwait(false);
        return (await DecodeAsync(bytes, TtsAudioEncoding.Pcm16Wav, token).ConfigureAwait(false), TtsAudioEncoding.Pcm16Wav);
    }
}
