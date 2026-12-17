using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Routing;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Routing;
using BetterGenshinImpact.GameTask.QuestVoice.Features.Tts;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterGenshinImpact.ViewModel.Pages;

/// <summary>Travelers, NPCs, narrators and known characters share a unique voice directory and do not copy model resources. </summary>
public partial class QuestVoiceManagementViewModel
{
    /// <summary>Register the engine sound as a shareable and stable Profile to avoid repeatedly entering tokens in the three rules. </summary>
    public async Task RegisterProviderVoiceAsync(string providerId, string instanceId, string voiceId, string displayName)
    {
        await EnsureLoadedAsync();
        RequireEditable();
            if (string.IsNullOrWhiteSpace(voiceId) || string.IsNullOrWhiteSpace(displayName)) throw new InvalidOperationException("Please fill in the voice and display name first.");
            var existing = Profiles.FirstOrDefault(x => x.ProviderId == providerId && x.InstanceId == instanceId && x.ProviderVoiceId == voiceId);
            if (existing is not null) { EditStatus = "This sound is already a vocal line:" + existing.Name; return; }
            var id = UniqueId("voice", Profiles.SelectMany(x => new[] { x.Id, x.OriginalId }));
            var item = new QuestVoiceManagementProfile(new(id, displayName.Trim(), "", "", "", "", ProviderId: providerId,
                InstanceId: Optional(instanceId), ProviderVoiceId: voiceId.Trim()));
            AddProfileItem(item); MarkDraftChanged(); NotifyLists();
            EditStatus = "It has been added as a voice and can be selected on the 'Character' page.";
    }
    /// <summary>Remote resources only accept server paths, and the browsing portal is only available to this machine. </summary>
    public bool CanBrowseSelectedProfileAssets => SelectedProfile is { } item && item.InstanceId != "remote"
        && !(item.InstanceId == "" && _factory.RoutingServerSidePaths);
    /// <summary>Static resource diagnosis does not send network requests; it does not pretend that the service is available through untested connections. </summary>
    public string SelectedProfileDiagnostic => SelectedProfile is { } item
        ? (VoiceChoices.FirstOrDefault(x => x.Id == item.OriginalId)?.DisplayName ?? item.Name) + "· Please confirm service availability through connection test or audition"
        : "Please select or create a new voice; unfinished assets remain in drafts.";
    /// <summary>The GPT page only displays GPT resources, other engines provide sounds through their settings pages. </summary>
    public IEnumerable<QuestVoiceManagementProfile> GptProfiles => Profiles.Where(x => x.ProviderId == "gpt-sovits");
    /// <summary>The empty sound line library only displays a compact selection box, and the resource editor is displayed only after selecting or creating a new one. </summary>
    public bool HasSelectedGptProfile => SelectedGptProfile is not null;
    /// <summary>The temporary empty selection when refreshing the list does not clear the GPT draft being edited. </summary>
    public QuestVoiceManagementProfile? SelectedGptProfile
    {
        get => SelectedProfile?.ProviderId == "gpt-sovits" ? SelectedProfile : null;
        set { if (value?.ProviderId == "gpt-sovits") SelectedProfile = value; }
    }
    /// <summary>Unified optional directory, including inherited default and invalid references, and does not write back empty selections as the first item. </summary>
    public IEnumerable<QuestVoiceVoiceChoice> VoiceChoices
    {
        get
        {
            var choices = new List<QuestVoiceVoiceChoice> { new("", "Not specified separately (default rules used)") };
            foreach (var item in Profiles)
            {
                var info = TtsProviderRegistry.Providers.FirstOrDefault(x => x.Id == item.ProviderId);
                var diagnostic = info is null ? "· Engine unavailable" : "";
                if (item.UsesGptAssets && item.InstanceId != "remote" && !(item.InstanceId == "" && _factory.RoutingServerSidePaths))
                {
                    try
                    {
                        var voice = BuildProfile(item);
                        if (RoutingVoiceAssets.HasMissingLocalFiles(voice)) diagnostic = "· Lack of resources";
                    }
                    catch { diagnostic = "· Path to be corrected"; }
                }
                choices.Add(new(item.OriginalId, $"{item.Name} · {info?.DisplayName ?? item.ProviderId}{diagnostic}"));
            }
            foreach (var id in Speakers.Select(x => x.VoiceId).Concat(new[] { FallbackVoiceId, NarratorVoiceId }).Where(x => !string.IsNullOrEmpty(x)).Distinct())
                if (!choices.Any(x => Same(x.Id, id))) choices.Add(new(id, $"Missing vocals: {id} (binding retained)"));
            return choices;
        }
    }
    /// <summary> Just edit the nickname and keep the existing protagonist’s identity internally. </summary>
    public string TravelerVoiceId
    {
        get => Speakers.FirstOrDefault(x => Same(x.OriginalId, TravelerId) || Same(x.Id, TravelerId))?.VoiceId ?? "";
        set
        {
            if (!CanEditDraft || value is null) return;
            var traveler = Speakers.FirstOrDefault(x => Same(x.OriginalId, TravelerId) || Same(x.Id, TravelerId));
            if (traveler is null)
            {
                var id = UniqueId("traveler", Speakers.Select(x => x.Id));
                traveler = new(new(id, new[] { "traveler" }, Array.Empty<string>(), Array.Empty<string>(), null));
                AddSpeakerItem(traveler);
                TravelerId = id;
            }
            traveler.VoiceId = value;
            OnPropertyChanged();
        }
    }
    /// <summary>Notify uniformly when the combination list is rebuilt; do not expose the internal ID as the main label to the user. </summary>
    private void NotifyVoiceChoices()
    {
        OnPropertyChanged(nameof(VoiceChoices));
        OnPropertyChanged(nameof(TravelerVoiceId));
        OnPropertyChanged(nameof(GptProfiles));
        OnPropertyChanged(nameof(CanBrowseSelectedProfileAssets));
        OnPropertyChanged(nameof(SelectedProfileDiagnostic));
        OnPropertyChanged(nameof(SelectedFallbackVoiceId));
        OnPropertyChanged(nameof(SelectedNarratorVoiceId));
        OnPropertyChanged(nameof(SelectedSpeakerVoiceId));
    }
    /// <summary>The GPT library adds freely named independent resources that do not rely on the default engine. </summary>
    [RelayCommand(CanExecute = nameof(CanEditDraft))]
    private void AddGptProfile() => Edit(() =>
    {
        var id = UniqueId("gpt.voice", Profiles.SelectMany(x => new[] { x.Id, x.OriginalId }));
        var item = new QuestVoiceManagementProfile(new(id, "new voice", "", "", "", "", ProviderId: "gpt-sovits",
            InstanceId: _owner.Config.UseRemoteService ? "remote" : "local"));
        AddProfileItem(item); SelectedProfile = item; MarkDraftChanged(); NotifyLists();
    });
    /// <summary>File selection is for local resources only; remote paths must not be automatically uploaded or verified locally. </summary>
    [RelayCommand]
    private void BrowseProfileAsset(string kind)
    {
        Edit(() =>
        {
            if (SelectedProfile is not { } item) return;
            if (item.InstanceId == "remote" || item.InstanceId == "" && _factory.RoutingServerSidePaths)
                throw new InvalidOperationException("For remote instances, please fill in the existing path of the server.");
            var (title, filter, current) = kind switch
            {
                "gpt" => ("Select GPT weights file", "GPT weight (*.ckpt)|*.ckpt", item.GptWeightsPath),
                "sovits" => ("Select SoVITS weights file", "SoVITS weight (*.pth)|*.pth", item.SovitsWeightsPath),
                _ => ("Select reference audio", "Reference audio (*.wav;*.mp3;*.flac;*.ogg)|*.wav;*.mp3;*.flac;*.ogg", item.ReferenceAudioPath)
            };
            // Shares the same file selection logic as other browse buttons in the settings window; resources retain full paths.
            if (QuestVoiceSettingsViewModel.PickFile(title, filter, current, useRelativeIfUnderStartup: false) is not { } selected) return;
            if (kind == "gpt") item.GptWeightsPath = selected;
            else if (kind == "sovits") item.SovitsWeightsPath = selected;
            else item.ReferenceAudioPath = selected;
        });
    }
}
