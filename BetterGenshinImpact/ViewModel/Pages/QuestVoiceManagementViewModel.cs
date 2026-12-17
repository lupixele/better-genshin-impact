using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.QuestVoice;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Routing;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Tts;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Routing;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Tts;
using BetterGenshinImpact.Service;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using System.Windows;
using BetterGenshinImpact.View.Windows;

namespace BetterGenshinImpact.ViewModel.Pages;

/// <summary>Manage independent drafts of external routing JSON without directly changing production sessions or unified configurations. </summary>
public partial class QuestVoiceManagementViewModel : ObservableObject
{
    /// <summary>Owner of page sharing status and configuration. </summary>
    private readonly QuestVoiceSettingsViewModel _owner;
    /// <summary>Resolve the current configuration file path and Provider settings. </summary>
    private readonly QuestVoiceSessionFactory _factory;
    /// <summary>Production audition and cancellation entrance. </summary>
    private readonly QuestVoiceService _service;
    /// <summary>Responsible for strict validation, optimistic locking and backup storage boundaries. </summary>
    private readonly RoutingCatalogStore _store;
    /// <summary>The actual loading target prevents old drafts from being mistakenly written into new files after modifying the path. </summary>
    private string? _loadedPath;
    /// <summary>Summary on load, refuse to overwrite external updates on save. </summary>
    private string? _expectedSha256;
    /// <summary>Suppress dirty status and traveler autocomplete when filling drafts. </summary>
    private bool _loading;
    /// <summary>Whether the directory has been loaded or explicitly created. </summary>
    [ObservableProperty] private bool _isLoaded;
    /// <summary>Writing is also prohibited during file operations in the editor itself. </summary>
    [ObservableProperty] private bool _isWorking;
    /// <summary>Any input that is not saved will be clearly marked. </summary>
    [ObservableProperty]
    private bool _hasChanges;
    /// <summary>The human-readable results of the editor's most recent operations. </summary>
    [ObservableProperty] private string _editStatus = "The role directory is being prepared; valid modifications are automatically saved and will take effect after closing the settings window.";
    /// <summary>The role list filters the text without modifying the directory. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FilteredSpeakers))]
    private string _speakerSearch = "";
    /// <summary>The selected character only determines the display, and the input is stored in the respective object. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedSpeakerVoiceId))]
    private QuestVoiceManagementSpeaker? _selectedSpeaker;
    /// <summary>Select independent voices. </summary>
    [ObservableProperty] private QuestVoiceManagementProfile? _selectedProfile;
    /// <summary>Multiple nicknames for players, one per line. </summary>
    [ObservableProperty] private string _playerNames = "";
    /// <summary>Traveler role reference, empty means unspecified. </summary>
    [ObservableProperty]
    private string _travelerId = "";
    /// <summary> Common NPC’s cryptic voice quotes. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedFallbackVoiceId))]
    private string _fallbackVoiceId = "";
    /// <summary>Narration voice quote. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedNarratorVoiceId))]
    private string _narratorVoiceId = "";
    /// <summary> Strategies to deal with when the character has no effective voice. </summary>
    [ObservableProperty] private MissingVoicePolicy _missingVoicePolicy;
    /// <summary>Independent voice audition text. </summary>
    [ObservableProperty] private string _previewText = "Hello, traveler. Welcome to Teyvat.";
    /// <summary>Temporarily empty selections in the pocket list cannot overwrite existing drafts. </summary>
    public string? SelectedFallbackVoiceId { get => FallbackVoiceId; set { if (CanEditDraft && value is not null) FallbackVoiceId = value; } }
    /// <summary>Temporarily empty selections in the narration list cannot overwrite existing drafts. </summary>
    public string? SelectedNarratorVoiceId { get => NarratorVoiceId; set { if (CanEditDraft && value is not null) NarratorVoiceId = value; } }
    /// <summary>Role references are cleared using explicit empty entries, and switching or refreshing the list retains the original input. </summary>
    public string? SelectedSpeakerVoiceId
    {
        get => SelectedSpeaker?.VoiceId;
        set { if (CanEditDraft && SelectedSpeaker is not null && value is not null) { SelectedSpeaker.VoiceId = value; OnPropertyChanged(); } }
    }
    /// <summary>All character drafts will not be lost with search filtering. </summary>
    public ObservableCollection<QuestVoiceManagementSpeaker> Speakers { get; } = new();
    /// <summary>Independent voice line draft, which can be shared by multiple characters. </summary>
    public ObservableCollection<QuestVoiceManagementProfile> Profiles { get; } = new();
    /// <summary>The read-only registry determines which providers can be selected. </summary>
    public IReadOnlyList<TtsProviderInfo> Providers => TtsProviderRegistry.Providers;
    /// <summary>Voice service instance option; empty means following the currently selected instance of the engine. </summary>
    public IReadOnlyList<KeyValuePair<string, string>> InstanceChoices { get; } =
        [new("", "follow current instance"), new("local", "local"), new("remote", "remote")];
    /// <summary>How to handle when the character’s voice cannot be found. </summary>
    public IReadOnlyList<KeyValuePair<MissingVoicePolicy, string>> MissingPolicyChoices { get; } =
        [new(MissingVoicePolicy.Fallback, "Use default NPC voices instead"), new(MissingVoicePolicy.Fail, "Report an error")];
    /// <summary>The search matches identity, official name, alias, and OCR error name simultaneously. </summary>
    public IEnumerable<QuestVoiceManagementSpeaker> FilteredSpeakers => Speakers.Where(x =>
        string.IsNullOrWhiteSpace(SpeakerSearch) || string.Join("\n", x.Id, x.Names, x.Aliases, x.Corrections)
            .Contains(SpeakerSearch.Trim(), StringComparison.OrdinalIgnoreCase));
    /// <summary>Run, Audition and Editor IO any busy freeze writing. </summary>
    public bool IsEditingAllowed => _owner.IsConfigEditable && !IsWorking;
    /// <summary>Editing content is only allowed if there is an actual draft. </summary>
    public bool CanEditDraft => IsEditingAllowed && IsLoaded;
    /// <summary>Bind the shared page state and do not create or destroy production services. </summary>
    public QuestVoiceManagementViewModel(QuestVoiceSettingsViewModel owner, QuestVoiceSessionFactory factory,
        QuestVoiceService service, RoutingCatalogStore store)
    {
        _owner = owner; _factory = factory; _service = service; _store = store;
        owner.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(QuestVoiceSettingsViewModel.IsConfigEditable) or nameof(QuestVoiceSettingsViewModel.Status)) RefreshAvailability();
        };
        owner.Config.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(QuestVoiceConfig.UseRemoteService))
            {
                // The old Profile that inherits the instance also needs to immediately update the local browsing and resource status, but does not change the binding.
                NotifyVoiceChoices();
                return;
            }
        };
        InitializeAutoSave();
    }

    /// <summary>This model maintains explicit draft status when fields change. </summary>
    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (!_loading && IsLoaded && e.PropertyName is nameof(PlayerNames) or nameof(TravelerId)
            or nameof(FallbackVoiceId) or nameof(NarratorVoiceId) or nameof(MissingVoicePolicy)) MarkDraftChanged();
        if (e.PropertyName is nameof(IsWorking) or nameof(IsLoaded)) RefreshAvailability();
    }

    /// <summary>Sync all commands and content freeze status. </summary>
    private void RefreshAvailability()
    {
        OnPropertyChanged(nameof(IsEditingAllowed)); OnPropertyChanged(nameof(CanEditDraft));
        LoadCommand.NotifyCanExecuteChanged(); DiscardAndReloadCommand.NotifyCanExecuteChanged();
        NewCatalogCommand.NotifyCanExecuteChanged(); ImportCommand.NotifyCanExecuteChanged();
        ExportCommand.NotifyCanExecuteChanged(); ValidateDraftCommand.NotifyCanExecuteChanged();
        AddSpeakerCommand.NotifyCanExecuteChanged(); DeleteSpeakerCommand.NotifyCanExecuteChanged();
        DeleteProfileCommand.NotifyCanExecuteChanged(); PreviewProfileCommand.NotifyCanExecuteChanged();
    }

    /// <summary>All write commands are checked again for frozen status at the execution entry. </summary>
    private void RequireEditable(bool requireDraft = true)
    {
        if (!_owner.IsConfigEditable || _service.Status.IsRunning || _service.Status.IsBusy || IsWorking) throw new InvalidOperationException("Running or listening is busy, please stop before editing.");
        if (requireDraft && !IsLoaded) throw new InvalidOperationException("Please load or create a new directory first.");
    }

    /// <summary>Display errors in both the editor and the existing diagnostic area of ​​the page. </summary>
    private void Report(Exception exception) { EditStatus = exception.Message; _owner.CommandError = exception.Message; }

    /// <summary>Execute editing commands uniformly to turn exceptions into visible diagnoses. </summary>
    private void Edit(Action action)
    {
        try { RequireEditable(); _owner.CommandError = ""; action(); } catch (Exception exception) { Report(exception); }
    }

    /// <summary>Freeze editing during file operations and ensure exceptions do not leave asynchronous commands. </summary>
    private async Task FileOperation(Func<Task> action)
    {
        var started = false;
        try { RequireEditable(false); _owner.CommandError = ""; IsWorking = true; started = true; await _saveGate.WaitAsync(); try { await action(); } finally { _saveGate.Release(); } }
        catch (OperationCanceledException) { EditStatus = "The operation has been canceled and the draft remains."; }
        catch (Exception exception) { Report(exception); }
        finally { if (started) IsWorking = false; }
    }

    /// <summary>Do not implicitly discard unsaved content. </summary>
    private void RequireCleanDraft()
    {
        if (HasChanges) throw new InvalidOperationException("There are unsaved drafts. Please save first, or explicitly click 'Discard Draft and Reload.'");
    }

    /// <summary>Explicit destructive operations use host theme confirmation; windowless component testing does not pop up the interface. </summary>
    private static bool ConfirmChange(string message) => Application.Current?.MainWindow is null
        || ThemedMessageBox.Question(message, "Confirm configuration operation", MessageBoxButton.YesNo, MessageBoxResult.No) == MessageBoxResult.Yes;

    /// <summary>Read the current configuration path and do not overwrite existing unsaved input. </summary>
    [RelayCommand(CanExecute = nameof(IsEditingAllowed))]
    private Task LoadAsync() => FileOperation(async () =>
    {
        RequireCleanDraft();
        var snapshot = await _store.LoadAsync(_factory.RoutingCatalogPath, serverSidePaths: _factory.RoutingServerSidePaths);
        Apply(snapshot.Catalog); _loadedPath = snapshot.CatalogPath; _expectedSha256 = snapshot.CatalogSha256;
        EditStatus = "Loaded:" + snapshot.CatalogPath;
    });

    /// <summary>The user must explicitly click this command to discard the draft; if the reading fails, the old draft will still be retained. </summary>
    [RelayCommand(CanExecute = nameof(IsEditingAllowed))]
    private Task DiscardAndReloadAsync() => FileOperation(async () =>
    {
        if (HasChanges && !ConfirmChange("Are you sure you want to discard your unsaved draft and reload?")) return;
        var snapshot = await _store.LoadAsync(_factory.RoutingCatalogPath, serverSidePaths: _factory.RoutingServerSidePaths);
        Apply(snapshot.Catalog); _loadedPath = snapshot.CatalogPath; _expectedSha256 = snapshot.CatalogSha256;
        EditStatus = "Old draft discarded and reloaded.";
    });

    /// <summary> Only allow explicit creation if the target file does not exist, to avoid bypassing file optimistic locking. </summary>
    [RelayCommand(CanExecute = nameof(IsEditingAllowed))]
    private void NewCatalog()
    {
        try
        {
            RequireEditable(false); RequireCleanDraft();
            var path = _factory.RoutingCatalogPath;
            if (_store.Exists(path)) throw new InvalidOperationException("The target file already exists. Please load it first. It cannot be directly overwritten and created.");
            Apply(new(2, "genshin", null, Array.Empty<string>(), null, null, MissingVoicePolicy.Fallback,
                Array.Empty<SpeakerDefinition>(), Array.Empty<RoutingVoice>()));
            _loadedPath = path; _expectedSha256 = null; MarkDraftChanged(); EditStatus = "An empty catalog draft has been created. Please add characters and voices and save it.";
        }
        catch (Exception exception) { Report(exception); }
    }

    /// <summary>Read the current target summary first, and then import other files; the import will not write the target file. </summary>
    [RelayCommand(CanExecute = nameof(IsEditingAllowed))]
    private Task ImportAsync() => FileOperation(async () =>
    {
        RequireCleanDraft();
        var dialog = new OpenFileDialog { Title = "Import role routing draft", Filter = "JSON files (*.json)|*.json", Multiselect = false };
        if (dialog.ShowDialog() != true) return;
        var target = _factory.RoutingCatalogPath;
        var targetHash = await _store.ReadSha256Async(target);
        var imported = await _store.LoadAsync(dialog.FileName, serverSidePaths: _factory.RoutingServerSidePaths);
        if (!ConfirmChange("After importing, the valid content will be automatically saved to the current routing directory and a backup will be retained. Are you sure to continue?")) return;
        Apply(imported.Catalog); _loadedPath = target; _expectedSha256 = targetHash; MarkDraftChanged();
        EditStatus = "The draft has been imported; it will be automatically saved and backed up after passing the verification.";
    });

    /// <summary>Export independent files without clearing the unsaved prompt in the current directory. </summary>
    [RelayCommand(CanExecute = nameof(CanEditDraft))]
    private Task ExportAsync() => FileOperation(async () =>
    {
        var dialog = new SaveFileDialog { Title = "Export draft route", Filter = "JSON files (*.json)|*.json", FileName = "routing.export.json", AddExtension = true };
        if (dialog.ShowDialog() != true) return;
        if (string.Equals(Path.GetFullPath(dialog.FileName), Path.GetFullPath(_factory.RoutingCatalogPath), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The export target cannot be the current configuration file, please use the save command.");
        var hash = await _store.ReadSha256Async(dialog.FileName);
        await _store.SaveAsync(dialog.FileName, BuildCatalog(), hash, serverSidePaths: _factory.RoutingServerSidePaths);
        EditStatus = "Draft exported; valid modifications to the current configuration continue to be saved automatically.";
    });

    /// <summary>Verifies in-memory drafts, does not read old JSON, does not start services or initiate network composition. </summary>
    [RelayCommand(CanExecute = nameof(CanEditDraft))]
    private void ValidateDraft() => Edit(() => { _store.Validate(BuildCatalog()); EditStatus = "The draft structure, provider and reference verification have passed; please listen and check the actual assets and connections."; });

    /// <summary>Added explicit character draft, no automatic saving. </summary>
    [RelayCommand(CanExecute = nameof(CanEditDraft))]
    private void AddSpeaker() => Edit(() =>
    {
        // Unsaved old identities are still available for reference migration and must be reserved along with the current identity.
        var id = UniqueId("speaker", Speakers.SelectMany(x => new[] { x.Id, x.OriginalId }));
        var item = new QuestVoiceManagementSpeaker(new(id, new[] { id }, Array.Empty<string>(), Array.Empty<string>(), null));
        AddSpeakerItem(item); SelectedSpeaker = item; MarkDraftChanged(); NotifyLists();
    });

    /// <summary>To refuse to delete the current traveler, the user must first explicitly change the traveler selection. </summary>
    [RelayCommand(CanExecute = nameof(CanEditDraft))]
    private void DeleteSpeaker() => Edit(() =>
    {
        if (SelectedSpeaker is not { } item) return;
        if (Same(TravelerId, item.Id) || Same(TravelerId, item.OriginalId)) throw new InvalidOperationException("The current character is a traveler, please change the traveler selection first.");
        if (!ConfirmChange("Confirm to delete role'" + item.Names + "'?'")) return;
        item.PropertyChanged -= OnSpeakerChanged; Speakers.Remove(item); SelectedSpeaker = null; MarkDraftChanged(); NotifyLists();
    });

    /// <summary>Any character, NPC divulgation or narration reference prevents profile deletion. </summary>
    [RelayCommand(CanExecute = nameof(CanEditDraft))]
    private void DeleteProfile() => Edit(() =>
    {
        if (SelectedProfile is not { } item) return;
        bool References(string? value) => Same(value, item.Id) || Same(value, item.OriginalId);
        var references = Speakers.Where(x => References(x.VoiceId)).Select(x => Same(x.OriginalId, TravelerId) ? "traveler" : x.Names).ToList();
        if (References(FallbackVoiceId)) references.Add("Unknown NPC");
        if (References(NarratorVoiceId)) references.Add("narration");
        if (references.Count > 0) throw new InvalidOperationException("This line is still quoted:" + string.Join("、", references) + ". Please unbind first.");
        if (!ConfirmChange("Confirm to delete voice line'" + item.Name + "'?'")) return;
        item.PropertyChanged -= OnProfileChanged; Profiles.Remove(item); SelectedProfile = null; MarkDraftChanged(); NotifyLists();
    });

    /// <summary>Only listen to the selected draft and go directly to the production service mutual exclusion, cancellation and emptying chain. </summary>
    [RelayCommand(CanExecute = nameof(CanEditDraft))]
    private async Task PreviewProfileAsync(CancellationToken token)
    {
        try
        {
            RequireEditable(); _owner.CommandError = "";
            if (SelectedProfile is null) throw new InvalidOperationException("Please select a voice line first.");
            await _service.TestVoiceAsync(PreviewText, BuildProfile(SelectedProfile), token);
            EditStatus = "The audition ends when the selected voice line is selected; the valid configuration is saved independently and automatically.";
        }
        catch (OperationCanceledException) { EditStatus = "Audition canceled, draft retained."; }
        catch (Exception exception) { Report(exception); }
    }

    /// <summary>Reuse the existing cancellation entry and can still be executed under busy conditions. </summary>
    [RelayCommand]
    private void CancelPreview() => _service.CancelTestSpeech();

    /// <summary> Select Traveler Default is the only entry that automatically fills in empty or blank entries. </summary>
    partial void OnTravelerIdChanged(string value)
    {
        if (_loading || !CanEditDraft || string.IsNullOrWhiteSpace(value) || Speakers.Any(x => Same(x.Id, value))) return;
        if (value is not ("aether" or "lumine")) return;
        var name = value == "aether" ? "null" : "fluorescent";
        AddSpeakerItem(new(new(value, new[] { name }, Array.Empty<string>(), Array.Empty<string>(), null)));
        MarkDraftChanged(); NotifyLists();
    }

    /// <summary>Switching the selected voice line only refreshes the preset list, and the respective input objects remain unchanged. </summary>
    partial void OnSelectedProfileChanged(QuestVoiceManagementProfile? value)
    {
        OnPropertyChanged(nameof(SelectedGptProfile));
        OnPropertyChanged(nameof(HasSelectedGptProfile));
        OnPropertyChanged(nameof(SelectedProfileDiagnostic));
        OnPropertyChanged(nameof(CanBrowseSelectedProfileAssets));
    }

    /// <summary>Construct v2 directories with respective drafts and migrate user-renamed identity references. </summary>
    private RoutingCatalog BuildCatalog()
    {
        string? VoiceReference(string value) => Optional(Profiles.FirstOrDefault(x => Same(x.OriginalId, value))?.Id ?? value);
        var traveler = Speakers.FirstOrDefault(x => Same(x.OriginalId, TravelerId))?.Id ?? TravelerId;
        return new(2, "genshin", Optional(traveler), Lines(PlayerNames), VoiceReference(NarratorVoiceId),
            VoiceReference(FallbackVoiceId), MissingVoicePolicy,
            Speakers.Select(x => new SpeakerDefinition(x.Id.Trim(), Lines(x.Names), Lines(x.Aliases), Lines(x.Corrections), VoiceReference(x.VoiceId))),
            Profiles.Select(BuildProfile));
    }

    /// <summary>The relative path of the local draft is always based on the loaded directory. Export and audition cannot drift with the target or working directory. </summary>
    private RoutingVoice BuildProfile(QuestVoiceManagementProfile item)
    {
        var voice = item.Build();
        var usesAssets = TtsProviderRegistry.GetInfo(voice.ProviderId).Capabilities.VoiceAssets;
        var remote = voice.InstanceId is null ? _factory.RoutingServerSidePaths : voice.InstanceId == "remote";
        if (!usesAssets || remote) return voice;
        var directory = Path.GetDirectoryName(Path.GetFullPath(_loadedPath ?? _factory.RoutingCatalogPath))!;
        string Asset(string path) => string.IsNullOrWhiteSpace(path) ? "" : Path.GetFullPath(path, directory);
        return voice with
        {
            GptWeightsPath = Asset(voice.GptWeightsPath), SovitsWeightsPath = Asset(voice.SovitsWeightsPath),
            ReferenceAudioPath = Asset(voice.ReferenceAudioPath)
        };
    }
    /// <summary>Replace the draft as a whole after successful reading; do not touch the old input until the file fails. </summary>
    private void Apply(RoutingCatalog catalog)
    {
        _loading = true;
        try
        {
            SelectedSpeaker = null; SelectedProfile = null;
            foreach (var item in Speakers) item.PropertyChanged -= OnSpeakerChanged;
            foreach (var item in Profiles) item.PropertyChanged -= OnProfileChanged;
            Speakers.Clear(); Profiles.Clear();
            foreach (var item in catalog.Speakers) AddSpeakerItem(new(item));
            foreach (var item in catalog.Voices) AddProfileItem(new(item));
            PlayerNames = string.Join("\n", catalog.PlayerNames); TravelerId = catalog.ProtagonistId ?? "";
            FallbackVoiceId = catalog.FallbackVoiceId ?? ""; NarratorVoiceId = catalog.NarratorVoiceId ?? "";
            MissingVoicePolicy = catalog.MissingVoicePolicy; IsLoaded = true; HasChanges = false; _savedProfiles = Profiles.ToDictionary(x => x.OriginalId, x => x.Build()); NotifyLists();
        }
        finally { _loading = false; }
    }

    /// <summary>Hook role row-level draft notifications. </summary>
    private void AddSpeakerItem(QuestVoiceManagementSpeaker item) { item.PropertyChanged += OnSpeakerChanged; Speakers.Add(item); }
    /// <summary>Hook up voice line-level draft notifications. </summary>
    private void AddProfileItem(QuestVoiceManagementProfile item) { item.PropertyChanged += OnProfileChanged; Profiles.Add(item); }
    /// <summary>Character changes remain in draft and refresh search and selection lists. </summary>
    private void OnSpeakerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_loading) MarkDraftChanged();
        OnPropertyChanged(nameof(TravelerVoiceId));
    }
    /// <summary>Provider changes refresh the independent preset, and other fields also remain unsaved prompts. </summary>
    private void OnProfileChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_loading) MarkDraftChanged();
        NotifyVoiceChoices();
    }
    /// <summary>Notify the calculation list to avoid creating a second set of characters that will lose edits. </summary>
    private void NotifyLists() { NotifyVoiceChoices(); OnPropertyChanged(nameof(FilteredSpeakers)); }
    /// <summary>New lines use short identities that do not conflict. </summary>
    private static string UniqueId(string prefix, IEnumerable<string> existing)
    {
        var ids = existing.ToHashSet(StringComparer.OrdinalIgnoreCase); var index = 1;
        while (ids.Contains(prefix + index)) index++;
        return prefix + index;
    }
    /// <summary>The collection uses one item per line, retaining the internal punctuation of the name. </summary>
    private static string[] Lines(string value) => value.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    /// <summary> Optional reference normalizes whitespace to null. </summary>
    private static string? Optional(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    /// <summary>Reference comparisons use the same case-insensitivity and marginal whitespace rules as directory verification. </summary>
    private static bool Same(string? left, string? right) => string.Equals(left?.Trim(), right?.Trim(), StringComparison.OrdinalIgnoreCase);
}
