using CommunityToolkit.Mvvm.ComponentModel;
using System.Collections.Generic;

namespace BetterGenshinImpact.Core.Config;

/// <summary>Automatic dubbing settings are unified and persistent by AllConfig; changes will take effect the next time dubbing is started (restart with new settings when closing the settings window). </summary>
public partial class QuestVoiceConfig : ObservableObject
{
    /// <summary>Real-time trigger page switch: when turned on, the screenshot will be started, and it will be paused during the running of independent tasks. </summary>
    [ObservableProperty] private bool _enabled;
    /// <summary>Add independent configuration of the engine and continue to use AllConfig serialization. </summary>
    [ObservableProperty] private Dictionary<string, QuestVoiceEngineConfig> _extraProviders = QuestVoiceEngineConfig.Defaults();
    /// <summary>The old version of GPT-SoVITS is retained by default; independent engine configurations do not cover each other. </summary>
    [ObservableProperty] private string _providerId = "gpt-sovits";
    /// <summary>Use remote instance; local ServiceUrl and voice fields continue to be retained. </summary>
    [ObservableProperty] private bool _useRemoteService;
    /// <summary>Remote api_v2 address, supports reverse proxy subpath. </summary>
    [ObservableProperty] private string _remoteServiceUrl = "";
    /// <summary>The GPT path accessible to the remote server, passed as is, without uploading files. </summary>
    [ObservableProperty] private string _remoteGptWeightsPath = "";
    /// <summary>SoVITS path accessible to the remote server. </summary>
    [ObservableProperty] private string _remoteSovitsWeightsPath = "";
    /// <summary>Reference audio path accessible to the remote server. </summary>
    [ObservableProperty] private string _remoteReferenceAudioPath = "";
    /// <summary>Verbatim text of the remote reference audio. </summary>
    [ObservableProperty] private string _remotePromptText = "";
    /// <summary>Connection timeout, seconds. </summary>
    [ObservableProperty] private int _connectTimeoutSeconds = 10;
    /// <summary>Detection/right removal request timeout, seconds. </summary>
    [ObservableProperty] private int _requestTimeoutSeconds = 30;
    /// <summary>Composition/draining wait limit, seconds; timeout does not mean that the GPT backend is idle. </summary>
    [ObservableProperty] private int _synthesisTimeoutSeconds = 180;
    /// <summary>Native GPT-SoVITS api_v2 HTTP service. </summary>
    [ObservableProperty] private string _serviceUrl = "http://127.0.0.1:9880/";
    /// <summary>Experimental sentence-based streaming dubbing; turned off by default, modified after stopping, and will take effect next time the dubbing is started. </summary>
    [ObservableProperty] private bool _streamingEnabled;
    /// <summary>The secret voice name of the default NPC and unbound characters. </summary>
    [ObservableProperty] private string _voiceName = "Default NPC";
    /// <summary>GPT weighted path, the backend must be able to access the same path. </summary>
    [ObservableProperty] private string _gptWeightsPath = "";
    /// <summary>SoVITS weight path. </summary>
    [ObservableProperty] private string _sovitsWeightsPath = "";
    /// <summary>Reference audio path. </summary>
    [ObservableProperty] private string _referenceAudioPath = "";
    /// <summary>Refer to the verbatim original text of the audio. </summary>
    [ObservableProperty] private string _promptText = "";
    /// <summary>Whether to read the external character directory, otherwise use the fixed voice line. </summary>
    [ObservableProperty] private bool _routingEnabled;
    /// <summary>Character/Traveler/Narrator/Default NPC mapping directory path. </summary>
    [ObservableProperty] private string _routingCatalogPath = "User/QuestVoice/routing.json";
    /// <summary>Only sample existing screenshots on the host at this interval and do not create a capturer. </summary>
    [ObservableProperty] private int _sampleIntervalMilliseconds = 150;

    /// <summary>The old configuration or manual editing may lack some engine entries. The default values ​​are filled in when loading, and the reader will no longer rewrite the configuration. </summary>
    partial void OnExtraProvidersChanged(Dictionary<string, QuestVoiceEngineConfig> value)
    {
        if (value is null)
        {
            ExtraProviders = QuestVoiceEngineConfig.Defaults();
            return;
        }
        foreach (var (id, defaults) in QuestVoiceEngineConfig.Defaults())
        {
            if (!value.TryGetValue(id, out var current) || current is null) value[id] = defaults;
        }
    }
}
