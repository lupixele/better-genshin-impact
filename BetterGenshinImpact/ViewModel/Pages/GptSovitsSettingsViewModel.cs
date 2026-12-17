using System;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.QuestVoice;
using BetterGenshinImpact.Service;
using BetterGenshinImpact.ViewModel.Pages.QuestVoiceSettings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterGenshinImpact.ViewModel.Pages;

/// <summary>GPT-SoVITS service connection and streaming settings; sound resources are managed by a shared sound library. </summary>
public partial class GptSovitsSettingsViewModel : ObservableObject
{
    /// <summary>Reuse the production snapshot factory, and the setting layer does not implement the HTTP protocol. </summary>
    private readonly QuestVoiceSessionFactory _factory;
    /// <summary>The connection test is sent through the service layer, and the ViewModel does not directly access the engine. </summary>
    private readonly QuestVoiceService _service;
    /// <summary>Connection configuration generation, late detection must not pollute another instance. </summary>
    private int _connectionGeneration;
    /// <summary>Set the host model of the window. </summary>
    public QuestVoiceSettingsViewModel Owner { get; }
    /// <summary>The original configuration of the host, no data migration. </summary>
    public QuestVoiceConfig Config => Owner.Config;
    /// <summary>The only Profile draft and auto-save status. </summary>
    public QuestVoiceManagementViewModel Management => Owner.Management;
    /// <summary>Connection status is only updated by explicit testing and does not represent real inference or backend idleness. </summary>
    [ObservableProperty] private string _connectionStatus = "Connection not detected yet";
    /// <summary>URL input draft, illegal input will not replace the valid host configuration. </summary>
    [ObservableProperty] private string _serviceUrl;
    /// <summary>Address verification prompt; empty means the current input is valid. </summary>
    [ObservableProperty] private string _urlValidationMessage = "";

    /// <summary>Bind independent settings and do not change the global default engine. </summary>
    public GptSovitsSettingsViewModel(QuestVoiceSettingsViewModel owner, QuestVoiceSessionFactory factory, QuestVoiceService service)
    {
        Owner = owner; _factory = factory; _service = service;
        _serviceUrl = ActiveServiceUrl;
        Config.PropertyChanged += OnConfigChanged;
    }

    /// <summary>Local and remote instances save addresses respectively. </summary>
    private string ActiveServiceUrl
    {
        get => Config.UseRemoteService ? Config.RemoteServiceUrl : Config.ServiceUrl;
        set { if (Config.UseRemoteService) Config.RemoteServiceUrl = value; else Config.ServiceUrl = value; }
    }

    /// <summary>Load the sound line library when entering GPT-SoVITS, and select the first sound line if no GPT sound line is selected. </summary>
    public async Task SelectFirstProfileAsync()
    {
        await Management.EnsureLoadedAsync();
        if (Management.SelectedProfile?.ProviderId != "gpt-sovits")
            Management.SelectedProfile = Management.GptProfiles.FirstOrDefault();
    }

    /// <summary>Switch the local and remote instances to restore their respective URLs and discard the old connection diagnosis. </summary>
    private void OnConfigChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(QuestVoiceConfig.UseRemoteService) or nameof(QuestVoiceConfig.ServiceUrl) or nameof(QuestVoiceConfig.RemoteServiceUrl))
        {
            Interlocked.Increment(ref _connectionGeneration);
            if (ServiceUrl != ActiveServiceUrl && e.PropertyName == nameof(QuestVoiceConfig.UseRemoteService)) ServiceUrl = ActiveServiceUrl;
            ConnectionStatus = "The connection settings have been changed, please take the initiative to test";
        }
    }

    /// <summary>Only submit legal HTTP addresses and do not connect to the Internet when entering. </summary>
    partial void OnServiceUrlChanged(string value)
    {
        Interlocked.Increment(ref _connectionGeneration);
        if (!EngineSettingsViewModel.IsValidUrl(value))
        { UrlValidationMessage = "请输入有效的 HTTP/HTTPS 地址（不含账号、查询参数或片段）"; return; }
        ActiveServiceUrl = value.Trim();
        UrlValidationMessage = "";
    }

    /// <summary>Explicit read-only detection, no synthesis, power-cutting or clearing of unknown backend states. </summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task ProbeAsync(CancellationToken token)
    {
        var generation = Interlocked.Increment(ref _connectionGeneration);
        try
        {
            if (ServiceUrl.Trim() != ActiveServiceUrl.Trim()) { ConnectionStatus = "Please enter a valid URL first"; return; }
            var result = await _service.ProbeAsync(_factory.CreateProviderSettings("gpt-sovits", false), token);
            if (generation == _connectionGeneration) ConnectionStatus = result;
        }
        catch (OperationCanceledException) { }
        catch { if (generation == _connectionGeneration) ConnectionStatus = "Connection failed, please check service, URL and timeout."; }
    }
}
