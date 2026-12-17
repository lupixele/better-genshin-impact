using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Routing;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Routing;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel.Pages;

/// <summary> Anti-bounce and serial persistence of route drafts; does not replace objects being edited or run snapshots. </summary>
public partial class QuestVoiceManagementViewModel
{
    /// <summary>Saves and explicit file operations in the same editor are performed serially. </summary>
    private readonly SemaphoreSlim _saveGate = new(1, 1);
    /// <summary>UI thread anti-shake, no longer writes to disk synchronously on key events. </summary>
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(750) };
    /// <summary>Increments with each edit, new input during save cannot be cleared. </summary>
    private long _draftRevision;
    /// <summary>Saved resources are used to verify the existence of newly added or changed local resources only. </summary>
    private Dictionary<string, RoutingVoice> _savedProfiles = new();
    /// <summary>Asynchronously saving state is independent of editing availability and still allows continued input while saving. </summary>
    [ObservableProperty] private string _saveStatus = "Not loaded yet";
    /// <summary>Do not load the settings page until you enter it for the first time to avoid automatically generating a directory when running the page. </summary>
    public async Task EnsureLoadedAsync()
    {
        if (IsLoaded || IsWorking) return;
        if (!_store.Exists(_factory.RoutingCatalogPath))
        {
            try { await _factory.EnsureResourcesAsync(default); }
            catch (Exception exception) { Report(exception); SaveStatus = "Loading failed, configuration retained"; return; }
        }
        await LoadCommand.ExecuteAsync(null);
        SaveStatus = IsLoaded ? "Loaded, valid modifications automatically saved" : "Loading failed, please check the directory";
    }

    /// <summary>Only registers drafts and does not access mutable WPF collections through background threads. </summary>
    private void InitializeAutoSave()
    {
        _saveTimer.Tick += async (_, _) => { _saveTimer.Stop(); await FlushAutoSaveAsync(); };
        _owner.Config.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(QuestVoiceConfig.RoutingCatalogPath)) return;
            _saveTimer.Stop();
            if (IsLoaded) SaveStatus = "Configuration path has changed, old draft remains; please export or reload";
        };
    }

    /// <summary>Reschedule save every time a valid edit is made, without relying on HasChanges notification of the first change. </summary>
    private void MarkDraftChanged()
    {
        if (_loading) return;
        HasChanges = true;
        _draftRevision++;
        SaveStatus = "Waiting for valid configuration to be entered";
        _saveTimer.Stop();
        _saveTimer.Start();
        NotifyVoiceChoices();
    }

    /// <summary>It can be drained immediately before exiting and starting; if it fails, the draft will be retained and false will be returned, so that the guard can be closed to prevent data loss. </summary>
    public async Task<bool> FlushAutoSaveAsync()
    {
        _saveTimer.Stop();
        await _saveGate.WaitAsync();
        try
        {
            if (!HasChanges) return true;
            if (!IsLoaded || _loadedPath is null) return false;
            if (!string.Equals(Path.GetFullPath(_loadedPath), Path.GetFullPath(_factory.RoutingCatalogPath), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The routing path has changed, please export the old draft or reload; the new destination will not be written.");
            var revision = _draftRevision;
            var catalog = BuildCatalog();
            _store.Validate(catalog);
            // Existing voices that would otherwise be unavailable can still be retained; only newly imported native error paths are prevented from overwriting valid configurations.
            foreach (var item in Profiles)
            {
                var voice = BuildProfile(item);
                var old = _savedProfiles.GetValueOrDefault(item.OriginalId);
                if (old is not null && old.GptWeightsPath == item.GptWeightsPath && old.SovitsWeightsPath == item.SovitsWeightsPath
                    && old.ReferenceAudioPath == item.ReferenceAudioPath && old.InstanceId == voice.InstanceId && old.ProviderId == voice.ProviderId) continue;
                if (voice.ProviderId != "gpt-sovits") continue;
                var reason = await RoutingVoiceAssets.UnavailableAsync(voice, default, _factory.RoutingServerSidePaths);
                if (reason is not null) throw new InvalidOperationException(reason);
            }
            // It is still possible to enter during resource verification; old snapshots are discarded and the latest values ​​are saved for the next stabilization.
            if (revision != _draftRevision) { _saveTimer.Start(); return false; }
            SaveStatus = "Saving";
            // Both status notification and resource verification may allow users to switch paths; check again before submission to avoid writing old drafts to the wrong destination.
            if (!string.Equals(Path.GetFullPath(_loadedPath), Path.GetFullPath(_factory.RoutingCatalogPath), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The routing path has changed, please export the old draft or reload.");
            var saved = await _store.SaveAsync(_loadedPath, catalog, _expectedSha256, serverSidePaths: _factory.RoutingServerSidePaths);
            _expectedSha256 = saved.CatalogSha256;
            if (revision == _draftRevision)
            {
                HasChanges = false;
                _savedProfiles = Profiles.ToDictionary(x => x.OriginalId, x => x.Build());
                SaveStatus = "Saved · Valid after closing the setting window";
                EditStatus = "Valid configurations are automatically saved and old file backups are retained.";
                _owner.CommandError = "";
            }
            else { SaveStatus = "Wait for newer input to be saved"; _saveTimer.Start(); }
            return !HasChanges;
        }
        catch (Exception exception)
        {
            SaveStatus = exception.Message.Contains("Other operational modifications", StringComparison.Ordinal) ? "File conflict: Please export draft or reload"
                : exception is IOException or UnauthorizedAccessException || exception.Message.Contains("Save failed", StringComparison.Ordinal)
                    ? "Save failed: Draft retained" : "Waiting for valid configuration to be entered";
            Report(exception);
            return false;
        }
        finally { _saveGate.Release(); }
    }
}
