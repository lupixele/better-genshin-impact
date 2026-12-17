using System;
using System.Collections.Generic;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.AutoPick;
using BetterGenshinImpact.GameTask.AutoSkip.Assets;
using BetterGenshinImpact.GameTask.AutoSkip.Audio;
using BetterGenshinImpact.GameTask.AutoSkip.Model;
using BetterGenshinImpact.GameTask.AutoSkip;
using BetterGenshinImpact.Service.Interface;
using BetterGenshinImpact.View.Pages;
using BetterGenshinImpact.View.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using BetterGenshinImpact.ViewModel.Message;
using System.Linq;
using System.Windows;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.SkillCd;
using Microsoft.Extensions.Logging;
using Wpf.Ui;

namespace BetterGenshinImpact.ViewModel.Pages;

public partial class TriggerSettingsPageViewModel : ViewModel
{
    [ObservableProperty] private string[] _clickChatOptionNames = ["Prioritize the first option", "Randomly select options", "Prioritize the last option", "Don't select option"];

    [ObservableProperty] private string[] _selectChatOptionTypeNames = [SelectChatOptionTypes.UseMouse, SelectChatOptionTypes.UseInteractionKey];

    [ObservableProperty] private string[] _pickOcrEngineNames = [PickOcrEngineEnum.Paddle.ToString(), PickOcrEngineEnum.Yap.ToString()];

    [ObservableProperty] private bool _isBlacklistAutoPickMode;

    [ObservableProperty] private bool _isWhitelistAutoPickMode;

    [ObservableProperty] private List<string> _pickButtonNames;

    [ObservableProperty] private Dictionary<string, string> _pictureInPictureSourceTypeDict =
        new()
        {
            { nameof(PictureSourceType.CaptureLoop), "60 frames mode" },
            { nameof(PictureSourceType.TriggerDispatcher), "Picture courtesy of screenshot maker" }
        };
    
    [ObservableProperty] private string[] _synopsisPerformanceModels = ["Low", "middle", "Height"];
    
    [ObservableProperty] private Dictionary<string, string> _synopsisStyleDict =
        new()
        {
            { nameof(SynopsisStyleType.Serious), "serious style" },
            { nameof(SynopsisStyleType.Funny), "funny style" }
        };

    public AllConfig Config { get; set; }

    public DialogueOptionVoiceDiagnosticState VoiceDiagnosticState { get; }

    private readonly INavigationService _navigationService;

    [ObservableProperty] private List<string> _hangoutCharacters;

    [ObservableProperty] private List<string> _hangoutEndings = [];

    [ObservableProperty] private string? _hangoutCharacter;

    /// <summary>Model of automatic dubbing card: switch, running status and setting entrance. </summary>
    public QuestVoiceCardViewModel QuestVoice { get; }

    public TriggerSettingsPageViewModel(
        IConfigService configService,
        INavigationService navigationService,
        DialogueOptionVoiceDiagnosticState voiceDiagnosticState,
        QuestVoiceCardViewModel questVoice)
    {
        Config = configService.Get();
        QuestVoice = questVoice;
        VoiceDiagnosticState = voiceDiagnosticState;
        _navigationService = navigationService;
        _hangoutCharacters = HangoutConfig.Instance.HangoutCharacters;
        _hangoutCharacter = Config.AutoSkipConfig.AutoHangoutCharacterChoose;
        UpdateHangoutEndings();
        UpdateAutoPickModeVisibility();

        _pickButtonNames = new List<string> { "F", "E", "G" };
        if (!string.IsNullOrEmpty(Config.AutoPickConfig.PickKey)
            && Config.AutoPickConfig.PickKey.Length == 1
            && char.IsUpper(Config.AutoPickConfig.PickKey[0])
            && !_pickButtonNames.Contains(Config.AutoPickConfig.PickKey))
        {
            _pickButtonNames.Add(Config.AutoPickConfig.PickKey);
        }
    }

    partial void OnHangoutCharacterChanged(string? value)
    {
        Config.AutoSkipConfig.AutoHangoutCharacterChoose = value ?? string.Empty;
        UpdateHangoutEndings();
    }

    private void UpdateHangoutEndings()
    {
        var character = Config.AutoSkipConfig.AutoHangoutCharacterChoose;
        HangoutEndings = !string.IsNullOrEmpty(character)
                         && HangoutConfig.Instance.HangoutEndings.TryGetValue(character, out var endings)
            ? endings
            : [];

        if (!HangoutEndings.Contains(Config.AutoSkipConfig.AutoHangoutEndChoose))
        {
            Config.AutoSkipConfig.AutoHangoutEndChoose = HangoutEndings.Count > 0 ? HangoutEndings[0] : string.Empty;
        }
    }

    [RelayCommand]
    private void OnOpenBlacklistModeConfig()
    {
        var window = new AutoPickBlacklistConfigWindow(Config.AutoPickConfig)
        {
            Owner = Application.Current.MainWindow
        };
        window.ShowDialog();
    }

    [RelayCommand]
    private void OnOpenWhitelistModeConfig()
    {
        var window = new AutoPickWhitelistConfigWindow(Config.AutoPickConfig)
        {
            Owner = Application.Current.MainWindow
        };
        window.ShowDialog();
    }

    [RelayCommand]
    private void OnAutoPickModeChanged(AutoPickMode mode)
    {
        // Picking mode is part of the list cache key. Automatically reread the list in the new mode the next time you pick it up.
        Config.AutoPickConfig.Mode = mode;
        UpdateAutoPickModeVisibility();
    }

    private void UpdateAutoPickModeVisibility()
    {
        IsBlacklistAutoPickMode = Config.AutoPickConfig.Mode == AutoPickMode.Blacklist;
        IsWhitelistAutoPickMode = Config.AutoPickConfig.Mode == AutoPickMode.Whitelist;
    }

    // [RelayCommand]
    // private void OnOpenReExploreCharacterBox(object sender)
    // {
    //     var str = PromptDialog.Prompt("Please use the character names displayed in the dispatch interface, separated by English commas, with decreasing priority from left to right. \nExample: Fischer, Bennett, Yelan, Shenhe, Jiuqi Ren",
    //         "Dispatch role priority configuration", Config.AutoSkipConfig.AutoReExploreCharacter);
    //     Config.AutoSkipConfig.AutoReExploreCharacter = str.Replace("，", ",").Replace(" ", "");
    // }

    [RelayCommand]
    private void OnRemoveSkillCdRule(SkillCdRule rule)
    {
        if (TemporarySkillCdCollection != null && rule != null)
        {
            TemporarySkillCdCollection.Remove(rule);
        }
    }

    [ObservableProperty]
    private System.Collections.ObjectModel.ObservableCollection<SkillCdRule> _temporarySkillCdCollection;

    [RelayCommand]
    private void OnEditSkillCdConfig()
    {
        var configList = Config.SkillCdConfig.CustomCdList;
        
        var window = new SkillCdConfigWindow(configList)
        {
            Owner = Application.Current.MainWindow
        };
        
        window.Closed += (s, e) => 
        {
            // Skill CD reads CustomCdList in real time every time without refreshing the trigger.
            Config.SkillCdConfig.CustomCdList = window.GetValidRules();
        };

        window.ShowDialog();
    }

    /// <summary>
    /// Enter the mask editing mode and drag the sample timer on the game screen to adjust the position of the skill cooling prompt.
    /// </summary>
    [RelayCommand]
    private void OnEnterSkillCdLayoutEdit()
    {
        Config.MaskWindowConfig.OverlayLayoutEditEnabled = true;
    }

    /// <summary>
    /// Skill cooldown timer position restored to default
    /// </summary>
    [RelayCommand]
    private void OnResetSkillCdLayout()
    {
        Config.SkillCdConfig.ResetLayout();
    }

    [RelayCommand]
    private void ToggleVoiceDiagnosticRecording()
    {
        VoiceDiagnosticState.ToggleRecording();
    }

    [RelayCommand]
    public void OnGoToHotKeyPage()
    {
        _navigationService.Navigate(typeof(HotKeyPage));
    }

    /// <summary>
    /// Jump to the settings page and expand the synopsis style located in the mask settings.
    /// </summary>
    [RelayCommand]
    private void OnGoToSynopsisOverlaySettings()
    {
        _navigationService.Navigate(typeof(CommonSettingsPage));
        WeakReferenceMessenger.Default.Send(new OverlaySettingsFocusMessage(OverlayStyleSettingGroupKind.Synopsis));
    }
}
