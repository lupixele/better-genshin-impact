using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.Core.Config;

/// <summary>The new engine saves instances and default sounds independently; role profiles only save references. </summary>
public partial class QuestVoiceEngineConfig : ObservableObject
{
    /// <summary>The root address of the local or default service, retaining the reverse proxy subpath. </summary>
    [ObservableProperty] private string _localUrl = "";
    /// <summary> Optional remote instance address. </summary>
    [ObservableProperty] private string _remoteUrl = "";
    /// <summary>Current default instance, does not change other engine selections. </summary>
    [ObservableProperty] private bool _useRemote;
    /// <summary>Default sound for the engine; not equivalent to the character directory profile ID. </summary>
    [ObservableProperty] private string _voiceId = "";
    /// <summary> Languages ​​supported by the service. </summary>
    [ObservableProperty] private string _language = "zh";
    /// <summary>OpenAI compatible model name. </summary>
    [ObservableProperty] private string _model = "tts-1";
    /// <summary>Explicitly declared audio format. </summary>
    [ObservableProperty] private string _format = "wav";
    /// <summary> Optional service key, only sent through request headers and not entered in the log. </summary>
    [ObservableProperty] private string _apiKey = "";
    /// <summary>Speed ​​multiplier, 1 is the default. </summary>
    [ObservableProperty] private double _rate = 1;
    /// <summary>VOICEVOX pitchScale。</summary>
    [ObservableProperty] private double _pitch;

    /// <summary>The full default value requires no additional installation and does not overwrite old configurations. </summary>
    public static Dictionary<string, QuestVoiceEngineConfig> Defaults() => new()
    {
        ["voicevox"] = new() { LocalUrl = "http://127.0.0.1:50021/", VoiceId = "0", Language = "ja" },
        ["vits-simple-api"] = new() { LocalUrl = "http://127.0.0.1:23456/", VoiceId = "VITS:0", Language = "auto" },
        ["openai-speech"] = new() { LocalUrl = "https://api.openai.com/v1/", VoiceId = "alloy", Format = "mp3" }
    };
}
