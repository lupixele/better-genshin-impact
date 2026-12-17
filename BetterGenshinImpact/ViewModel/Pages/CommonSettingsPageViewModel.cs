using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using Windows.System;
using BetterGenshinImpact.Infrastructure.Storage;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Plugins.Pluggables;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.Core.Recognition.OCR.Paddle;
using BetterGenshinImpact.Core.Script;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.AutoSkip;
using BetterGenshinImpact.GameTask.AutoTrackPath;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.I18n;
using BetterGenshinImpact.GameTask.LogParse;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Helpers.Http;
using BetterGenshinImpact.Model;
using BetterGenshinImpact.Platform.Wine;
using BetterGenshinImpact.Service;
using BetterGenshinImpact.Service.ExternalAccess;
using BetterGenshinImpact.Service.I18n;
using BetterGenshinImpact.Service.Interface;
using BetterGenshinImpact.Service.Notification;
using BetterGenshinImpact.View;
using BetterGenshinImpact.View.Controls.Webview;
using BetterGenshinImpact.View.Converters;
using BetterGenshinImpact.View.Pages;
using BetterGenshinImpact.View.Windows;
using BetterGenshinImpact.ViewModel.Message;
using BetterGenshinImpact.ViewModel.Pages.Plugins;
using BetterGenshinImpact.ViewModel.Pages.View;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using CommunityToolkit.Mvvm.Messaging.Messages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;
using Wpf.Ui;

namespace BetterGenshinImpact.ViewModel.Pages;

public partial class CommonSettingsPageViewModel : ViewModel
{
    private readonly IConfigService _configService;
    private readonly INavigationService _navigationService;

    private readonly NotificationService _notificationService;
    private readonly CustomHtmlMaskService _customHtmlMaskService;
    private readonly RecognitionTemplateEditorService _recognitionTemplateEditorService;
    private readonly I18nService _i18nService;

    /// <summary>
    /// Game text service that provides optional game languages ​​(built-in languages ​​and languages ​​provided by enabled plugins).
    /// </summary>
    private readonly GameTextService _gameTextService;

    /// <summary>
    /// External access token generation and verification service.
    /// </summary>
    private readonly ExternalAccessTokenService _externalAccessTokenService;

    /// <summary>
    /// Storage area statistics, used to set the storage space summary of the page.
    /// </summary>
    private readonly IStorageService _storageService;

    /// <summary>
    /// Create storage space windows on demand.
    /// </summary>
    private readonly Func<StorageManagementWindow> _storageManagementWindowFactory;

    /// <summary>
    /// Groups that count toward the summary: Program-managed cache, downloads, web data, and temporary files.
    /// </summary>
    private static readonly StorageGroup[] StorageSummaryGroups =
        [StorageGroup.Cache, StorageGroup.Download, StorageGroup.WebData, StorageGroup.Temp];

    /// <summary>
    /// Summary time of last statistics. Statistics will not be repeated when entering the page repeatedly within a short period of time.
    /// </summary>
    private DateTime _storageSummaryUpdatedAt = DateTime.MinValue;

    /// <summary>
    /// Whether statistics summary is being processed.
    /// </summary>
    private bool _isStorageSummaryRefreshing;

    /// <summary>
    /// The status of the Network & Proxies card.
    /// </summary>
    public NetworkSettingsViewModel NetworkSettings { get; }

    /// <summary>
    /// Description text for the "Storage Space" card on the settings page.
    /// </summary>
    [ObservableProperty]
    private string _storageSummaryText = "Calculating occupancy...";

    private readonly TpConfig _tpConfig;

    private string _selectedArea = string.Empty;


    private string _selectedCountry = string.Empty;
    [ObservableProperty] private List<string> _adventurersGuildCountry = ["none", "Fontaine", "rice wife", "Liyue", "Mond"];
    
    [ObservableProperty] private List<Tuple<TimeSpan, string>> _serverTimeZones =
    [
        Tuple.Create(TimeSpan.FromHours(8), "Others UTC+08"),
        Tuple.Create(TimeSpan.FromHours(1), "European server UTC+01"),
        Tuple.Create(TimeSpan.FromHours(-5), "US server UTC-05")
    ];

    public IReadOnlyDictionary<ItemIconRecognitionMode, string> ItemIconRecognitionModes { get; } =
        new Dictionary<ItemIconRecognitionMode, string>
        {
            [ItemIconRecognitionMode.Item] = "ItemV2",
            [ItemIconRecognitionMode.GridIcon] = "GridIcon"
        };

    public CommonSettingsPageViewModel(IConfigService configService, INavigationService navigationService,
        NotificationService notificationService, CustomHtmlMaskService customHtmlMaskService,
        RecognitionTemplateEditorService recognitionTemplateEditorService, I18nService i18nService,
        ExternalAccessState externalAccessState, ExternalAccessTokenService externalAccessTokenService,
        IStorageService storageService, Func<StorageManagementWindow> storageManagementWindowFactory,
        NetworkSettingsViewModel networkSettings, PluggableRegistry pluggables, GameTextService gameTextService)
    {
        NetworkSettings = networkSettings;
        // The OCR model is pluggable: the options are the built-in PP-OCRv6 and the enabled OCR plug-in, synchronized with the "Feature Selection" of the plug-in page
        OcrModel = new PluggableItemViewModel(pluggables, pluggables.GetDescriptor<IOcrService>());
        _storageService = storageService;
        _storageManagementWindowFactory = storageManagementWindowFactory;
        Config = configService.Get();
        _configService = configService;
        _tpConfig = Config.TpConfig;
        Config.MaskWindowConfig.EnsureOverlayMetricItems();
        _navigationService = navigationService;
        _notificationService = notificationService;
        _customHtmlMaskService = customHtmlMaskService;
        _recognitionTemplateEditorService = recognitionTemplateEditorService;
        _i18nService = i18nService;
        _gameTextService = gameTextService;
        ExternalAccessState = externalAccessState;
        _externalAccessTokenService = externalAccessTokenService;
        Config.ExternalAccessConfig.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ExternalAccessConfig.AccessToken))
            {
                OnPropertyChanged(nameof(MaskedExternalAccessToken));
            }
        };
        // Settings pages require bindable objects to avoid exposing Dictionary<string, bool> directly to XAML and losing fixed enumeration order.
        OverlayMetricItems = new ObservableCollection<OverlayMetricSettingItem>(
            OverlayMetricItemDefaults.AllItems.Select(item => new OverlayMetricSettingItem(Config.MaskWindowConfig, item, OnRefreshMaskSettings)));
        OverlayStyleSettingGroups = OverlayStyleSettingGroup.Create(Config.MaskWindowConfig, Config.AutoSkipConfig, OnOverlayStyleChanged);
        WeakReferenceMessenger.Default.Register<OverlaySettingsFocusMessage>(this, (_, message) => FocusOverlayStyleGroup(message.Kind));
        InitializeCountries();
        InitializeMiyousheCookie();
        // The interface language and game language list change with the activation and deactivation of plug-ins.
        RebuildUiLanguageOptions();
        _i18nService.LanguagesChanged += (_, _) => RebuildUiLanguageOptions();
        RebuildGameLanguageOptions();
        _gameTextService.LanguagesChanged += (_, _) => RebuildGameLanguageOptions();
    }

    public AllConfig Config { get; set; }

    /// <summary>
    /// Model selection in OCR Configuration. The selection is saved in the plug-in configuration, and the same selection is displayed in the "Feature Selection" of the plug-in page.
    /// </summary>
    public PluggableItemViewModel OcrModel { get; }
    public ObservableCollection<OverlayMetricSettingItem> OverlayMetricItems { get; }
    public ObservableCollection<OverlayStyleSettingGroup> OverlayStyleSettingGroups { get; }

    /// <summary>
    /// "Enable mask window" sets whether the card is expanded so that it can be expanded when other pages jump to position.
    /// </summary>
    [ObservableProperty]
    private bool _isMaskSettingsExpanded;
    public ObservableCollection<string> CountryList { get; } = new();
    public ObservableCollection<string> Areas { get; } = new();

    /// <summary>
    /// The read-only running state of the external access service.
    /// </summary>
    public ExternalAccessState ExternalAccessState { get; }

    /// <summary>
    /// The desensitized access token displayed on the settings page.
    /// </summary>
    public string MaskedExternalAccessToken
    {
        get
        {
            var token = Config.ExternalAccessConfig.AccessToken;
            if (string.IsNullOrEmpty(token))
            {
                return "Not yet generated";
            }

            return token.Length <= 8
                ? "********"
                : $"{token[..4]}…{token[^4..]}";
        }
    }

    public ObservableCollection<string> MapPathingTypes { get; } = ["SIFT", "TemplateMatch"];

    /// <summary>
    /// Optional options for Genshin Impact game language, regardless of interface language: built-in game language and game language provided by enabled plug-ins (such as Italian plug-in lang_it);
    /// When the saved language is unavailable, there will be an additional "(unavailable)" at the end. Only lists languages ​​in which the game text is available, see <see cref="GameTextService.Languages"/>.
    /// </summary>
    public ObservableCollection<GameLanguageOption> GameLanguageOptions { get; } = [];

    /// <summary>
    /// The currently selected game language. The configuration is saved when the user selects it and will take effect the next time the task is started.
    /// </summary>
    [ObservableProperty] private GameLanguageOption? _selectedGameLanguage;

    /// <summary>
    /// The game language list is being rebuilt, and the selected changes during this period do not write the configuration.
    /// </summary>
    private bool _rebuildingGameLanguages;

    /// <summary>
    /// Options for interface languages: built-in languages ​​and languages ​​provided by enabled plug-ins; when the saved language is unavailable, there will be an additional "(unavailable)" at the end.
    /// </summary>
    public ObservableCollection<UiLanguageOption> UiLanguageOptions { get; } = [];

    /// <summary>
    /// The currently selected interface language. Save configuration and switch languages ​​when user chooses.
    /// </summary>
    [ObservableProperty] private UiLanguageOption? _selectedUiLanguage;

    /// <summary>
    /// The interface language list is being rebuilt, and the configuration will not be written during the selected changes.
    /// </summary>
    private bool _rebuildingUiLanguages;

    public string SelectedCountry
    {
        get => _selectedCountry;
        set
        {
            if (SetProperty(ref _selectedCountry, value))
            {
                UpdateAreas(value);
                SelectedArea = Areas.FirstOrDefault() ?? string.Empty;
            }
        }
    }

    public string SelectedArea
    {
        get => _selectedArea;
        set
        {
            if (SetProperty(ref _selectedArea, value))
            {
                UpdateRevivePoint(SelectedCountry, SelectedArea);
            }
        }
    }

    [RelayCommand]
    public void OnQuestionButtonOnClick()
    {
        //            Owner = this,
        WebpageWindow cookieWin = new()
        {
            Title = "Log Analysis",
            Width = 800,
            Height = 600,

            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        cookieWin.NavigateToHtml(TravelsDiaryDetailManager.generHtmlMessage());
        cookieWin.Show();
    }

    /// <summary>
    /// Copy the full external access token to the system clipboard.
    /// </summary>
    [RelayCommand]
    private void CopyExternalAccessToken()
    {
        var token = Config.ExternalAccessConfig.AccessToken;
        if (string.IsNullOrEmpty(token))
        {
            ThemedMessageBox.Warning("Access token has not been generated yet. Please enable HTTP API or MCP before restarting, or click 'Regenerate'.");
            return;
        }

        Clipboard.SetDataObject(token);
        ThemedMessageBox.Information("Access token copied to clipboard.");
    }

    /// <summary>
    /// Regenerate the access token and immediately make the HTTP API and MCP use the new token.
    /// </summary>
    [RelayCommand]
    private void RegenerateExternalAccessToken()
    {
        _externalAccessTokenService.RegenerateToken();
        OnPropertyChanged(nameof(MaskedExternalAccessToken));
        ThemedMessageBox.Information("The access token has been regenerated and the old token is invalidated immediately.");
    }

    private void InitializeMiyousheCookie()
    {
        OtherConfig.Miyoushe mcfg = Config.OtherConfig.MiyousheConfig;
        if (mcfg.Cookie == string.Empty &&
            mcfg.LogSyncCookie)
        {
            var config = LogParse.LoadConfig();
            mcfg.Cookie = config.Cookie;
        }
    }

    private void InitializeCountries()
    {
        var countries = MapLazyAssets.Get().GoddessPositions.Values
            .OrderBy(g => int.TryParse(g.Id, out var id) ? id : int.MaxValue)
            .GroupBy(g => g.Country)
            .Select(grp => grp.Key);
        CountryList.Clear();
        foreach (var country in countries)
        {
            if (!string.IsNullOrEmpty(country))
            {
                CountryList.Add(country);
            }
        }

        _selectedCountry = _tpConfig.ReviveStatueOfTheSevenCountry;
        UpdateAreas(SelectedCountry);
        _selectedArea = _tpConfig.ReviveStatueOfTheSevenArea;
        UpdateRevivePoint(SelectedCountry, SelectedArea);
    }

    private void UpdateAreas(string country)
    {
        Areas.Clear();
        SelectedArea = string.Empty;
        if (string.IsNullOrEmpty(country)) return;

        var areas = MapLazyAssets.Get().GoddessPositions.Values
            .Where(g => g.Country == country)
            .OrderBy(g => int.TryParse(g.Id, out var id) ? id : int.MaxValue)
            .GroupBy(g => g.Level1Area)
            .Select(grp => grp.Key);
        foreach (var area in areas)
        {
            if (!string.IsNullOrEmpty(area))
            {
                Areas.Add(area);
            }
        }
    }

    // Update coordinates when country or region changes
    private void UpdateRevivePoint(string country, string area)
    {
        if (string.IsNullOrEmpty(country) || string.IsNullOrEmpty(area)) return;

        var goddess = MapLazyAssets.Get().GoddessPositions.Values
            .FirstOrDefault(g => g.Country == country && g.Level1Area == area);
        if (goddess == null) return;
        _tpConfig.ReviveStatueOfTheSevenCountry = country;
        _tpConfig.ReviveStatueOfTheSevenArea = area;
        _tpConfig.ReviveStatueOfTheSevenPointX = goddess.X;
        _tpConfig.ReviveStatueOfTheSevenPointY = goddess.Y;
        _tpConfig.ReviveStatueOfTheSeven = goddess;
    }

    [RelayCommand]
    public void OnRefreshMaskSettings()
    {
        WeakReferenceMessenger.Default.Send(
            new PropertyChangedMessage<object>(this, "RefreshSettings", new object(), "Recalculate control position"));
    }

    private void OnOverlayStyleChanged()
    {
        // The drawing layer style is automatically redrawn by MaskWindowViewModel after monitoring configuration changes. Here you only need to refresh the layout related settings.
        OnRefreshMaskSettings();
    }

    /// <summary>
    /// Expand the mask settings and target group and request the view to scroll to the group
    /// </summary>
    private void FocusOverlayStyleGroup(OverlayStyleSettingGroupKind kind)
    {
        var group = OverlayStyleSettingGroups.FirstOrDefault(g => g.Kind == kind);
        if (group == null)
        {
            return;
        }

        IsMaskSettingsExpanded = true;
        group.IsExpanded = true;
        group.FocusRequestId++;
    }

    /// <summary>
    /// Turn on the mask drag editing mode, which is used to adjust the position and size of plot introduction and other areas on the game screen.
    /// </summary>
    [RelayCommand]
    private void OnEnterOverlayLayoutEdit()
    {
        Config.MaskWindowConfig.OverlayLayoutEditEnabled = true;
        OnRefreshMaskSettings();
    }

    [RelayCommand]
    private void OnResetOverlayStyle()
    {
        Config.MaskWindowConfig.ResetOverlayStyle();
        foreach (var group in OverlayStyleSettingGroups)
        {
            group.RefreshFromConfig();
        }

        OnOverlayStyleChanged();
    }

    [RelayCommand]
    private void OnOpenCustomHtmlMaskEditor()
    {
        CustomHtmlMaskEditorWindow.ShowEditor(_customHtmlMaskService, Config.MaskWindowConfig);
    }

    [RelayCommand]
    private void OnOpenCustomHtmlMaskFolder()
    {
        Directory.CreateDirectory(_customHtmlMaskService.DirectoryPath);
        Process.Start("explorer.exe", _customHtmlMaskService.DirectoryPath);
    }

    [RelayCommand]
    private void OnResetMaskOverlayLayout()
    {
        var c = Config.MaskWindowConfig;
        c.StatusListLeftRatio = 20.0 / 1920;
        c.StatusListTopRatio = 807.0 / 1080;
        c.StatusListWidthRatio = 477.0 / 1920;
        c.StatusListHeightRatio = 24.0 / 1080;

        c.LogTextBoxLeftRatio = 20.0 / 1920;
        c.LogTextBoxTopRatio = 832.0 / 1080;
        c.LogTextBoxWidthRatio = 477.0 / 1920;
        c.LogTextBoxHeightRatio = 188.0 / 1080;

        c.ResetSynopsisLayout();
        Config.SkillCdConfig.ResetLayout();

        OnRefreshMaskSettings();
    }

    [RelayCommand]
    private void OnSwitchMaskEnabled()
    {
        // if (Config.MaskWindowConfig.MaskEnabled)
        // {
        //     MaskWindow.Instance().Show();
        // }
        // else
        // {
        //     MaskWindow.Instance().Hide();
        // }
    }

    [RelayCommand]
    public void OnGoToHotKeyPage()
    {
        _navigationService.Navigate(typeof(HotKeyPage));
    }

    /// <summary>
    /// Open the plug-in page and install or enable other OCR model plug-ins.
    /// </summary>
    [RelayCommand]
    private void GoToPluginsPage()
    {
        _navigationService.Navigate(typeof(PluginsPage));
    }

    [RelayCommand]
    private async Task OpenRecognitionTemplateEditorFromImageAsync()
    {
        await _recognitionTemplateEditorService.OpenFromImageAsync();
    }

    [RelayCommand]
    public void OnSwitchTakenScreenshotEnabled()
    {
    }

    [RelayCommand]
    public void OnGoToFolder()
    {
        var path = Global.Absolute(@"log\screenshot\");
        if (!Directory.Exists(path))
        {
            Directory.CreateDirectory(path);
        }

        Process.Start("explorer.exe", path);
    }

    [RelayCommand]
    public void OnGoToRewardRecognitionFolder()
    {
        var path = Global.Absolute(@"log\RewardRecognition\");
        if (!Directory.Exists(path))
        {
            Directory.CreateDirectory(path);
        }

        Process.Start("explorer.exe", path);
    }

    /// <summary>
    /// Refresh the storage summary in the background when entering the settings page
    /// </summary>
    public override void OnNavigatedTo()
    {
        _ = RefreshStorageSummaryAsync(force: false);
        // The plug-in may have just been enabled or disabled on the Plugins page, refreshing the OCR model list according to the current status of the registry
        OcrModel.Refresh();
        // Remove the previous "(unavailable)" item after switching languages
        RebuildUiLanguageOptions();
        RebuildGameLanguageOptions();
    }

    /// <summary>
    /// Open the storage space window and refresh the summary after closing
    /// </summary>
    [RelayCommand]
    private async Task OpenStorageManagement()
    {
        var window = _storageManagementWindowFactory();
        window.Owner = Application.Current.MainWindow;
        window.ShowDialog();
        await RefreshStorageSummaryAsync(force: true);
    }

    /// <summary>
    /// Statistics on the total usage of cache, downloads, web page data and temporary files; when entering the page repeatedly within one minute, the last result will be used
    /// </summary>
    private async Task RefreshStorageSummaryAsync(bool force)
    {
        if (_isStorageSummaryRefreshing || (!force && DateTime.UtcNow - _storageSummaryUpdatedAt < TimeSpan.FromMinutes(1)))
        {
            return;
        }

        _isStorageSummaryRefreshing = true;
        try
        {
            var areas = _storageService.GetAreas().Where(area => StorageSummaryGroups.Contains(area.Group)).ToList();
            var sizes = await Task.WhenAll(areas.Select(area => _storageService.MeasureAsync(area, CancellationToken.None)));
            StorageSummaryText = $"Cache, downloads, web data and temporary files occupy a total of {ByteSizeFormatter.Format(sizes.Sum())}";
            _storageSummaryUpdatedAt = DateTime.UtcNow;
        }
        catch (Exception)
        {
            StorageSummaryText = "View and clean cache, downloads, web data and temporary files";
        }
        finally
        {
            _isStorageSummaryRefreshing = false;
        }
    }

    [RelayCommand]
    public void OnGoToLogFolder()
    {
        var path = Global.Absolute(@"log");
        if (!Directory.Exists(path))
        {
            Directory.CreateDirectory(path);
        }

        Process.Start("explorer.exe", path);
    }

    [RelayCommand]
    private async Task ImportLocalScriptsRepoZip()
    {
        Directory.CreateDirectory(ScriptRepoUpdater.ReposPath);

        var dialog = new OpenFileDialog
        {
            Title = "Select script warehouse compressed package",
            Filter = "Zip Files (*.zip)|*.zip",
            Multiselect = false
        };

        if (dialog.ShowDialog() == true)
        {
            try
            {
                await ScriptRepoUpdater.Instance.ImportLocalRepoZip(dialog.FileName);
                ThemedMessageBox.Information("The script warehouse offline package was imported successfully!");
            }
            catch (Exception ex)
            {
                ThemedMessageBox.Error($"Script warehouse offline package import failed: {ex.Message}");
            }
        }
    }

    [RelayCommand]
    private void OpenAboutWindow()
    {
        var aboutWindow = new AboutWindow();
        aboutWindow.Owner = Application.Current.MainWindow;
        aboutWindow.ShowDialog();
    }

    [RelayCommand]
    private void OpenKeyBindingsWindow()
    {
        var keyBindingsWindow = KeyBindingsWindow.Instance;
        keyBindingsWindow.Owner = Application.Current.MainWindow;
        keyBindingsWindow.ShowDialog();
    }


    [RelayCommand]
    private async Task CheckUpdateAsync()
    {
        await App.GetService<IUpdateService>()!.CheckUpdateAsync(new UpdateOption
        {
            Trigger = UpdateTrigger.Manual,
            Channel = UpdateChannel.Stable
        });
    }

    [RelayCommand]
    private async Task CheckUpdateAlphaAsync()
    {
        var result = await ThemedMessageBox.ShowAsync("The beta version is very unstable! \nThe test version is very unstable! \nThe test version is very unstable! \n\nDo you want to continue checking for updates?", "warn", MessageBoxButton.YesNo, ThemedMessageBox.MessageBoxIcon.Warning);
        if (result != MessageBoxResult.Yes)
        {
            return;
        }
        
        await App.GetService<IUpdateService>()!.CheckUpdateAsync(new UpdateOption
        {
            Trigger = UpdateTrigger.Manual,
            Channel = UpdateChannel.Alpha,
        });
    }

    // [RelayCommand]
    // private async Task GotoGithubActionAsync()
    // {
    //     await Launcher.LaunchUriAsync(
    //         new Uri("https://github.com/babalae/better-genshin-impact/actions/workflows/publish.yml"));
    // }

    /// <summary>
    /// Save the configuration and switch when the user selects the interface language. Selection changes when rebuilding the list and null when clearing the list are not processed.
    /// </summary>
    partial void OnSelectedUiLanguageChanged(UiLanguageOption? value)
    {
        if (_rebuildingUiLanguages || value is null
            || string.Equals(value.Code, Config.OtherConfig.UiCultureInfoName, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        Config.OtherConfig.UiCultureInfoName = value.Code;
        _i18nService.ChangeLanguage(value.Code);
        _configService.Save();
    }

    /// <summary>
    /// Rebuild the interface language drop-down box by the current list of languages ​​for the multilingual service and re-select the saved language.
    /// Appends an item "(unavailable)" when the saved language is not available (the plugin that provides it is not installed or enabled), otherwise the drop-down box will appear blank.
    /// </summary>
    private void RebuildUiLanguageOptions()
    {
        _rebuildingUiLanguages = true;
        try
        {
            var saved = Config.OtherConfig.UiCultureInfoName;
            // Clear the selected items first: The options are records with equal values. Assigning the same value after reconstruction will not trigger change notifications, and the drop-down box will display blank.
            SelectedUiLanguage = null;
            UiLanguageOptions.Clear();
            foreach (var language in _i18nService.Languages)
            {
                UiLanguageOptions.Add(language);
            }

            var selected = UiLanguageOptions.FirstOrDefault(l => string.Equals(l.Code, saved, StringComparison.OrdinalIgnoreCase));
            if (selected is null && !string.IsNullOrWhiteSpace(saved))
            {
                selected = new UiLanguageOption(saved,
                    string.Format(I18nService.Instance.Translate("{0}(not available)"), GetNativeLanguageName(saved)));
                UiLanguageOptions.Add(selected);
            }

            SelectedUiLanguage = selected;
        }
        finally
        {
            _rebuildingUiLanguages = false;
        }
    }

    /// <summary>
    /// Save configuration when user selects game language. Selection changes when rebuilding the list and null when clearing the list are not processed.
    /// </summary>
    partial void OnSelectedGameLanguageChanged(GameLanguageOption? value)
    {
        if (_rebuildingGameLanguages || value is null
            || string.Equals(value.Code, Config.OtherConfig.GameCultureInfoName, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        Config.OtherConfig.GameCultureInfoName = value.Code;
        _configService.Save();
    }

    /// <summary>
    /// Rebuild the game language drop-down box by the current language list of the game text service and re-select the saved language.
    /// Appends an "(unavailable)" item when the saved language is unavailable (the plugin that provides it is not installed or enabled, or it is a language selectable in historical versions but does not have game text).
    /// </summary>
    private void RebuildGameLanguageOptions()
    {
        _rebuildingGameLanguages = true;
        try
        {
            var saved = Config.OtherConfig.GameCultureInfoName;
            // Clear the selected items first: The options are records with equal values. Assigning the same value after reconstruction will not trigger change notifications, and the drop-down box will display blank.
            SelectedGameLanguage = null;
            GameLanguageOptions.Clear();
            foreach (var language in _gameTextService.Languages)
            {
                GameLanguageOptions.Add(language);
            }

            var selected = GameLanguageOptions.FirstOrDefault(l => string.Equals(l.Code, saved, StringComparison.OrdinalIgnoreCase));
            if (selected is null && !string.IsNullOrWhiteSpace(saved))
            {
                selected = new GameLanguageOption(saved,
                    string.Format(I18nService.Instance.Translate("{0}(not available)"), GetNativeLanguageName(saved)));
                GameLanguageOptions.Add(selected);
            }

            SelectedGameLanguage = selected;
        }
        finally
        {
            _rebuildingGameLanguages = false;
        }
    }

    /// <summary>
    /// The name of the language, such as it → italiano; when the code is not a cultural name recognized by .NET, the code itself is returned.
    /// </summary>
    private static string GetNativeLanguageName(string code)
    {
        try
        {
            return CultureInfo.GetCultureInfo(code).NativeName;
        }
        catch (CultureNotFoundException)
        {
            return code;
        }
    }

    // Switching the game language no longer rebuilds OCR: the OCR model is independent of the game language and is determined by the model selection in "OCR Configuration"

    [RelayCommand]
    private void SelectCrosshairImage()
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Picture files|*.png;*.jpg;*.jpeg;*.bmp;*.gif",
            Title = "Select crosshair image"
        };
        if (dialog.ShowDialog() == true)
        {
            Config.MaskWindowConfig.CrosshairImagePath = dialog.FileName;
        }
    }

    [RelayCommand]
    private void SelectMainBackgroundImage()
    {
        var dialog = new OpenFileDialog
        {
            // Note: Do not declare *.webp - WPF BitmapImage does not natively support WebP decoding. Declaring it will cause loading failure after the user selects it.
            Filter = "Picture files|*.png;*.jpg;*.jpeg;*.bmp;*.gif",
            Title = "Select main window background image"
        };
        if (dialog.ShowDialog() == true)
        {
            // After selecting the image, the editor pops up: you can rotate/crop and save a copy for use, or you can use the original image directly.
            var editor = new ImageEditWindow(dialog.FileName)
            {
                Owner = System.Windows.Application.Current.MainWindow
            };
            if (editor.ShowDialog() == true && !string.IsNullOrEmpty(editor.ResultImagePath))
            {
                // The main window ViewModel refreshes the background in real time by subscribing to configuration change events.
                Config.CommonConfig.MainBackgroundImagePath = editor.ResultImagePath;
                Config.CommonConfig.MainBackgroundEnabled = true;
            }
        }
    }

    [RelayCommand]
    private void ClearMainBackgroundImage()
    {
        Config.CommonConfig.MainBackgroundImagePath = string.Empty;
        Config.CommonConfig.MainBackgroundEnabled = false;
    }
}

// Only serves the settings page: organize the mask display switch, style configuration and auxiliary entrance into folded groups.
public sealed class OverlayStyleSettingGroup : ObservableObject
{
    // The configuration object where the switch is located is usually MaskWindowConfig; the switch in the plot is on AutoSkipConfig
    private readonly object? _config;
    private readonly System.Reflection.PropertyInfo? _switchProperty;
    private readonly Action? _onSwitchChanged;
    private bool _isExpanded;
    private int _focusRequestId;

    public OverlayStyleSettingGroup(string name, string description, OverlayStyleSettingGroupKind kind, IEnumerable<OverlayStyleSettingItem> items,
        object? config = null, string? switchPropertyName = null, Action? onSwitchChanged = null)
    {
        Name = name;
        Description = description;
        Kind = kind;
        Items = new ObservableCollection<OverlayStyleSettingItem>(items);
        _config = config;
        _switchProperty = switchPropertyName == null || config == null
            ? null
            : config.GetType().GetProperty(switchPropertyName)
              ?? throw new ArgumentException($"Unknown mask switch property: {switchPropertyName}", nameof(switchPropertyName));
        _onSwitchChanged = onSwitchChanged;

        // The switch may be modified on other pages (such as the plot summary switch), and it will be refreshed synchronously when the configuration changes.
        if (_switchProperty != null && config is INotifyPropertyChanged notifier)
        {
            notifier.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == _switchProperty.Name)
                {
                    OnPropertyChanged(nameof(SwitchValue));
                }
            };
        }
    }

    /// <summary>
    /// Whether the group card is expanded
    /// </summary>
    public bool IsExpanded
    {
        get => _isExpanded;
        set => SetProperty(ref _isExpanded, value);
    }

    /// <summary>
    /// The positioning request sequence number. Each time it is incremented, the view scrolls the group to the visible position.
    /// </summary>
    public int FocusRequestId
    {
        get => _focusRequestId;
        set => SetProperty(ref _focusRequestId, value);
    }

    public string Name { get; }

    public string Description { get; }

    public OverlayStyleSettingGroupKind Kind { get; }

    public bool IsLogGroup => Kind == OverlayStyleSettingGroupKind.Log;

    public bool IsMetricsGroup => Kind == OverlayStyleSettingGroupKind.Metrics;

    public bool IsCustomHtmlGroup => Kind == OverlayStyleSettingGroupKind.CustomHtml;

    public bool IsSynopsisGroup => Kind == OverlayStyleSettingGroupKind.Synopsis;

    public bool HasSwitch => _switchProperty != null;

    public bool SwitchValue
    {
        get => _config != null && _switchProperty?.GetValue(_config) is true;
        set
        {
            if (_config == null || _switchProperty == null || SwitchValue == value)
            {
                return;
            }

            _switchProperty.SetValue(_config, value);
            OnPropertyChanged();
            _onSwitchChanged?.Invoke();
        }
    }

    public ObservableCollection<OverlayStyleSettingItem> Items { get; }

    public void RefreshFromConfig()
    {
        foreach (var item in Items)
        {
            item.RefreshFromConfig();
        }

        OnPropertyChanged(nameof(SwitchValue));
    }

    public static ObservableCollection<OverlayStyleSettingGroup> Create(MaskWindowConfig config, AutoSkipConfig autoSkipConfig, Action onChanged)
    {
        return
        [
            new OverlayStyleSettingGroup("Global mask configuration", "Controls the general display effect of the entire mask window.", OverlayStyleSettingGroupKind.Global, CreateGlobalItems(config, onChanged)),
            new OverlayStyleSettingGroup("log mask", "Display the running log to facilitate viewing the current step of the task execution.", OverlayStyleSettingGroupKind.Log, [
                OverlayStyleSettingItem.Color(config, nameof(MaskWindowConfig.LogPanelBackgroundColor), "Log area background color", "Log window background color.", onChanged),
                OverlayStyleSettingItem.Color(config, nameof(MaskWindowConfig.LogPanelBorderColor), "Log area border color", "Log window border color. A border thickness of 0 will not display the border.", onChanged),
                OverlayStyleSettingItem.Number(config, nameof(MaskWindowConfig.LogPanelBorderThickness), "Log area border thickness", "Log window border line width. Fill in 0 to disable the border.", onChanged),
                OverlayStyleSettingItem.Color(config, nameof(MaskWindowConfig.LogTextColor), "Log text color", "The text color of the log content.", onChanged),
                OverlayStyleSettingItem.Number(config, nameof(MaskWindowConfig.LogFontSize), "Log text size", "Font size of log content.", onChanged),
                OverlayStyleSettingItem.Bool(config, nameof(MaskWindowConfig.LogShadowEnabled), "show log shadow", "When turned on, text and areas are easier to distinguish from the game background.", onChanged),
                OverlayStyleSettingItem.Color(config, nameof(MaskWindowConfig.LogShadowColor), "log shadow color", "Log shadow color.", onChanged),
                OverlayStyleSettingItem.Number(config, nameof(MaskWindowConfig.LogShadowOpacity), "log shadow transparency", "Log shadow intensity, 0 means no shadow, 1 means most obvious.", onChanged),
                OverlayStyleSettingItem.Number(config, nameof(MaskWindowConfig.LogShadowBlurRadius), "Log shadow blur radius", "The diffusion range of the log shadow. The larger the value, the softer the shadow.", onChanged),
            ], config, nameof(MaskWindowConfig.ShowLogBox), onChanged),
            new OverlayStyleSettingGroup("status mask", "Displays the activation status of real-time tasks to quickly confirm which functions are currently working.", OverlayStyleSettingGroupKind.Status, [
                OverlayStyleSettingItem.Color(config, nameof(MaskWindowConfig.StatusPanelBackgroundColor), "Task status bar background color", "Status bar background color.", onChanged),
                OverlayStyleSettingItem.Color(config, nameof(MaskWindowConfig.StatusPanelBorderColor), "Task status bar border color", "Status bar border color. A border thickness of 0 will not display the border.", onChanged),
                OverlayStyleSettingItem.Number(config, nameof(MaskWindowConfig.StatusPanelBorderThickness), "Task status bar border thickness", "Status bar border line width. Fill in 0 to disable the border.", onChanged),
                OverlayStyleSettingItem.Color(config, nameof(MaskWindowConfig.StatusDisabledTextColor), "Status text color not enabled", "The color of the icon and text when the task is not enabled.", onChanged),
                OverlayStyleSettingItem.Color(config, nameof(MaskWindowConfig.StatusEnabledTextColor), "Status text color enabled", "The color of the icon and text when the task is enabled.", onChanged),
                OverlayStyleSettingItem.Number(config, nameof(MaskWindowConfig.StatusFontSize), "status text size", "Status bar font size.", onChanged),
                OverlayStyleSettingItem.Bool(config, nameof(MaskWindowConfig.StatusShadowEnabled), "Show status bar shadow", "After turning it on, the status bar is easier to see on complex backgrounds.", onChanged),
                OverlayStyleSettingItem.Color(config, nameof(MaskWindowConfig.StatusShadowColor), "status bar shadow color", "Status bar shadow color.", onChanged),
                OverlayStyleSettingItem.Number(config, nameof(MaskWindowConfig.StatusShadowOpacity), "status bar shadow transparency", "Status bar shadow intensity, 0 means no shadow, 1 means the most obvious.", onChanged),
                OverlayStyleSettingItem.Number(config, nameof(MaskWindowConfig.StatusShadowBlurRadius), "Status bar shadow blur radius", "The diffusion range of the status bar shadow. The larger the value, the softer the shadow.", onChanged),
            ], config, nameof(MaskWindowConfig.ShowStatus), onChanged),
            new OverlayStyleSettingGroup("Performance indicator mask", "Displays running indicators such as frame rate, processing time, and hardware usage.", OverlayStyleSettingGroupKind.Metrics, [
                // The indicator bar uses fixed color matching and size, and does not provide style configuration. Only switches and indicator check boxes below are retained here.
            ], config, nameof(MaskWindowConfig.ShowOverlayMetrics), onChanged),
            new OverlayStyleSettingGroup("Orientation mask", "East, south, west, and north characters are displayed around the minimap to help determine the direction.", OverlayStyleSettingGroupKind.Direction, [
                OverlayStyleSettingItem.Color(config, nameof(MaskWindowConfig.DirectionTextColor), "Orientation text color", "The color of the location text around the minimap.", onChanged),
                OverlayStyleSettingItem.Number(config, nameof(MaskWindowConfig.DirectionFontSize), "Orientation text size", "The font size of the minimap direction text.", onChanged),
                OverlayStyleSettingItem.Bool(config, nameof(MaskWindowConfig.DirectionShadowEnabled), "Show orientation text shadow", "When turned on, orientation text is easier to see on complex backgrounds.", onChanged),
                OverlayStyleSettingItem.Color(config, nameof(MaskWindowConfig.DirectionShadowColor), "Orientation text shadow color", "Location text shadow color.", onChanged),
                OverlayStyleSettingItem.Number(config, nameof(MaskWindowConfig.DirectionShadowOpacity), "Orientation text shadow transparency", "The intensity of the shadow of the orientation text, 0 means no shadow, 1 means the most obvious.", onChanged),
                OverlayStyleSettingItem.Number(config, nameof(MaskWindowConfig.DirectionShadowBlurRadius), "Orientation text shadow blur radius", "The diffusion range of the azimuth text shadow. The larger the value, the softer the shadow.", onChanged),
            ], config, nameof(MaskWindowConfig.DirectionsEnabled), onChanged),
            new OverlayStyleSettingGroup("Recognition result mask", "Display the frame lines and text of image recognition.", OverlayStyleSettingGroupKind.Recognition, [
                OverlayStyleSettingItem.Bool(config, nameof(MaskWindowConfig.RecognitionUseDrawableStyle), "Unified identification of frame line colors", "When turned off, the color specified by the task is retained; when turned on, the unified color set below is used.", onChanged),
                OverlayStyleSettingItem.Color(config, nameof(MaskWindowConfig.RecognitionRectStrokeColor), "Identify rectangle border color", "After turning on unified color, identify the color used by the rectangular frame.", onChanged),
                OverlayStyleSettingItem.Number(config, nameof(MaskWindowConfig.RecognitionRectStrokeThickness), "Identify rectangular line width", "After turning on unified color, identify the line width of the rectangular frame.", onChanged),
                OverlayStyleSettingItem.Color(config, nameof(MaskWindowConfig.RecognitionLineStrokeColor), "Identify line colors", "After turning on unified color, identify the color used for lines.", onChanged),
                OverlayStyleSettingItem.Number(config, nameof(MaskWindowConfig.RecognitionLineStrokeThickness), "Identify line width", "After turning on unified color, identify the line width of the line.", onChanged),
                OverlayStyleSettingItem.Color(config, nameof(MaskWindowConfig.RecognitionTextColor), "Identify text color", "The color of text in ordinary recognition results.", onChanged),
                OverlayStyleSettingItem.Number(config, nameof(MaskWindowConfig.RecognitionTextFontSize), "Identify text size", "The basic font size of ordinary recognition result text.", onChanged),
            ], config, nameof(MaskWindowConfig.DisplayRecognitionResultsOnMask), onChanged),
            new OverlayStyleSettingGroup("Synopsis mask", "After triggering the dialogue, the plot summary of this round of dialogue will be displayed on the game screen. The switch is the same as the display synopsis in 'Trigger Settings - Auto Story'.", OverlayStyleSettingGroupKind.Synopsis, [
                OverlayStyleSettingItem.Color(config, nameof(MaskWindowConfig.SynopsisTextColor), "Introduction text color", "The color of the introduction text.", onChanged),
                OverlayStyleSettingItem.Color(config, nameof(MaskWindowConfig.SynopsisBackgroundColor), "Introduction to base plate color", "The background color of the profile panel, with adjustable opacity. The more opaque the base plate, the easier it is to distinguish the text from the game screen.", onChanged),
                OverlayStyleSettingItem.Color(config, nameof(MaskWindowConfig.SynopsisAccentColor), "Introduction to accent colors", "The color of keywords in titles, borders, and introductions.", onChanged),
                OverlayStyleSettingItem.Number(config, nameof(MaskWindowConfig.SynopsisFontSize), "Introduction text size", "The basic font size for the introduction text, ranging from 10-72.", onChanged),
                OverlayStyleSettingItem.Slider(config, nameof(MaskWindowConfig.SynopsisFontScale), "Introduction to zoom ratio", "After enabling mask font scaling, the scaling is superimposed on the introduction font size, ranging from 0.5 to 3.0 times.", MaskWindowConfig.MinLogFontScale, MaskWindowConfig.MaxLogFontScale, 0.1, onChanged),
            ], autoSkipConfig, nameof(AutoSkipConfig.SynopsisEnabled), onChanged),
            new OverlayStyleSettingGroup("Custom HTML masks", "Create masks in HTML.", OverlayStyleSettingGroupKind.CustomHtml, [
                OverlayStyleSettingItem.Bool(config, nameof(MaskWindowConfig.CustomHtmlMaskClickThrough), "HTML mask mouse penetration", "When turned on, the mouse can penetrate the mask; when turned off, the HTML content can receive clicks and input.", onChanged),
                OverlayStyleSettingItem.Bool(config, nameof(MaskWindowConfig.CustomHtmlMaskAutoReloadOnSave), "Automatically refresh HTML after saving", "Saving HTML after opening it will immediately refresh the already opened custom mask.", onChanged),
            ], config, nameof(MaskWindowConfig.CustomHtmlMaskEnabled), onChanged),
        ];
    }

    private static IEnumerable<OverlayStyleSettingItem> CreateGlobalItems(MaskWindowConfig config, Action onChanged)
    {
        yield return OverlayStyleSettingItem.Bool(config, nameof(MaskWindowConfig.OverlayScalingEnabled), "Enable mask font scaling", "When turned on, the font size of the log, status, FPS and indicator bars is scaled according to the game resolution and system DPI; when turned off, the basic sizes are used directly.", onChanged);
        yield return OverlayStyleSettingItem.Slider(config, nameof(MaskWindowConfig.LogFontScale), "Mask font scaling ratio", "When mask font scaling is enabled, scaling is overlaid on the log, status, and FPS base font sizes, ranging from 0.5-3.0x.", MaskWindowConfig.MinLogFontScale, MaskWindowConfig.MaxLogFontScale, 0.1, onChanged);
        yield return OverlayStyleSettingItem.Slider(config, nameof(MaskWindowConfig.TextOpacity), "Mask text transparency", "Adjusts the transparency of all text on the mask, 1 means fully opaque, 0 means fully transparent.", 0, 1, 0.1, onChanged);
        yield return OverlayStyleSettingItem.Color(config, nameof(MaskWindowConfig.OverlayWindowBackgroundColor), "Main mask window background color", "The background color of the mask window itself.", onChanged);

        if (WinePlatformAddon.IsRunningOnWine)
        {
            yield return OverlayStyleSettingItem.Color(config, nameof(MaskWindowConfig.WineOverlayBackgroundColor), "Wine compatible background color", "Compatible background color for use only in Wine environment.", onChanged);
        }
    }
}

public sealed class OverlayStyleSettingItem : ObservableObject
{
    private readonly MaskWindowConfig _config;
    private readonly System.Reflection.PropertyInfo _property;
    private readonly Action _onChanged;

    private OverlayStyleSettingItem(MaskWindowConfig config, string propertyName, string displayName, string description, OverlayStyleSettingKind kind, Action onChanged)
    {
        _config = config;
        _property = typeof(MaskWindowConfig).GetProperty(propertyName)
                    ?? throw new ArgumentException($"Unknown mask style property: {propertyName}", nameof(propertyName));
        _onChanged = onChanged;
        DisplayName = displayName;
        Description = description;
        Kind = kind;
    }

    public string DisplayName { get; }

    public string Description { get; }

    public OverlayStyleSettingKind Kind { get; }

    public bool IsText => Kind == OverlayStyleSettingKind.Text;

    public bool IsColor => Kind == OverlayStyleSettingKind.Color;

    public bool IsNumber => Kind == OverlayStyleSettingKind.Number;

    public bool IsSlider => Kind == OverlayStyleSettingKind.Slider;

    public bool IsBool => Kind == OverlayStyleSettingKind.Bool;

    public double SliderMinimum { get; private init; }

    public double SliderMaximum { get; private init; }

    public double SliderTickFrequency { get; private init; }

    public string TextValue
    {
        get => FormatValue(_property.GetValue(_config));
        set
        {
            if (Kind == OverlayStyleSettingKind.Bool || Kind == OverlayStyleSettingKind.Color || Kind == OverlayStyleSettingKind.Slider || !TrySetValue(value))
            {
                return;
            }

            OnPropertyChanged();
            _onChanged();
        }
    }

    public string ColorValue
    {
        get => FormatValue(_property.GetValue(_config));
        set
        {
            if (Kind != OverlayStyleSettingKind.Color
                || string.IsNullOrWhiteSpace(value)
                || string.Equals(ColorValue, value, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _property.SetValue(_config, value);
            OnPropertyChanged();
            _onChanged();
        }
    }

    public bool BoolValue
    {
        get => _property.GetValue(_config) is true;
        set
        {
            if (Kind != OverlayStyleSettingKind.Bool || BoolValue == value)
            {
                return;
            }

            _property.SetValue(_config, value);
            OnPropertyChanged();
            _onChanged();
        }
    }

    public double SliderValue
    {
        get => _property.GetValue(_config) is double value ? value : 0;
        set
        {
            if (Kind != OverlayStyleSettingKind.Slider || Math.Abs(SliderValue - value) < 0.0001)
            {
                return;
            }

            _property.SetValue(_config, value);
            OnPropertyChanged();
            _onChanged();
        }
    }

    public static OverlayStyleSettingItem Text(MaskWindowConfig config, string propertyName, string displayName, string description, Action onChanged)
    {
        return new OverlayStyleSettingItem(config, propertyName, displayName, description, OverlayStyleSettingKind.Text, onChanged);
    }

    public static OverlayStyleSettingItem Color(MaskWindowConfig config, string propertyName, string displayName, string description, Action onChanged)
    {
        return new OverlayStyleSettingItem(config, propertyName, displayName, description, OverlayStyleSettingKind.Color, onChanged);
    }

    public static OverlayStyleSettingItem Number(MaskWindowConfig config, string propertyName, string displayName, string description, Action onChanged)
    {
        return new OverlayStyleSettingItem(config, propertyName, displayName, description, OverlayStyleSettingKind.Number, onChanged);
    }

    public static OverlayStyleSettingItem Slider(MaskWindowConfig config, string propertyName, string displayName, string description, double minimum, double maximum, double tickFrequency, Action onChanged)
    {
        return new OverlayStyleSettingItem(config, propertyName, displayName, description, OverlayStyleSettingKind.Slider, onChanged)
        {
            SliderMinimum = minimum,
            SliderMaximum = maximum,
            SliderTickFrequency = tickFrequency
        };
    }

    public static OverlayStyleSettingItem Bool(MaskWindowConfig config, string propertyName, string displayName, string description, Action onChanged)
    {
        return new OverlayStyleSettingItem(config, propertyName, displayName, description, OverlayStyleSettingKind.Bool, onChanged);
    }

    public void RefreshFromConfig()
    {
        OnPropertyChanged(nameof(TextValue));
        OnPropertyChanged(nameof(ColorValue));
        OnPropertyChanged(nameof(BoolValue));
        OnPropertyChanged(nameof(SliderValue));
    }

    private bool TrySetValue(string value)
    {
        if (_property.PropertyType == typeof(string))
        {
            _property.SetValue(_config, value ?? string.Empty);
            return true;
        }

        if (_property.PropertyType == typeof(double)
            && (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var invariantValue)
                || double.TryParse(value, NumberStyles.Float, CultureInfo.CurrentCulture, out invariantValue)))
        {
            _property.SetValue(_config, invariantValue);
            return true;
        }

        return false;
    }

    private static string FormatValue(object? value)
    {
        return value switch
        {
            double number => number.ToString("0.###", CultureInfo.InvariantCulture),
            string text => text,
            null => string.Empty,
            _ => value.ToString() ?? string.Empty
        };
    }
}

public enum OverlayStyleSettingGroupKind
{
    Global,
    Log,
    Status,
    Metrics,
    Direction,
    Recognition,
    CustomHtml,
    Synopsis
}

public enum OverlayStyleSettingKind
{
    Text,
    Color,
    Number,
    Slider,
    Bool
}

// Only serves the settings page: wrap the switches in the fixed indicator enumeration, display copy, and configuration dictionary into checkbox objects that can be bound in two directions.
public sealed class OverlayMetricSettingItem : ObservableObject
{
    private readonly MaskWindowConfig _config;
    private readonly Action _onChanged;
    private bool _isEnabled;

    public OverlayMetricSettingItem(MaskWindowConfig config, OverlayMetricItem item, Action onChanged)
    {
        _config = config;
        _onChanged = onChanged;
        Item = item;
        DisplayName = OverlayMetricItemDefaults.GetDisplayName(item);
        ToolTipText = OverlayMetricItemDefaults.GetToolTipText(item);
        _isEnabled = config.IsOverlayMetricEnabled(item);
    }

    public OverlayMetricItem Item { get; }

    public string DisplayName { get; }

    public string ToolTipText { get; }

    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (!SetProperty(ref _isEnabled, value))
            {
                return;
            }

            _config.SetOverlayMetricEnabled(Item, value);
            _onChanged();
        }
    }
}
