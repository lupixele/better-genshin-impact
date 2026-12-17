using System;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Model;
using BetterGenshinImpact.GameTask.Common.Job;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.Core.Config;


[Serializable]
public partial class OtherConfig : ObservableObject
{
    //Scheduler tasks and some independent tasks lose focus and automatically activate the game window
    [ObservableProperty]
    private bool _restoreFocusOnLostEnabled = false;

    /// <summary>
    /// Whether to temporarily turn on Windows Do Not Disturb while the independent task is running, and restore the original notification settings after the task is completed.
    /// </summary>
    [ObservableProperty]
    private bool _suppressWindowsNotificationsDuringSoloTask;
    //Automatically receive dispatch mission cities
    [ObservableProperty]
    private string _autoFetchDispatchAdventurersGuildCountry = "none";
    //Server time zone offset
    [ObservableProperty]
    private TimeSpan _serverTimeZoneOffset = TimeSpan.FromHours(8);
    //Item icon recognition model
    [ObservableProperty]
    private ItemIconRecognitionMode _itemIconRecognitionMode = ItemIconRecognitionMode.Item;
    [ObservableProperty]
    private Miyoushe _miyousheConfig = new();
    // The OCR model is changed to pluggable capability, and selections are saved in PluginConfig.Selections; the old ocrConfig field is no longer read, and all users use PP-OCRv6
    

    public partial class Miyoushe : ObservableObject
    {

        //cookie
        [ObservableProperty]
        private string _cookie = "";
        
        //Synchronize cookies with the scheduler log
        [ObservableProperty]
        private bool _logSyncCookie = true;
        
    }

    //public partial class OtherConfig : ObservableObject
    
    /// <summary>
    /// Game language name
    /// </summary>
    [ObservableProperty]
    private string _gameCultureInfoName = "zh-Hans";

    /// <summary>
    /// BGI interface language name
    /// </summary>
    [ObservableProperty]
    private string _uiCultureInfoName = "en";

}
