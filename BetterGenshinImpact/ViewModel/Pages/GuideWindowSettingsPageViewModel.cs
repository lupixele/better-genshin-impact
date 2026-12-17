using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Model;
using BetterGenshinImpact.Service.Guide;
using BetterGenshinImpact.Service.I18n;
using BetterGenshinImpact.View.Pages;
using BetterGenshinImpact.View.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wpf.Ui;
using Wpf.Ui.Violeta.Controls;

namespace BetterGenshinImpact.ViewModel.Pages;

/// <summary>
/// "Suspended small window" setting page: appearance, mouse and focus, automatic display and hiding, playback habits, subtitle floating window, shortcut keys, favorites and viewing records (see section 12.1 of the design document)
/// </summary>
public partial class GuideWindowSettingsPageViewModel : ViewModel
{
    private readonly IGuideWindowService _service;
    private readonly GuideLibraryStore _library;
    private readonly HotKeyPageViewModel _hotKeyPage;
    private readonly INavigationService _navigationService;
    private readonly Func<StorageManagementWindow> _storageWindowFactory;

    /// <summary>
    /// Merge and refresh the list after favorites or watching records change
    /// </summary>
    private readonly DispatcherTimer _libraryRefreshTimer;

    /// <summary>
    /// Status description, such as "Showing" or "Hidden: Game is in the background"
    /// </summary>
    [ObservableProperty]
    private string _statusText = string.Empty;

    /// <summary>
    /// Shortcut summary, e.g. "Bound 4 / 12"
    /// </summary>
    [ObservableProperty]
    private string _hotKeySummary = string.Empty;

    /// <summary>
    /// Collection and viewing history summary
    /// </summary>
    [ObservableProperty]
    private string _librarySummary = string.Empty;

    /// <param name="service">Small window service</param>
    /// <param name="library">Collections and Viewing Records</param>
    /// <param name="hotKeyPage">Shortcut key page (single case), sharing the shortcut key objects grouped by "suspended small window" </param>
    /// <param name="navigationService">Main Window Navigation</param>
    /// <param name="storageWindowFactory">Storage Space Window</param>
    public GuideWindowSettingsPageViewModel(IGuideWindowService service, GuideLibraryStore library,
        HotKeyPageViewModel hotKeyPage, INavigationService navigationService, Func<StorageManagementWindow> storageWindowFactory)
    {
        _service = service;
        _library = library;
        _hotKeyPage = hotKeyPage;
        _navigationService = navigationService;
        _storageWindowFactory = storageWindowFactory;
        _libraryRefreshTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(300), DispatcherPriority.Background,
            (_, _) => RefreshLibrary(), Application.Current.Dispatcher);
        _libraryRefreshTimer.Stop();

        State.PropertyChanged += OnStateChanged;
        _library.Changed += OnLibraryChanged;
        foreach (var hotKey in HotKeys)
        {
            hotKey.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(HotKeySettingModel.HotKey))
                {
                    UpdateHotKeySummary();
                }
            };
        }

        UpdateStatus();
        UpdateHotKeySummary();
        RefreshLibrary();
    }

    /// <summary>
    /// small window status
    /// </summary>
    public GuideWindowState State => _service.State;

    /// <summary>
    /// Small window configuration
    /// </summary>
    public GuideWindowConfig Config => _service.Config;

    /// <summary>
    /// Can the current instance use small windows?
    /// </summary>
    public bool IsAvailable => _service.IsAvailable;

    /// <summary>
    /// The shortcut keys grouped by "Suspended Window" are the same group of objects as the shortcut key page
    /// </summary>
    public ObservableCollection<HotKeySettingModel> HotKeys => _hotKeyPage.GuideHotKeyDirectory.Children;

    /// <summary>
    /// favorite list
    /// </summary>
    public ObservableCollection<GuideFavoriteItemViewModel> Favorites { get; } = [];

    /// <summary>
    /// Recently watched list
    /// </summary>
    public ObservableCollection<GuideHistoryItemViewModel> History { get; } = [];

    /// <summary>
    /// Do you have favorites?
    /// </summary>
    public bool HasFavorites => Favorites.Count > 0;

    /// <summary>
    /// Is there any viewing record?
    /// </summary>
    public bool HasHistory => History.Count > 0;

    #region 下拉框选项

    /// <summary>Open automatically when entering the game</summary>
    public GuideSettingOption[] AutoOpenOptions { get; } =
    [
        new(GuideAutoOpenMode.RestoreLast, "Restore last state"),
        new(GuideAutoOpenMode.Always, "always open"),
        new(GuideAutoOpenMode.Never, "Do not open automatically"),
    ];

    /// <summary>Position Mode</summary>
    public GuideSettingOption[] PositionModeOptions { get; } =
    [
        new(GuidePositionMode.FollowGame, "follow game window"),
        new(GuidePositionMode.Free, "free placement"),
    ];

    /// <summary>Continue broadcast</summary>
    public GuideSettingOption[] ResumeModeOptions { get; } =
    [
        new(GuideResumeMode.FromLibrary, "When opening from favorites or viewing history"),
        new(GuideResumeMode.Always, "When opening any video you've watched"),
        new(GuideResumeMode.Never, "Not to be continued"),
    ];

    /// <summary>Interactive mode ends automatically</summary>
    public GuideSettingOption[] InteractionExitOptions { get; } =
    [
        new(1, "1 second after the mouse leaves"),
        new(2, "2 seconds after the mouse leaves"),
        new(5, "5 seconds after the mouse leaves"),
        new(0, "Does not end automatically"),
    ];

    /// <summary>Fast forward and fast rewind step size</summary>
    public GuideSettingOption[] SeekOptions { get; } =
    [
        new(3, "3 seconds"), new(5, "5 seconds"), new(10, "10 seconds"), new(15, "15 seconds"), new(30, "30 seconds"),
    ];

    /// <summary>Double speed step size</summary>
    public GuideSettingOption[] RateStepOptions { get; } =
    [
        new(0.1, "0.1x"), new(0.25, "0.25x"), new(0.5, "0.5x"),
    ];

    /// <summary>Temporary acceleration multiplier</summary>
    public GuideSettingOption[] BoostRateOptions { get; } =
    [
        new(1.5, "1.5x"), new(2.0, "2x"), new(2.5, "2.5x"), new(3.0, "3x"), new(4.0, "4x"),
    ];

    /// <summary>Volume step</summary>
    public GuideSettingOption[] VolumeStepOptions { get; } =
    [
        new(0.05, "5%"), new(0.1, "10%"), new(0.2, "20%"),
    ];

    /// <summary>Web zoom</summary>
    public GuideSettingOption[] ZoomOptions { get; } =
    [
        new(0.67, "67%"), new(0.8, "80%"), new(0.9, "90%"), new(1.0, "100%"), new(1.1, "110%"), new(1.25, "125%"),
    ];

    /// <summary>
    /// Location mode: After service switching, the current location of the small window is retained
    /// </summary>
    public GuidePositionMode PositionMode
    {
        get => Config.PositionMode;
        set
        {
            if (Config.PositionMode == value)
            {
                return;
            }

            _service.SetPositionMode(value);
            OnPropertyChanged();
        }
    }

    #endregion

    /// <inheritdoc />
    public override void OnNavigatedTo()
    {
        UpdateStatus();
        UpdateHotKeySummary();
        RefreshLibrary();
    }

    #region 小窗操作

    /// <summary>Open the small window</summary>
    [RelayCommand]
    private void OpenWindow() => _service.Open();

    /// <summary>Hide small window</summary>
    [RelayCommand]
    private void HideWindow() => _service.Hide();

    /// <summary>Close small window</summary>
    [RelayCommand]
    private void CloseWindow() => _service.Close();

    /// <summary>Emergency recovery window</summary>
    [RelayCommand]
    private void RestoreWindow() => _service.RestoreEmergency();

    /// <summary>The homepage is restored to the homepage of Station B</summary>
    [RelayCommand]
    private void ResetHomeUrl() => Config.HomeUrl = GuideWindowConfig.DefaultHomeUrl;

    /// <summary>Adjust the subtitle floating window position</summary>
    [RelayCommand]
    private void AdjustSubtitle()
    {
        Config.SubtitleWindowEnabled = true;
        if (!State.IsOpen)
        {
            _service.Open();
        }

        _service.BeginSubtitleAdjust();
    }

    /// <summary>Restore the default position and width of the subtitle floating window</summary>
    [RelayCommand]
    private void ResetSubtitlePosition()
    {
        Config.SubtitleCenterXRatio = 0.5;
        Config.SubtitleBottomRatio = 0.22;
        Config.SubtitleWidthRatio = 0.6;
        Toast.Information(I18nService.Instance.Translate("The subtitle floating window has been restored to its default position"));
    }

    /// <summary>Open the storage space window</summary>
    [RelayCommand]
    private void OpenStorage()
    {
        var window = _storageWindowFactory();
        window.Owner = Application.Current.MainWindow;
        window.ShowDialog();
    }

    /// <summary>Open the shortcut page</summary>
    [RelayCommand]
    private void OpenHotKeyPage() => _navigationService.Navigate(typeof(HotKeyPage));

    /// <summary>
    /// Fill in four default shortcut keys with one click
    /// </summary>
    [RelayCommand]
    private void ApplyDefaultHotKeys()
    {
        var (filled, skipped) = _hotKeyPage.ApplyGuideDefaultHotKeys();
        UpdateHotKeySummary();
        if (filled == 0 && skipped == 0)
        {
            Toast.Information(I18nService.Instance.Translate("The default shortcut keys for the floating window are all bound"));
            return;
        }

        var message = skipped > 0
            ? string.Format(I18nService.Instance.Translate("{0} default shortcut keys have been filled in, and {1} items have been skipped due to conflicts with other functions."), filled, skipped)
            : string.Format(I18nService.Instance.Translate("{0} default shortcut keys have been filled in"), filled);
        if (skipped > 0)
        {
            Toast.Warning(message);
        }
        else
        {
            Toast.Success(message);
        }
    }

    #endregion

    #region 收藏与观看记录

    /// <summary>Open Collection</summary>
    [RelayCommand]
    private void OpenFavorite(GuideFavoriteItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        _library.MarkFavoriteOpened(item.Id);
        _service.Open(new GuideOpenRequest(item.Url, GuideOpenSource.Favorite));
    }

    /// <summary>Delete favorites</summary>
    [RelayCommand]
    private void RemoveFavorite(GuideFavoriteItemViewModel? item)
    {
        if (item is not null)
        {
            _library.RemoveFavorite(item.Id);
        }
    }

    /// <summary>Open viewing history</summary>
    [RelayCommand]
    private void OpenHistory(GuideHistoryItemViewModel? item)
    {
        if (item is not null)
        {
            _service.Open(new GuideOpenRequest(item.Url, GuideOpenSource.History));
        }
    }

    /// <summary>Delete viewing history</summary>
    [RelayCommand]
    private void RemoveHistory(GuideHistoryItemViewModel? item)
    {
        if (item is not null)
        {
            _library.RemoveRecord(item.VideoKey);
        }
    }

    /// <summary>Clear viewing history</summary>
    [RelayCommand]
    private void ClearHistory()
    {
        var result = ThemedMessageBox.Question(
            I18nService.Instance.Translate("Clear all viewing history? The collection will not be affected, and you cannot continue watching from the last position after clearing it."),
            I18nService.Instance.Translate("Clear viewing history"),
            MessageBoxButton.OKCancel,
            MessageBoxResult.Cancel);
        if (result == MessageBoxResult.OK)
        {
            _library.ClearHistory();
        }
    }

    /// <summary>
    /// Favorite or watch record changes (possibly in any thread): refresh in the interface thread after merging
    /// </summary>
    private void OnLibraryChanged(object? sender, EventArgs e)
    {
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            _libraryRefreshTimer.Stop();
            _libraryRefreshTimer.Start();
        });
    }

    /// <summary>
    /// Reload favorites and viewing history
    /// </summary>
    private void RefreshLibrary()
    {
        _libraryRefreshTimer.Stop();
        Favorites.Clear();
        foreach (var favorite in _library.GetFavorites())
        {
            Favorites.Add(new GuideFavoriteItemViewModel(_library, favorite, DescribeProgress(_library.FindRecord(favorite.VideoKey))));
        }

        History.Clear();
        foreach (var record in _library.GetHistory().Take(50))
        {
            History.Add(new GuideHistoryItemViewModel(record, DescribeProgress(record)));
        }

        LibrarySummary = string.Format(I18nService.Instance.Translate("Collection {0} · Viewing record {1}"), _library.FavoriteCount, _library.HistoryCount);
        OnPropertyChanged(nameof(HasFavorites));
        OnPropertyChanged(nameof(HasHistory));
    }

    /// <summary>
    /// progress description
    /// </summary>
    private static string DescribeProgress(GuideWatchRecord? record)
    {
        if (record is null)
        {
            return string.Empty;
        }

        if (record.Finished)
        {
            return "Already finished reading";
        }

        return record.Duration > 0
            ? $"See{GuideWindowState.FormatTime(record.Position)} / {GuideWindowState.FormatTime(record.Duration)}"
            : $"See {GuideWindowState.FormatTime(record.Position)}";
    }

    #endregion

    #region 摘要

    /// <summary>
    /// Update the status description when the small window status changes
    /// </summary>
    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(GuideWindowState.IsOpen) or nameof(GuideWindowState.IsShown)
            or nameof(GuideWindowState.IsHiddenByUser) or nameof(GuideWindowState.IsHiddenByGame)
            or nameof(GuideWindowState.IsHiddenByTask) or nameof(GuideWindowState.IsClickThrough))
        {
            UpdateStatus();
        }
    }

    /// <summary>
    /// Status description
    /// </summary>
    private void UpdateStatus()
    {
        var t = I18nService.Instance;
        if (!IsAvailable)
        {
            StatusText = t.Translate("The floating window can only be used in the main instance");
            return;
        }

        StatusText = !State.IsOpen
            ? t.Translate("The small window is not open")
            : State.IsShown
                ? State.IsClickThrough ? t.Translate("Showing · Mouse penetration") : t.Translate("Showing")
                : State.IsHiddenByTask
                    ? t.Translate("Hidden: The task is running and will be automatically restored after completion.")
                    : State.IsHiddenByGame
                        ? t.Translate("Hidden: The game is not in the foreground and will be automatically displayed after returning to the game.")
                        : t.Translate("Hidden");
    }

    /// <summary>
    /// Shortcut summary
    /// </summary>
    private void UpdateHotKeySummary()
    {
        var bound = HotKeys.Count(hotKey => !hotKey.HotKey.IsEmpty);
        HotKeySummary = string.Format(I18nService.Instance.Translate("已绑定 {0} / {1}"), bound, HotKeys.Count);
    }

    #endregion
}
