using System;
using System.Linq;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Routing;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel.Pages;

/// <summary>Each character retains the input draft independently, and the edits will not be lost when switching the selected items in the list. </summary>
public partial class QuestVoiceManagementSpeaker : ObservableObject
{
    /// <summary>Identity on load, used to explicitly migrate references on save. </summary>
    public string OriginalId { get; }
    /// <summary>Character identity. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayName))]
    private string _id;
    /// <summary>The official name of the character, one item per line. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayName))]
    private string _names;
    /// <summary>Name used for list display: the first official name, if not, the role ID will be displayed. </summary>
    public string DisplayName => Names.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? Id;
    /// <summary>Character alias, one item per line. </summary>
    [ObservableProperty] private string _aliases;
    /// <summary>OCR Error-prone names, one item per line. </summary>
    [ObservableProperty] private string _corrections;
    /// <summary>Voice reference, an empty value means there is no character-specific voice. </summary>
    [ObservableProperty] private string _voiceId;

    /// <summary>Create independent drafts from immutable directories. </summary>
    public QuestVoiceManagementSpeaker(SpeakerDefinition speaker)
    {
        OriginalId = _id = speaker.Id;
        _names = string.Join("\n", speaker.Names);
        _aliases = string.Join("\n", speaker.Aliases);
        _corrections = string.Join("\n", speaker.Corrections);
        _voiceId = speaker.VoiceId ?? "";
    }
}
