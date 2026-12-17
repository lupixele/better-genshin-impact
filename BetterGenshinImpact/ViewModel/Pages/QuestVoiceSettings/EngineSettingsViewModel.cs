using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.QuestVoice;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Routing;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Tts;
using BetterGenshinImpact.Service;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterGenshinImpact.ViewModel.Pages.QuestVoiceSettings;

/// <summary>The interaction boundary set by the independent engine; only constructs explicit sound snapshots and does not modify the global engine. </summary>
public abstract partial class EngineSettingsViewModel : ObservableObject
{
    /// <summary>The configuration host shared with the run page. </summary>
    private readonly QuestVoiceSettingsViewModel _host;
    /// <summary>Production configuration snapshot factory. </summary>
    private readonly QuestVoiceSessionFactory _factory;
    /// <summary>Has production services that are mutually exclusive for player and audition. </summary>
    private readonly QuestVoiceService _service;
    /// <summary>The independent configuration identity of the current subscription. </summary>
    private QuestVoiceEngineConfig? _observedConfig;
    /// <summary>Subscribe to the shared manager only when the sound library is displayed for the first time, and do not actively read the directory. </summary>
    private QuestVoiceManagementViewModel? _observedManagement;
    /// <summary>Reject late asynchronous results after switching pages, instances or configurations. </summary>
    private int _generation;
    /// <summary> Whether the current engine is being displayed. </summary>
    private bool _active;
    /// <summary>Fixed engine identifier, independent of the global default engine. </summary>
    public string ProviderId { get; }
    /// <summary>The real name and capabilities provided by the registry. </summary>
    public TtsProviderInfo Provider => TtsProviderRegistry.GetInfo(ProviderId);
    /// <summary>Bind the existing persistence configuration and do not establish a second set of storage mechanisms. </summary>
    public QuestVoiceEngineConfig? EngineConfig => _factory.ExtraConfig(ProviderId);
    /// <summary>The only manager of shared sound directories, responsible for unified storage and reference deletion protection. </summary>
    public QuestVoiceManagementViewModel Management
    {
        get
        {
            var management = _host.Management;
            if (!ReferenceEquals(_observedManagement, management))
            {
                if (_observedManagement is not null)
                {
                    _observedManagement.PropertyChanged -= OnManagementChanged;
                    _observedManagement.Profiles.CollectionChanged -= OnRegisteredProfilesChanged;
                }
                _observedManagement = management;
                management.PropertyChanged += OnManagementChanged;
                management.Profiles.CollectionChanged += OnRegisteredProfilesChanged;
            }
            return management;
        }
    }
    /// <summary>Catalog entry of the current engine; switching only filters the display and does not change the existing references. </summary>
    public IEnumerable<QuestVoiceManagementProfile> RegisteredProfiles => Management.Profiles.Where(x => x.ProviderId == ProviderId);
    /// <summary>Filter shared selections to prevent entries from other engines from entering the current editor. </summary>
    public QuestVoiceManagementProfile? SelectedRegisteredProfile
    {
        get => Management.SelectedProfile is { } profile && profile.ProviderId == ProviderId ? profile : null;
        set
        {
            // Temporary null values ​​are ignored when the list is rebuilt, and other engine selections are never overridden by this editor.
            if (value is not null && value.ProviderId == ProviderId && Management.Profiles.Contains(value))
                Management.SelectedProfile = value;
        }
    }
    /// <summary>Deletion is only open to the current engine and selected entries that allow editing. </summary>
    public bool CanDeleteRegisteredProfile => Management.CanEditDraft && SelectedRegisteredProfile is not null;
    /// <summary>A list obtained by user explicit refresh or static enumeration. </summary>
    public ObservableCollection<TtsVoiceInfo> Voices { get; } = new();
    /// <summary>Sound IDs can be saved independently of the suggestion list. </summary>
    public string VoiceId
    {
        get => EngineConfig?.VoiceId ?? "";
        set
        {
            if (value is null) return;
            if (EngineConfig is { } config) config.VoiceId = value;
        }
    }
    /// <summary>Ignore the temporarily empty selection caused by refresh and retain the existing sound ID. </summary>
    public TtsVoiceInfo? SelectedVoice
    {
        get => Voices.FirstOrDefault(x => x.Id == VoiceId);
        set { if (value is not null) VoiceId = value.Id; }
    }
    /// <summary>The local address draft can be edited, and illegal values ​​will not enter the production configuration. </summary>
    [ObservableProperty] private string _localUrlDraft = "";
    /// <summary>The remote address draft can be edited and saved independently from the local address. </summary>
    [ObservableProperty] private string _remoteUrlDraft = "";
    /// <summary>The address verification prompt does not contain user input or keys. </summary>
    [ObservableProperty] private string _urlValidationMessage = "";
    /// <summary>Lightweight feedback of the current command, does not echo the service exception text. </summary>
    [ObservableProperty] private string _statusMessage = "";
    /// <summary>Refresh the interface status of the list. </summary>
    [ObservableProperty] private bool _isRefreshing;
    /// <summary>The audition status owned by this setting item. </summary>
    [ObservableProperty] private bool _isTesting;
    /// <summary>The trial text is sent only after the user explicitly clicks on it. </summary>
    [ObservableProperty] private string _testText = "Hello, traveler. Welcome to Teyvat.";
    /// <summary>The free display name used when adding the universal voice library; if left blank, the selected voice name will be used. </summary>
    [ObservableProperty] private string _voiceDisplayName = "";
    /// <summary>The voice library is collapsed by default, and the routing directory is read only after it is expanded for the first time. </summary>
    [ObservableProperty] private bool _isLibraryExpanded;
    /// <summary>No new auditions are started during official sessions, clearings, or other auditions. </summary>
    public bool CanTest => !_host.Status.IsRunning && !_host.Status.IsBusy && !_host.Status.BackendUnknown && !IsTesting;

    /// <summary>Establishes an independent configuration subscription; no network access is required during construction. </summary>
    protected EngineSettingsViewModel(string providerId, QuestVoiceSettingsViewModel host,
        QuestVoiceSessionFactory factory, QuestVoiceService service)
    {
        ProviderId = providerId;
        _host = host;
        _factory = factory;
        _service = service;
        _host.Config.PropertyChanged += OnHostConfigChanged;
        _host.PropertyChanged += OnHostStatusChanged;
        ObserveConfig();
    }

    /// The <summary> switch only invalidates old results; OpenAI native recommendations are read on page entry. </summary>
    public void SetActive(bool active)
    {
        _active = active;
        Invalidate();
        OnPropertyChanged(nameof(SelectedRegisteredProfile));
        if (active && IsLibraryExpanded) _ = EnsureRegisteredProfilesAsync();
        if (active && ProviderId == "openai-speech") _ = RefreshVoicesAsync();
    }

    /// <summary>Resubscribe when replacing the configuration dictionary and retain the identity judgment of the new instance. </summary>
    private void ObserveConfig()
    {
        var current = EngineConfig;
        if (ReferenceEquals(_observedConfig, current)) return;
        if (_observedConfig is not null) _observedConfig.PropertyChanged -= OnEngineConfigChanged;
        _observedConfig = current;
        if (current is not null) current.PropertyChanged += OnEngineConfigChanged;
        LocalUrlDraft = current?.LocalUrl ?? "";
        RemoteUrlDraft = current?.RemoteUrl ?? "";
        Invalidate();
        Voices.Clear();
        OnPropertyChanged(nameof(EngineConfig));
        NotifyVoice();
    }

    /// <summary>Changes to the global default engine do not affect the drop-down selection on this page. </summary>
    private void OnHostConfigChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(QuestVoiceConfig.ExtraProviders)) ObserveConfig();
    }

    /// <summary>The running status is delivered to the UI thread by the host, and only the audition availability is updated. </summary>
    private void OnHostStatusChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(QuestVoiceSettingsViewModel.Status)) return;
        OnPropertyChanged(nameof(CanTest));
        TestVoiceCommand.NotifyCanExecuteChanged();
    }

    /// <summary>All parameter changes reject old asynchronous results, and network sounds are only refreshed explicitly. </summary>
    private void OnEngineConfigChanged(object? sender, PropertyChangedEventArgs args)
    {
        Invalidate();
        if (args.PropertyName == nameof(QuestVoiceEngineConfig.LocalUrl)) LocalUrlDraft = EngineConfig?.LocalUrl ?? "";
        if (args.PropertyName == nameof(QuestVoiceEngineConfig.RemoteUrl)) RemoteUrlDraft = EngineConfig?.RemoteUrl ?? "";
        if (args.PropertyName is nameof(QuestVoiceEngineConfig.LocalUrl) or nameof(QuestVoiceEngineConfig.RemoteUrl)
            or nameof(QuestVoiceEngineConfig.UseRemote) or nameof(QuestVoiceEngineConfig.ApiKey)) Voices.Clear();
        NotifyVoice();
        // OpenAI's voices are local suggestions; the VoiceId is retained and the suggestions are refreshed when the model changes.
        if (_active && ProviderId == "openai-speech" && args.PropertyName == nameof(QuestVoiceEngineConfig.Model))
            _ = RefreshVoicesAsync();
    }

    /// <summary>Input delay is controlled by view binding, where only legal root addresses are verified and saved. </summary>
    partial void OnLocalUrlDraftChanged(string value) => SaveUrl(value, false);
    /// <summary>Remote empty drafts are allowed to be retained, but valid saved addresses cannot be overwritten. </summary>
    partial void OnRemoteUrlDraftChanged(string value) => SaveUrl(value, true);
    /// <summary>Name editing invalidates the late interface prompt of the previous registration operation and does not rewrite the existing profile. </summary>
    partial void OnVoiceDisplayNameChanged(string value) => Invalidate();
    /// <summary>The directory is prepared only when the user expands it to avoid reading routes just by editing engine parameters. </summary>
    partial void OnIsLibraryExpandedChanged(bool value)
    { if (value) _ = EnsureRegisteredProfilesAsync(); }

    /// <summary>The prompt after the shared directory is loaded is still protected by the page generation and configuration identity. </summary>
    private async Task EnsureRegisteredProfilesAsync()
    {
        var generation = Interlocked.Increment(ref _generation);
        var identity = EngineConfig;
        IsRefreshing = false;
        try
        {
            await Management.EnsureLoadedAsync();
            if (!IsCurrent(generation, identity)) return;
            NotifyRegisteredProfiles();
            if (!Management.IsLoaded) StatusMessage = "The sound library has not been loaded, please check the mapping directory.";
        }
        catch (Exception)
        { if (IsCurrent(generation, identity)) StatusMessage = "Failed to read the sound library, please check whether the mapping directory is readable."; }
    }

    /// <summary>The entry addition and deletion synchronization list of the directory, the data always comes from the share manager. </summary>
    private void OnRegisteredProfilesChanged(object? sender, NotifyCollectionChangedEventArgs args) => NotifyRegisteredProfiles();

    /// <summary> Refresh the projection of the current engine after sharing selection, editing permissions, or item name changes. </summary>
    private void OnManagementChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(QuestVoiceManagementViewModel.SelectedProfile)
            or nameof(QuestVoiceManagementViewModel.CanEditDraft) or nameof(QuestVoiceManagementViewModel.VoiceChoices))
            NotifyRegisteredProfiles();
    }

    /// <summary>Only updates directory display and deletes availability, without writing any references. </summary>
    private void NotifyRegisteredProfiles()
    {
        OnPropertyChanged(nameof(RegisteredProfiles));
        OnPropertyChanged(nameof(SelectedRegisteredProfile));
        OnPropertyChanged(nameof(CanDeleteRegisteredProfile));
        DeleteRegisteredProfileCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Execute manager deletion after rechecking the current engine selection, retaining its reference protection. </summary>
    [RelayCommand(CanExecute = nameof(CanDeleteRegisteredProfile))]
    private void DeleteRegisteredProfile()
    {
        if (SelectedRegisteredProfile is not { } profile || profile.ProviderId != ProviderId) return;
        Management.SelectedProfile = profile;
        if (Management.DeleteProfileCommand.CanExecute(null)) Management.DeleteProfileCommand.Execute(null);
    }
    /// <summary>Reject credentials, queries, and fragments to prevent keys from being written to URLs. </summary>
    private void SaveUrl(string value, bool remote)
    {
        Invalidate();
        if (EngineConfig is not { } config) return;
        var valid = IsValidUrl(value);
        if (valid)
        {
            if (remote) config.RemoteUrl = value.Trim(); else config.LocalUrl = value.Trim();
        }
        UrlValidationMessage = (!IsValidUrl(LocalUrlDraft) || (!string.IsNullOrWhiteSpace(RemoteUrlDraft) && !IsValidUrl(RemoteUrlDraft)))
            ? "请填写 HTTP/HTTPS 根地址，不含凭据、查询或片段；非法输入仅保留为草稿。" : "";
    }

    /// <summary>Align with the root path rules of the production HTTP Provider; GPT-SoVITS settings share the same rules. </summary>
    internal static bool IsValidUrl(string value) => Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri)
        && uri.Scheme is "http" or "https" && !string.IsNullOrEmpty(uri.Host) && string.IsNullOrEmpty(uri.UserInfo)
        && string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment);

    /// <summary>When the draft address is not yet valid, avoid pretending to be an old address and entering it in advance to make a request. </summary>
    private bool HasValidActiveUrl() => !Provider.Capabilities.ServerConnection
        || IsValidUrl(EngineConfig?.UseRemote == true ? RemoteUrlDraft : LocalUrlDraft);

    /// <summary>Generation and configuration object identity work together to protect asynchronous commits. </summary>
    private bool IsCurrent(int generation, QuestVoiceEngineConfig? identity) => _active
        && generation == Volatile.Read(ref _generation) && ReferenceEquals(identity, EngineConfig);

    /// <summary>Invalidate old results but do not cancel background wrap-ups owned by the production service. </summary>
    private void Invalidate()
    {
        Interlocked.Increment(ref _generation);
        IsRefreshing = false;
    }

    /// <summary>Synchronize sound ID and drop-down display without clearing unknown IDs. </summary>
    private void NotifyVoice()
    { OnPropertyChanged(nameof(VoiceId)); OnPropertyChanged(nameof(SelectedVoice)); }

    /// <summary>Explicit Provider, instance and sound to ensure that the test does not switch the global default engine. </summary>
    private RoutingVoice CreateProfile() => new("settings-preview-" + ProviderId, Provider.DisplayName, "", "", "", "",
        ProviderId: ProviderId, InstanceId: Provider.Capabilities.ServerConnection && EngineConfig?.UseRemote == true ? "remote" : "local",
        ProviderVoiceId: VoiceId);

    /// <summary>Give the current explicit sound to the universal manager to create or reuse profiles, without updating other profile references. </summary>
    [RelayCommand]
    private async Task RegisterVoiceAsync()
    {
        if (!HasValidActiveUrl()) { StatusMessage = "Please correct the service address of the current instance first."; return; }
        var generation = Interlocked.Increment(ref _generation);
        var identity = EngineConfig;
        IsRefreshing = false;
        try
        {
            // The registered frontier is verified using production parameters; this step is not connected to the Internet and does not modify the default engine.
            var profile = CreateProfile();
            _factory.CreateVoiceSettings(profile);
            var displayName = string.IsNullOrWhiteSpace(VoiceDisplayName)
                ? SelectedVoice?.DisplayName ?? VoiceId : VoiceDisplayName.Trim();
            await _host.Management.RegisterProviderVoiceAsync(ProviderId, profile.InstanceId!, VoiceId, displayName);
            if (IsCurrent(generation, identity)) StatusMessage = "Added as a voice, assignable to a character or default NPC on the Characters page.";
        }
        catch (Exception)
        {
            if (IsCurrent(generation, identity)) StatusMessage = "Failed to add voice, please check the voice and instance parameters, and whether the character directory is writable.";
        }
    }

    /// <summary>Read the sound list through the service layer; the view model does not directly access the engine. </summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task RefreshVoicesAsync()
    {
        if (!_active) return;
        if (!HasValidActiveUrl()) { StatusMessage = "Please correct the service address of the current instance first."; return; }
        var generation = Interlocked.Increment(ref _generation);
        var identity = EngineConfig;
        IsRefreshing = true;
        StatusMessage = "Reading sound list...";
        try
        {
            var settings = _factory.CreateVoiceSettings(CreateProfile(), validateProvider: false);
            var voices = await _service.GetVoicesAsync(settings);
            if (!IsCurrent(generation, identity)) return;
            Voices.Clear();
            foreach (var voice in voices) Voices.Add(voice);
            NotifyVoice();
            StatusMessage = ProviderId == "openai-speech" ? "Local sound recommendations have been updated; please verify connection and authentication by listening."
                : $"{voices.Count} items have been read; the original sound ID is retained, please listen to the actual synthesis.";
        }
        catch (Exception)
        {
            // Service exceptions may carry authentication headers or response bodies, so only fixed diagnostics are shown.
            if (IsCurrent(generation, identity)) StatusMessage = "Failed to read the sound, please check the instance address, service status and authentication settings.";
        }
        finally { if (IsCurrent(generation, identity)) IsRefreshing = false; }
    }

    /// <summary>Listen to explicit voices through production services, reusing mutexes and native players. </summary>
    [RelayCommand(CanExecute = nameof(CanTest))]
    private async Task TestVoiceAsync(CancellationToken token)
    {
        if (!HasValidActiveUrl()) { StatusMessage = "Please correct the service address of the current instance first."; return; }
        var generation = Interlocked.Increment(ref _generation);
        var identity = EngineConfig;
        IsRefreshing = false;
        IsTesting = true;
        StatusMessage = "Listening now…";
        try
        {
            await _service.TestVoiceAsync(TestText, CreateProfile(), token);
            if (IsCurrent(generation, identity)) StatusMessage = "The trial playback is completed.";
        }
        catch (OperationCanceledException)
        { if (IsCurrent(generation, identity)) StatusMessage = "The audition has been cancelled."; }
        catch (Exception)
        { if (IsCurrent(generation, identity)) StatusMessage = "The audition failed, please check the sound, service parameters and connection; automatic dubbing needs to be stopped first."; }
        finally { IsTesting = false; }
    }

    /// <summary>This setting item can request to stop playback immediately after starting the audition. </summary>
    [RelayCommand(CanExecute = nameof(IsTesting))]
    private void CancelTestVoice() => _service.CancelTestSpeech();

    /// <summary> Command status synchronizes audition ownership and always allows retesting when completed. </summary>
    partial void OnIsTestingChanged(bool value)
    {
        OnPropertyChanged(nameof(CanTest));
        TestVoiceCommand.NotifyCanExecuteChanged();
        CancelTestVoiceCommand.NotifyCanExecuteChanged();
    }
}
