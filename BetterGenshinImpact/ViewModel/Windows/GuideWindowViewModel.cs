using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Service.Guide;
using BetterGenshinImpact.Service.Interface;
using BetterGenshinImpact.View.Pages;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wpf.Ui;
using FormsScreen = System.Windows.Forms.Screen;

namespace BetterGenshinImpact.ViewModel.Windows;

/// <summary>
/// ViewModel of floating small window: display logic of window bar, menu, address box, and hotkey feedback.
/// Display, penetration, focus and other states are calculated by <see cref="IGuideWindowService"/>, which is only responsible for hover timing, automatic hiding of window bars and menu content.
/// </summary>
public partial class GuideWindowViewModel : ObservableObject, IViewModel
{
    /// <summary>The delay in displaying the window bar after the mouse enters to avoid flickering when crossing over </summary>
    private static readonly TimeSpan HoverEnterDelay = TimeSpan.FromMilliseconds(120);

    /// <summary>Delay in hiding window bar after mouse leaves</summary>
    private static readonly TimeSpan HoverLeaveDelay = TimeSpan.FromMilliseconds(600);

    /// <summary>How long to hide the window bar after the mouse is still</summary>
    private static readonly TimeSpan IdleHideDelay = TimeSpan.FromMilliseconds(2500);

    // Window bar width budget (DIP): Resident sections (drag handles, episodes, link menu, play, settings, more, hide, close) about 253,
    // Each group is placed in order of priority, leaving at least about 60 width for the title in each file

    /// <summary>The width (DIP) required to put down all buttons (including back and refresh) in the window bar </summary>
    private const double FullBarWidth = 640;

    /// <summary>The width required for the window bar to be put down in interactive mode and the mouse penetration button (DIP) </summary>
    private const double WindowBarWidth = 560;

    /// <summary>The width required for the window bar to drop the collection area (DIP) </summary>
    private const double LibraryBarWidth = 500;

    /// <summary>The width required for the window bar to put down the speed, volume, subtitles, and immersion buttons (DIP) </summary>
    private const double PlayBarWidth = 430;

    private readonly IGuideWindowService _service;
    private readonly GuideLibraryStore _library;
    private readonly INavigationService _navigationService;
    private readonly HotKeyConfig _hotKeyConfig;

    /// <summary>Mouse enters timing </summary>
    private readonly DispatcherTimer _enterTimer;

    /// <summary>Mouse away timer</summary>
    private readonly DispatcherTimer _leaveTimer;

    /// <summary>Mouse still timer</summary>
    private readonly DispatcherTimer _idleTimer;

    /// <summary>Hotkey feedback display timing</summary>
    private readonly DispatcherTimer _osdTimer;

    /// <summary>The number of menus currently open, keep the window bar displayed while the menu is open </summary>
    private int _openMenuCount;

    /// <summary>The mouse is still and the window bar has been automatically hidden</summary>
    private bool _idleHidden;

    /// <summary>The mouse is on the window bar</summary>
    private bool _pointerOverBar;

    /// <summary>Whether the window is active</summary>
    private bool _windowActive;

    /// <summary>
    /// Whether the window bar is displayed
    /// </summary>
    [ObservableProperty]
    private bool _isBarVisible;

    /// <summary>
    /// Are you editing the address?
    /// </summary>
    [ObservableProperty]
    private bool _isEditingAddress;

    /// <summary>
    /// Address box text
    /// </summary>
    [ObservableProperty]
    private string _addressText = string.Empty;

    /// <summary>
    /// Whether hotkey feedback is displayed
    /// </summary>
    [ObservableProperty]
    private bool _isOsdVisible;

    /// <summary>
    /// Whether the window bar displays the web page area (back, refresh)
    /// </summary>
    [ObservableProperty]
    private bool _showNavigationGroup = true;

    /// <summary>
    /// Whether the window bar displays the favorite area
    /// </summary>
    [ObservableProperty]
    private bool _showLibraryGroup = true;

    /// <summary>
    /// Whether the window bar displays double speed, volume, subtitles, and immersion buttons
    /// </summary>
    [ObservableProperty]
    private bool _showPlayExtras = true;

    /// <summary>
    /// Whether the window bar displays interactive mode and mouse penetration buttons
    /// </summary>
    [ObservableProperty]
    private bool _showWindowGroup = true;

    /// <summary>
    /// Whether the window bar displays the "More" menu (when a button is retracted)
    /// </summary>
    [ObservableProperty]
    private bool _showOverflow;

    /// <summary>
    /// Whether the visible mouse pointer is over the window (written by behavior polling on mouse penetration)
    /// </summary>
    [ObservableProperty]
    private bool _isCursorInside;

    /// <param name="service">Small window service</param>
    /// <param name="configService">Configuration Service</param>
    /// <param name="library">Collections and Viewing Records</param>
    /// <param name="navigationService">Main Window Navigation</param>
    public GuideWindowViewModel(IGuideWindowService service, IConfigService configService, GuideLibraryStore library,
        INavigationService navigationService)
    {
        _service = service;
        _library = library;
        _navigationService = navigationService;
        _hotKeyConfig = configService.Get().HotKeyConfig;
        var dispatcher = Application.Current.Dispatcher;
        _enterTimer = new DispatcherTimer(HoverEnterDelay, DispatcherPriority.Normal, OnEnterTimer, dispatcher);
        _leaveTimer = new DispatcherTimer(HoverLeaveDelay, DispatcherPriority.Normal, OnLeaveTimer, dispatcher);
        _idleTimer = new DispatcherTimer(IdleHideDelay, DispatcherPriority.Background, OnIdleTimer, dispatcher);
        _osdTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(1200), DispatcherPriority.Normal, OnOsdTimer, dispatcher);
        _enterTimer.Stop();
        _leaveTimer.Stop();
        _idleTimer.Stop();
        _osdTimer.Stop();
        State.PropertyChanged += OnStatePropertyChanged;
        Config.PropertyChanged += OnConfigPropertyChanged;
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
    /// Double speed menu
    /// </summary>
    public ObservableCollection<GuideMenuOption> RateOptions { get; } = [];

    /// <summary>
    /// favorite menu
    /// </summary>
    public ObservableCollection<GuideMenuOption> FavoriteOptions { get; } = [];

    /// <summary>
    /// Recently viewed menu
    /// </summary>
    public ObservableCollection<GuideMenuOption> HistoryOptions { get; } = [];

    /// <summary>
    /// Move to monitor menu
    /// </summary>
    public ObservableCollection<GuideMenuOption> MonitorOptions { get; } = [];

    /// <summary>
    /// Web zoom menu
    /// </summary>
    public ObservableCollection<GuideMenuOption> ZoomOptions { get; } = [];

    #region 按钮提示（带快捷键）

    /// <summary>Play button prompt</summary>
    public string PlayToolTip => WithHotkey("播放/暂停", _hotKeyConfig.GuidePlayPauseHotkey);

    /// <summary>Double speed button prompt</summary>
    public string RateToolTip => WithHotkey("Double speed (click to select, scroll wheel to adjust)", _hotKeyConfig.GuideSpeedUpHotkey);

    /// <summary>Volume button prompt</summary>
    public string VolumeToolTip => "Mute (scroll wheel to adjust volume)";

    /// <summary>Subtitle button prompt</summary>
    public string SubtitleToolTip => WithHotkey("Subtitle floating window", _hotKeyConfig.GuideSubtitleHotkey);

    /// <summary>Immersion button prompt</summary>
    public string ImmersiveToolTip => "Immersive mode (full screen of Bilibili web page)";

    /// <summary>Interactive button prompt</summary>
    public string InteractionToolTip => "Interactive mode: You can enter text on the web page and automatically return to the game after removing the mouse";

    /// <summary>Penetration button prompt</summary>
    public string ClickThroughToolTip => WithHotkey("Mouse penetration: click directly on the game", _hotKeyConfig.GuideClickThroughHotkey);

    /// <summary>Hide button prompt</summary>
    public string HideToolTip => WithHotkey("Hide small window (keep web page)", _hotKeyConfig.GuideToggleHotkey);

    /// <summary>
    /// Attach shortcut keys after prompt text
    /// </summary>
    private static string WithHotkey(string text, string? hotkey) =>
        string.IsNullOrWhiteSpace(hotkey) ? text : $"{text}（{hotkey.Replace(" ", string.Empty)}）";

    #endregion

    #region 悬停与窗口栏

    /// <summary>
    /// Whether to follow the position mode of the game
    /// </summary>
    public bool IsFollowGameMode => Config.PositionMode == GuidePositionMode.FollowGame;

    /// <summary>
    /// Whether it is a freely placed position mode
    /// </summary>
    public bool IsFreeMode => Config.PositionMode == GuidePositionMode.Free;

    /// <summary>
    /// The mouse pointer position changes during penetration: leave it to the service to calculate intelligent transparency
    /// </summary>
    partial void OnIsCursorInsideChanged(bool value)
    {
        _service.SetCursorInside(value);
    }

    /// <summary>
    /// Configuration changes: Synchronize display properties of dependent configurations
    /// </summary>
    private void OnConfigPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GuideWindowConfig.PositionMode))
        {
            OnPropertyChanged(nameof(IsFollowGameMode));
            OnPropertyChanged(nameof(IsFreeMode));
        }
    }

    /// <summary>
    /// Window close: Stop the timing and cancel the subscription to prevent the closed window from continuing to respond to status changes
    /// </summary>
    public void Detach()
    {
        _enterTimer.Stop();
        _leaveTimer.Stop();
        _idleTimer.Stop();
        _osdTimer.Stop();
        State.PropertyChanged -= OnStatePropertyChanged;
        Config.PropertyChanged -= OnConfigPropertyChanged;
    }

    /// <summary>
    /// Mouse enters small window
    /// </summary>
    [RelayCommand]
    private void PointerEnter()
    {
        _leaveTimer.Stop();
        if (!State.IsClickThrough)
        {
            _enterTimer.Start();
        }

        RestartIdle();
    }

    /// <summary>
    /// The mouse leaves the small window; leaving is not counted while the menu is open
    /// </summary>
    [RelayCommand]
    private void PointerLeave()
    {
        _enterTimer.Stop();
        if (_openMenuCount == 0)
        {
            _leaveTimer.Start();
        }
    }

    /// <summary>
    /// Move the mouse over a small window: Redisplay the automatically hidden window bar
    /// </summary>
    [RelayCommand]
    private void PointerMove()
    {
        _leaveTimer.Stop();
        RestartIdle();
    }

    /// <summary>
    /// Mouse enters the window bar: does not hide automatically when on the window bar
    /// </summary>
    [RelayCommand]
    private void BarEnter()
    {
        _pointerOverBar = true;
        UpdateBarVisibility();
    }

    /// <summary>
    /// Mouse leaves window bar
    /// </summary>
    [RelayCommand]
    private void BarLeave()
    {
        _pointerOverBar = false;
        RestartIdle();
    }

    /// <summary>
    /// Menu opens
    /// </summary>
    [RelayCommand]
    private void MenuOpened()
    {
        _openMenuCount++;
        _leaveTimer.Stop();
        UpdateBarVisibility();
    }

    /// <summary>
    /// Menu close: start timing when the mouse is no longer on the small window; return focus to the game when the window is accidentally activated by the menu
    /// </summary>
    [RelayCommand]
    private void MenuClosed()
    {
        _openMenuCount = Math.Max(0, _openMenuCount - 1);
        if (_openMenuCount == 0)
        {
            _leaveTimer.Start();
            RestartIdle();
            if (_windowActive && !State.IsInteraction && !IsEditingAddress)
            {
                _service.OnUnexpectedActivation();
            }
        }

        UpdateBarVisibility();
    }

    /// <summary>
    /// The window is activated: when it is not in interactive mode and the menu is not open, it is regarded as accidentally activated. After the mouse is released, the focus is returned to the game.
    /// </summary>
    public void OnWindowActivated()
    {
        _windowActive = true;
        if (!State.IsInteraction && !IsEditingAddress && _openMenuCount == 0)
        {
            _service.OnUnexpectedActivation();
        }
    }

    /// <summary>
    /// Window loses activation
    /// </summary>
    public void OnWindowDeactivated()
    {
        _windowActive = false;
    }

    /// <summary>
    /// End of user dragging or zooming: save position and size
    /// </summary>
    public void CommitBounds() => _service.CommitBounds();

    /// <summary>
    /// The window receives a closing request (for example, pressing Alt+F4 in interactive mode): hide the small window instead
    /// </summary>
    public void OnCloseRequested() => _service.Hide();

    /// <summary>
    /// Window width changes: Collapse lower-priority buttons in the window bar by width
    /// </summary>
    public void UpdateBarLayout(double width)
    {
        ShowNavigationGroup = width >= FullBarWidth;
        ShowWindowGroup = width >= WindowBarWidth;
        ShowLibraryGroup = width >= LibraryBarWidth;
        ShowPlayExtras = width >= PlayBarWidth;
        ShowOverflow = !ShowNavigationGroup || !ShowWindowGroup || !ShowLibraryGroup || !ShowPlayExtras;
    }

    /// <summary>
    /// Window bar wheel: adjust opacity
    /// </summary>
    public void OnBarWheel(int delta)
    {
        _service.ChangeOpacity(Math.Sign(delta));
    }

    /// <summary>
    /// Volume button wheel: adjust the volume
    /// </summary>
    public void OnVolumeWheel(int delta)
    {
        _service.ChangeVolume(Math.Sign(delta));
    }

    /// <summary>
    /// Double speed button wheel: adjust the double speed
    /// </summary>
    public void OnRateWheel(int delta)
    {
        _service.ChangeRate(Math.Sign(delta));
    }

    /// <summary>
    /// Restart the inactivity timer and display the automatically hidden window bars
    /// </summary>
    private void RestartIdle()
    {
        _idleTimer.Stop();
        _idleTimer.Start();
        if (_idleHidden)
        {
            _idleHidden = false;
            UpdateBarVisibility();
        }
    }

    /// <summary>
    /// Entry Delayed To: Report Hover
    /// </summary>
    private void OnEnterTimer(object? sender, EventArgs e)
    {
        _enterTimer.Stop();
        _service.SetPointerOver(true);
    }

    /// <summary>
    /// Leave delayed until: Report no longer hovers
    /// </summary>
    private void OnLeaveTimer(object? sender, EventArgs e)
    {
        _leaveTimer.Stop();
        if (_openMenuCount > 0 || IsEditingAddress)
        {
            return;
        }

        _service.SetPointerOver(false);
    }

    /// <summary>
    /// Mouse still: Automatically hide the window bar (except when the mouse is on the window bar or the menu is open)
    /// </summary>
    private void OnIdleTimer(object? sender, EventArgs e)
    {
        _idleTimer.Stop();
        if (_pointerOverBar || _openMenuCount > 0 || IsEditingAddress)
        {
            return;
        }

        _idleHidden = true;
        UpdateBarVisibility();
    }

    /// <summary>
    /// Window bar display conditions: The service is allowed, and the mouse is not still (always displayed in interactive mode, editing address, and menu opening)
    /// </summary>
    private void UpdateBarVisibility()
    {
        IsBarVisible = State.IsBarAllowed
                       && (!_idleHidden || _pointerOverBar || _openMenuCount > 0 || IsEditingAddress || State.IsInteraction);
    }

    /// <summary>
    /// Status changes: Synchronized window bar and hotkey feedback
    /// </summary>
    private void OnStatePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(GuideWindowState.IsBarAllowed):
            case nameof(GuideWindowState.IsInteraction):
                if (State.IsBarAllowed)
                {
                    _idleHidden = false;
                    _idleTimer.Stop();
                    _idleTimer.Start();
                }

                UpdateBarVisibility();
                break;
            case nameof(GuideWindowState.OsdSerial):
                _osdTimer.Stop();
                _osdTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(500, State.OsdDurationMs));
                IsOsdVisible = !string.IsNullOrEmpty(State.OsdText);
                _osdTimer.Start();
                break;
            case nameof(GuideWindowState.IsShown):
                if (!State.IsShown)
                {
                    _enterTimer.Stop();
                    _leaveTimer.Stop();
                    _openMenuCount = 0;
                    if (IsEditingAddress)
                    {
                        IsEditingAddress = false;
                    }
                }

                break;
        }
    }

    /// <summary>
    /// The hotkey feedback display time is up
    /// </summary>
    private void OnOsdTimer(object? sender, EventArgs e)
    {
        _osdTimer.Stop();
        IsOsdVisible = false;
    }

    /// <summary>
    /// Synchronize window bars when editing address status changes
    /// </summary>
    partial void OnIsEditingAddressChanged(bool value)
    {
        UpdateBarVisibility();
    }

    #endregion

    #region 地址框

    /// <summary>
    /// Start editing an address: Enter interactive mode to receive keyboard input
    /// </summary>
    [RelayCommand]
    private void BeginEditAddress()
    {
        AddressText = State.Url;
        _service.BeginInteraction();
        IsEditingAddress = true;
    }

    /// <summary>
    /// Open the contents of the address box
    /// </summary>
    [RelayCommand]
    private void CommitAddress()
    {
        var text = AddressText;
        IsEditingAddress = false;
        if (!string.IsNullOrWhiteSpace(text) && text.Trim() != State.Url)
        {
            _service.NavigateFromInput(text);
        }

        _service.EndInteraction();
    }

    /// <summary>
    /// Cancel address editing
    /// </summary>
    [RelayCommand]
    private void CancelEditAddress()
    {
        if (!IsEditingAddress)
        {
            return;
        }

        IsEditingAddress = false;
        _service.EndInteraction();
    }

    /// <summary>
    /// Paste link from clipboard and open
    /// </summary>
    [RelayCommand]
    private void PasteAndOpen()
    {
        _service.OpenFromClipboard();
    }

    /// <summary>
    /// Copy current URL
    /// </summary>
    [RelayCommand]
    private void CopyLink()
    {
        if (string.IsNullOrEmpty(State.Url))
        {
            return;
        }

        try
        {
            Clipboard.SetText(GuideLinkResolver.Normalize(State.Url));
            State.ShowOsd("Link copied");
        }
        catch (Exception)
        {
            State.ShowOsd("Copying failed, the clipboard is occupied by another program");
        }
    }

    /// <summary>
    /// Open the current URL with the system browser
    /// </summary>
    [RelayCommand]
    private void OpenInBrowser()
    {
        if (!Uri.TryCreate(State.Url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            return;
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception)
        {
            State.ShowOsd("Unable to open system browser");
        }
    }

    #endregion

    #region 播放与窗口命令

    /// <summary>Back</summary>
    [RelayCommand]
    private void GoBack() => _service.GoBack();

    /// <summary>Refresh</summary>
    [RelayCommand]
    private void Reload() => _service.Reload();

    /// <summary>Play or pause </summary>
    [RelayCommand]
    private void TogglePlay() => _service.TogglePlay();

    /// <summary>Select the double speed menu item </summary>
    [RelayCommand]
    private void SelectRate(GuideMenuOption? option)
    {
        if (option?.Value is double rate)
        {
            _service.SetRate(rate);
        }
    }

    /// <summary>Mute or unmute </summary>
    [RelayCommand]
    private void ToggleMute() => _service.ToggleMute();

    /// <summary>Subtitle floating window switch</summary>
    [RelayCommand]
    private void ToggleSubtitle() => _service.ToggleSubtitle();

    /// <summary>Immersion mode switch</summary>
    [RelayCommand]
    private void ToggleImmersive() => _service.ToggleImmersive();

    /// <summary>Previous episode</summary>
    [RelayCommand]
    private void PrevEpisode() => _service.SwitchEpisode(-1);

    /// <summary>Next episode</summary>
    [RelayCommand]
    private void NextEpisode() => _service.SwitchEpisode(1);

    /// <summary>Barrage switch</summary>
    [RelayCommand]
    private void ToggleDanmaku() => _service.ToggleDanmaku();

    /// <summary>Favorites or unfavorites</summary>
    [RelayCommand]
    private void ToggleFavorite() => _service.ToggleFavorite();

    /// <summary>Interactive mode switch</summary>
    [RelayCommand]
    private void ToggleInteraction() => _service.ToggleInteraction();

    /// <summary>Mouse penetration switch</summary>
    [RelayCommand]
    private void ToggleClickThrough() => _service.ToggleClickThrough();

    /// <summary>Always on top switch</summary>
    [RelayCommand]
    private void ToggleTopmost() => _service.ToggleTopmost();

    /// <summary>Smart Transparent Switch</summary>
    [RelayCommand]
    private void ToggleSmartFade() => Config.SmartFadeEnabled = !Config.SmartFadeEnabled;

    /// <summary>Hide small window</summary>
    [RelayCommand]
    private void HideWindow() => _service.Hide();

    /// <summary>Close small window</summary>
    [RelayCommand]
    private void CloseWindow() => _service.Close();

    /// <summary>Switch position mode, the parameter is FollowGame or Free</summary>
    [RelayCommand]
    private void SetPositionMode(string? mode)
    {
        if (Enum.TryParse<GuidePositionMode>(mode, out var value))
        {
            _service.SetPositionMode(value);
        }
    }

    /// <summary>Dock to a corner, the parameters are TopLeft, TopRight, BottomLeft or BottomRight</summary>
    [RelayCommand]
    private void Dock(string? anchor)
    {
        if (Enum.TryParse<GuideAnchor>(anchor, out var value))
        {
            _service.Dock(value);
        }
    }

    /// <summary>Select monitor menu item </summary>
    [RelayCommand]
    private void SelectMonitor(GuideMenuOption? option)
    {
        if (option?.Value is int index)
        {
            _service.MoveToMonitor(index);
        }
    }

    /// <summary>Select the web page zoom menu item </summary>
    [RelayCommand]
    private void SelectZoom(GuideMenuOption? option)
    {
        if (option?.Value is double factor)
        {
            _service.SetZoom(factor);
        }
    }

    /// <summary>Adjust the subtitle floating window position</summary>
    [RelayCommand]
    private void AdjustSubtitle()
    {
        if (!Config.SubtitleWindowEnabled)
        {
            Config.SubtitleWindowEnabled = true;
        }

        _service.BeginSubtitleAdjust();
    }

    /// <summary>Reload the webpage after exception</summary>
    [RelayCommand]
    private void ReloadAfterCrash() => _service.ReloadAfterCrash();

    /// <summary>
    /// Open the "Suspended Window" settings page of the BetterGI main interface
    /// </summary>
    [RelayCommand]
    private void OpenSettings()
    {
        var main = Application.Current.MainWindow;
        if (main is null)
        {
            return;
        }

        main.Show();
        if (main.WindowState == WindowState.Minimized)
        {
            main.WindowState = WindowState.Normal;
        }

        main.Activate();
        _navigationService.Navigate(typeof(GuideWindowSettingsPage));
    }

    /// <summary>
    /// Open a collection or watch a video from your history
    /// </summary>
    [RelayCommand]
    private void OpenLibraryItem(GuideMenuOption? option)
    {
        if (option?.Url is not { Length: > 0 } url)
        {
            return;
        }

        if (option.FavoriteId is { } id)
        {
            _library.MarkFavoriteOpened(id);
            _service.Open(new GuideOpenRequest(url, GuideOpenSource.Favorite));
            return;
        }

        _service.Open(new GuideOpenRequest(url, GuideOpenSource.History));
    }

    #endregion

    #region 菜单内容

    /// <summary>
    /// Before opening the multiplier menu: Generate options and mark the current multiplier
    /// </summary>
    [RelayCommand]
    private void PrepareRateMenu()
    {
        FillRateOptions();
        MenuOpened();
    }

    /// <summary>
    /// Before the collection menu is opened: read recent collections and viewing records
    /// </summary>
    [RelayCommand]
    private void PrepareLibraryMenu()
    {
        FillLibraryOptions();
        MenuOpened();
    }

    /// <summary>
    /// Before the "More" menu is opened: There are double speed and favorites in the retracted button. Both types of options must be prepared.
    /// </summary>
    [RelayCommand]
    private void PrepareOverflowMenu()
    {
        FillRateOptions();
        FillLibraryOptions();
        MenuOpened();
    }

    /// <summary>
    /// Generate multiple speed options and mark the current multiple speed
    /// </summary>
    private void FillRateOptions()
    {
        RateOptions.Clear();
        foreach (var rate in new[] { 0.5, 0.75, 1.0, 1.25, 1.5, 2.0, 3.0 })
        {
            RateOptions.Add(new GuideMenuOption($"{rate:0.##}x", SelectRateCommand, rate)
            {
                IsChecked = Math.Abs(State.PlaybackRate - rate) < 0.01,
            });
        }
    }

    /// <summary>
    /// Read recent favorites and viewing history
    /// </summary>
    private void FillLibraryOptions()
    {
        FavoriteOptions.Clear();
        foreach (var favorite in _library.GetFavorites().Take(10))
        {
            var record = _library.FindRecord(favorite.VideoKey);
            FavoriteOptions.Add(new GuideMenuOption(Trim(favorite.Title), OpenLibraryItemCommand, null)
            {
                Url = favorite.Url,
                FavoriteId = favorite.Id,
                Detail = DescribeProgress(record),
            });
        }

        if (FavoriteOptions.Count == 0)
        {
            FavoriteOptions.Add(new GuideMenuOption("There is no favorite yet, click ★ to favorite the current video", null, null) { IsEnabled = false });
        }

        HistoryOptions.Clear();
        foreach (var record in _library.GetHistory().Take(10))
        {
            HistoryOptions.Add(new GuideMenuOption(Trim(record.Title), OpenLibraryItemCommand, null)
            {
                Url = record.Url,
                Detail = DescribeProgress(record),
            });
        }

        if (HistoryOptions.Count == 0)
        {
            HistoryOptions.Add(new GuideMenuOption("No viewing record yet", null, null) { IsEnabled = false });
        }
    }

    /// <summary>
    /// Before settings menu opens: Display and web scaling options listed
    /// </summary>
    [RelayCommand]
    private void PrepareSettingsMenu()
    {
        MonitorOptions.Clear();
        var screens = FormsScreen.AllScreens;
        for (var i = 0; i < screens.Length; i++)
        {
            var screen = screens[i];
            var name = $"monitor{i + 1}（{screen.Bounds.Width}×{screen.Bounds.Height}{(screen.Primary ? ", main display" : string.Empty)}）";
            MonitorOptions.Add(new GuideMenuOption(name, SelectMonitorCommand, i));
        }

        ZoomOptions.Clear();
        foreach (var zoom in new[] { 0.67, 0.8, 0.9, 1.0, 1.1, 1.25 })
        {
            ZoomOptions.Add(new GuideMenuOption($"{Math.Round(zoom * 100)}%", SelectZoomCommand, zoom)
            {
                IsChecked = Math.Abs(Config.ZoomFactor - zoom) < 0.01,
            });
        }

        MenuOpened();
    }

    /// <summary>
    /// Progress description, such as "Saw 12:34 / 20:10" "Finished"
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

    /// <summary>
    /// Truncate overly long titles
    /// </summary>
    private static string Trim(string title) => title.Length > 36 ? title[..35] + "…" : title;

    #endregion
}

/// <summary>
/// An item in the small window menu. The command parameter is always the menu item itself, and the command reads the value from <see cref="Value"/>
/// </summary>
/// <param name="header">Display text</param>
/// <param name="command">Command executed when clicked</param>
/// <param name="value">The value of the option, such as double speed, monitor serial number </param>
public sealed class GuideMenuOption(string header, ICommand? command, object? value)
{
    /// <summary>Display text</summary>
    public string Header { get; } = header;

    /// <summary>Command executed when clicked</summary>
    public ICommand? Command { get; } = command;

    /// <summary>Option value </summary>
    public object? Value { get; } = value;

    /// <summary>Additional instructions, such as viewing progress</summary>
    public string Detail { get; init; } = string.Empty;

    /// <summary>Whether to display the check </summary>
    public bool IsChecked { get; init; }

    /// <summary>Is </summary> available?
    public bool IsEnabled { get; init; } = true;

    /// <summary>Favorite or viewing history URL</summary>
    public string? Url { get; init; }

    /// <summary>Collection ID, viewing record is null</summary>
    public string? FavoriteId { get; init; }

    /// <summary>Full text shown in the menu: instructions are appended when available</summary>
    public string DisplayText => string.IsNullOrEmpty(Detail) ? Header : $"{Header}　{Detail}";
}
