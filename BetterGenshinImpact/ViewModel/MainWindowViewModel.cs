using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.Core.Recognition.OCR;
using BetterGenshinImpact.Core.Recognition.ONNX;
using BetterGenshinImpact.Core.Script;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.UseRedeemCode;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.Model;
using BetterGenshinImpact.Pulonia.Remote;
using BetterGenshinImpact.Pulonia.Services;
using BetterGenshinImpact.Service.Interface;
using BetterGenshinImpact.View;
using BetterGenshinImpact.View.Pages;
using BetterGenshinImpact.View.Windows;
using BetterGenshinImpact.ViewModel.Pages;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DeviceId;
using Fischless.GameCapture;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BetterGenshinImpact.Infrastructure.Network;
using BetterGenshinImpact.Service.ChildSession;
using BetterGenshinImpact.Service.Guide;
using BetterGenshinImpact.Service.Instance;
using BetterGenshinImpact.ViewModel.Windows;
using Newtonsoft.Json;
using Wpf.Ui;
using Wpf.Ui.Controls;

using BetterGenshinImpact.Platform.Wine;

namespace BetterGenshinImpact.ViewModel;

public partial class MainWindowViewModel : ObservableObject, IViewModel, IDisposable
{
    private readonly ILogger<MainWindowViewModel> _logger;
    private readonly IConfigService _configService;
    private readonly INavigationService _navigationService;
    private readonly ChildSessionService _childSessionService;
    /// <summary>
    /// Give the current instance a consistent name, color, and icon across windows and trays.
    /// </summary>
    private readonly InstanceVisualIdentity _instanceVisualIdentity;
    /// <summary>
    /// Provides online sub-instance snapshots, status change notifications and window activation capabilities.
    /// </summary>
    private readonly InstanceService _instanceService;
    private readonly IInferenceModelDiagnostics _inferenceDiagnostics;
    private readonly InferenceRuntimeService _inferenceRuntime;
    /// <summary>
    /// The floating small window service asks whether to open the video link in the clipboard in the small window when the main window is activated.
    /// </summary>
    private readonly IGuideWindowService _guideWindowService;
    /// <summary>
    /// Clipboard video link that was asked last time, the same link is only asked once.
    /// </summary>
    private string? _lastGuideClipboardUrl;
    private bool _inferenceStartupHandled;
    /// <summary>
    /// Marks the ViewModel as released to prevent the exit phase from processing late instance events.
    /// </summary>
    private bool _disposed;
    /// <summary>The asynchronous save guard of normal shutdown is only released once to avoid recursive shutdown. </summary>
    private bool _questVoiceCloseApproved;
    /// <summary>Multiple shutdown requests share one emptying, and prompts will not pop up repeatedly. </summary>
    private bool _questVoiceClosePending;
    /// <summary>
    /// App title and version information without instance identity.
    /// </summary>
    public string Title => _instanceVisualIdentity.ApplicationTitle;

    /// <summary>
    /// The full title of the current instance as shown in the Windows title, taskbar, and Alt+Tab.
    /// </summary>
    public string WindowTitle => IsInstanceIdentityVisible
        ? _instanceVisualIdentity.WindowTitle
        : _instanceVisualIdentity.ApplicationTitle;

    /// <summary>
    /// Child instances always assume identity; the master instance only assumes identity when at least one child instance is online.
    /// </summary>
    public bool IsInstanceIdentityVisible =>
        !_instanceVisualIdentity.IsPrimary || HasConnectedChildInstances;

    /// <summary>
    /// The name of the current instance as displayed in the title bar label.
    /// </summary>
    public string InstanceTagText => _instanceVisualIdentity.DisplayName;

    /// <summary>
    /// A stable accent color brush for the current instance.
    /// </summary>
    public Brush InstanceAccentBrush => _instanceVisualIdentity.AccentBrush;

    /// <summary>
    /// The icon shared by the current instance in the window, title bar, and tray.
    /// </summary>
    public ImageSource InstanceIconSource => IsInstanceIdentityVisible
        ? _instanceVisualIdentity.IconSource
        : _instanceVisualIdentity.DefaultIconSource;

    /// <summary>
    /// The tray tooltip text for the current instance.
    /// </summary>
    public string TrayTooltipText => IsInstanceIdentityVisible
        ? _instanceVisualIdentity.TrayTooltipText
        : "BetterGI";

    public bool IsChildSessionInstance =>
        InstanceBootstrap.Current.Context.InstanceType == BetterGiInstanceType.ChildSession;

    [ObservableProperty] private bool _isVisible = true;

    /// <summary>
    /// Display items of all sub-instances currently connected to the main instance.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VisibleConnectedChildInstances))]
    [NotifyPropertyChangedFor(nameof(ConnectedInstanceOverflowCount))]
    [NotifyPropertyChangedFor(nameof(HasConnectedChildInstances))]
    [NotifyPropertyChangedFor(nameof(HasConnectedInstanceOverflow))]
    [NotifyPropertyChangedFor(nameof(IsInstanceIdentityVisible))]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    [NotifyPropertyChangedFor(nameof(InstanceIconSource))]
    [NotifyPropertyChangedFor(nameof(TrayTooltipText))]
    private IReadOnlyList<ConnectedInstanceItem> _connectedChildInstances = [];

    /// <summary>
    /// The first three online sub-instances are shown directly in the title bar.
    /// </summary>
    public IReadOnlyList<ConnectedInstanceItem> VisibleConnectedChildInstances =>
        ConnectedInstanceItem.GetVisibleItems(ConnectedChildInstances);

    /// <summary>
    /// The number of online child instances not shown directly in the title bar.
    /// </summary>
    public int ConnectedInstanceOverflowCount =>
        ConnectedInstanceItem.GetOverflowCount(ConnectedChildInstances);

    /// <summary>
    /// Whether there are currently online sub-instances that need to be displayed.
    /// </summary>
    public bool HasConnectedChildInstances => ConnectedChildInstances.Count > 0;

    /// <summary>
    /// Whether the current online sub-instance exceeds the upper limit of direct display of the title bar.
    /// </summary>
    public bool HasConnectedInstanceOverflow => ConnectedInstanceOverflowCount > 0;

    [ObservableProperty] private WindowState _windowState = WindowState.Normal;

    [ObservableProperty] private WindowBackdropType _currentBackdropType = WindowBackdropType.Auto;

    [ObservableProperty] private bool _isWin11Later = OsVersionHelper.IsWindows11_OrGreater;
    
    [ObservableProperty] private Brush _redeemCodeButtonForeground = Brushes.White;

    private string? _redeemCodeCnUpdateNewVersion;

    private string? _redeemCodeGlobalUpdateNewVersion;

    private CancellationTokenSource? _redeemCodeDismissCts;

    private FeedWindow? _feedWindow;

    private bool HasPendingRedeemCodeUpdate => _redeemCodeCnUpdateNewVersion != null || _redeemCodeGlobalUpdateNewVersion != null;

    [ObservableProperty] private bool _isRedeemCodeInfoBarOpen;

    /// <summary>
    /// Main window custom background image source, null means not loaded or failed to load
    /// </summary>
    [ObservableProperty] private ImageSource? _mainBackgroundSource;

    /// <summary>
    /// Whether the custom background image of the main window is visible (the switch is turned on and the image is loaded successfully)
    /// </summary>
    [ObservableProperty] private bool _isMainBackgroundVisible;

    partial void OnIsRedeemCodeInfoBarOpenChanged(bool value)
    {
        if (!value)
        {
            // Cancel the auto-disappear timer
            _redeemCodeDismissCts?.Cancel();
            _redeemCodeDismissCts?.Dispose();
            _redeemCodeDismissCts = null;
        }
    }

    private bool _firstActivated = true;

    public AllConfig Config { get; set; }

    /// <summary>
    /// Title Bar Download Center
    /// </summary>
    public DownloadCenterViewModel DownloadCenter { get; }

    public MainWindowViewModel(
        INavigationService navigationService,
        IConfigService configService,
        ChildSessionService childSessionService,
        InstanceService instanceService,
        InstanceVisualIdentity instanceVisualIdentity,
        IInferenceModelDiagnostics inferenceDiagnostics,
        InferenceRuntimeService inferenceRuntime,
        DownloadCenterViewModel downloadCenter,
        IGuideWindowService guideWindowService,
        IPuloniaAccountService puloniaAccounts,
        PuloniaRunOverview? puloniaRunOverview = null,
        PuloniaRunDispatcher? puloniaRunDispatcher = null)
    {
        DownloadCenter = downloadCenter;
        _guideWindowService = guideWindowService;
        _puloniaAccounts = puloniaAccounts;
        // The title bar sub-instance is running the plan, see MainWindowViewModel.Runs.cs
        _puloniaRunOverview = puloniaRunOverview;
        _puloniaRunDispatcher = puloniaRunDispatcher;
        _inferenceDiagnostics = inferenceDiagnostics;
        _inferenceRuntime = inferenceRuntime;
        _navigationService = navigationService;
        _configService = configService;
        _childSessionService = childSessionService;
        _instanceService = instanceService;
        _instanceVisualIdentity = instanceVisualIdentity;
        Config = _configService.Get();
        _logger = App.GetLogger<MainWindowViewModel>();
        // Subscribe to general configuration changes: After the background image path or switch is modified on the settings page, the main window background is refreshed in real time.
        Config.CommonConfig.PropertyChanged += OnCommonConfigPropertyChanged;
        LoadMainBackground();

        if (_instanceService.Context.IsRoot)
        {
            _instanceService.ConnectedInstancesChanged += OnConnectedInstancesChanged;
            InitializeChildInstanceRuns();
            RefreshConnectedChildInstances();
        }

        // Title bar Pulonia account logo and sub-instance account, see MainWindowViewModel.Accounts.cs
        InitializeAccountBadge();
    }

    /// <summary>
    /// Releases event subscriptions and cancelable resources held by the main window ViewModel.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Config.CommonConfig.PropertyChanged -= OnCommonConfigPropertyChanged;
        _instanceService.ConnectedInstancesChanged -= OnConnectedInstancesChanged;
        DisposeAccountBadge();
        DisposeChildInstanceRuns();
        _redeemCodeDismissCts?.Cancel();
        _redeemCodeDismissCts?.Dispose();
        _redeemCodeDismissCts = null;
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Refresh the title bar collection after switching instance connection changes back to the UI thread.
    /// </summary>
    private void OnConnectedInstancesChanged(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted)
        {
            return;
        }

        if (dispatcher.CheckAccess())
        {
            RefreshConnectedChildInstances();
            return;
        }

        _ = dispatcher.BeginInvoke(new Action(RefreshConnectedChildInstances));
    }

    /// <summary>
    /// Read a consistent snapshot from the instance service and generate a title bar display item.
    /// </summary>
    private void RefreshConnectedChildInstances()
    {
        if (_disposed || !_instanceService.Context.IsRoot)
        {
            return;
        }

        ConnectedChildInstances = ConnectedInstanceItem.CreateItems(
            _instanceService.GetConnectedChildInstances());
    }

    /// <summary>
    /// Opens the desktop clone container and evokes the specified child instance window.
    /// </summary>
    /// <param name="item">The online sub-instance display item clicked by the user. </param>
    [RelayCommand]
    private async Task ActivateConnectedInstanceAsync(ConnectedInstanceItem? item)
    {
        if (item is null)
        {
            return;
        }

        try
        {
            if (item.Endpoint.InstanceType == BetterGiInstanceType.ChildSession)
            {
                _childSessionService.ShowWindow();
            }

            await _instanceService.ActivateChildInstanceAsync(item.Endpoint);
        }
        catch (Exception exception) when (exception is InvalidOperationException
                                          or IOException
                                          or TimeoutException
                                          or OperationCanceledException)
        {
            _logger.LogWarning(exception, "Failed to evoke child instance: {Instance}", item.DisplayName);
            RefreshConnectedChildInstances();
            ThemedMessageBox.Warning(
                $"Unable to recall '{item.DisplayName}', the instance may be offline.",
                "Instance is unavailable");
        }
    }

    /// <summary>
    /// Request a graceful exit from the online child instance; the desktop clone will log out of the remote desktop session after closing BetterGI within it.
    /// </summary>
    /// <param name="item">Online sub-instance display items that the user chooses to close. </param>
    [RelayCommand]
    private async Task CloseConnectedInstanceAsync(ConnectedInstanceItem? item)
    {
        if (item is null)
        {
            return;
        }

        try
        {
            if (item.Endpoint.InstanceType == BetterGiInstanceType.ChildSession)
            {
                await CloseChildSessionInstanceAsync(item);
            }
            else
            {
                await _instanceService.CloseChildInstanceAsync(item.Endpoint);
            }
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Failed to close child instance: {Instance}", item.DisplayName);
            RefreshConnectedChildInstances();
            var action = item.Endpoint.InstanceType == BetterGiInstanceType.ChildSession
                ? "Close and log out"
                : "Close";
            ThemedMessageBox.Warning(
                $"Unable to {action}「{item.DisplayName}」: {exception.GetBaseException().Message}",
                "Instance is unavailable");
        }
    }

    /// <summary>
    /// First request BetterGI in the desktop clone to exit normally, then disconnect RDP, log out of the Child Session and hide the clone window.
    /// Even if BetterGI is offline, it will continue to log out of the session to ensure that "closing the instance" will not leave the remote desktop session behind.
    /// </summary>
    /// <param name="item">Desktop clone display items that need to be closed and logged out. </param>
    private async Task CloseChildSessionInstanceAsync(ConnectedInstanceItem item)
    {
        try
        {
            await _instanceService.CloseChildInstanceAsync(item.Endpoint);
        }
        catch (Exception exception)
        {
            // The child process may happen to exit first; logging out of the Session can still complete the final shutdown required by the user.
            _logger.LogWarning(
                exception,
                "Requesting desktop clone BetterGI to exit normally failed and will continue to log out the session: {Instance}",
                item.DisplayName);
        }

        await _childSessionService.LogoffAndHideAsync(
            checked((uint)item.Endpoint.WindowsSessionId));
    }

    private void OnCommonConfigPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Only reload when the background image-related configuration changes to avoid irrelevant configuration changes triggering image IO
        if (e.PropertyName is nameof(CommonConfig.MainBackgroundImagePath)
            or nameof(CommonConfig.MainBackgroundEnabled))
        {
            LoadMainBackground();
        }
    }

    /// <summary>
    /// Load a custom background image for the main window.
    /// Use CacheOption.OnLoad to read into memory immediately without locking image files, making it convenient for users to replace or delete images at any time.
    /// When loading fails (the file is deleted/formatted), it will be silently downgraded to a hidden background without pop-up windows interrupting the user.
    /// </summary>
    private void LoadMainBackground()
    {
        ImageSource? source = null;
        var path = Config.CommonConfig.MainBackgroundImagePath;
        if (Config.CommonConfig.MainBackgroundEnabled && !string.IsNullOrWhiteSpace(path) && File.Exists(path))
        {
            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                bitmap.UriSource = new Uri(path, UriKind.Absolute);
                // Taking the width of the virtual screen (total range of multiple monitors) as the upper limit of decoding:
                // The background will fill the entire screen at most, and no matter how high the resolution is, there will be nowhere to display it.
                // Limiting the decoding size avoids overly large photo sync decoding card UIs and taking up hundreds of MB of memory;
                // DecodePixelWidth will not enlarge small images (images smaller than this width will be decoded at their original size)
                bitmap.DecodePixelWidth = (int)SystemParameters.VirtualScreenWidth;
                bitmap.EndInit();
                bitmap.Freeze();
                source = bitmap;
            }
            catch (Exception ex)
            {
                _logger.LogWarning($"Failed to load main window background image: {path}, {ex.Message}");
            }
        }

        MainBackgroundSource = source;
        IsMainBackgroundVisible = source != null;
    }

    [RelayCommand]
    private async Task OnActivated()
    {
        // The account settings modified by other instances do not go through IPC, and the title bar account is re-read when the window is activated.
        _ = RefreshAccountBadgeAsync();

        // Not processed on first activation
        if (_firstActivated)
        {
            _firstActivated = false;
            return;
        }

        // Get the clipboard content during activation for script import, automatic redemption of redemption codes, etc.
        try
        {
            if (Clipboard.ContainsText())
            {
                string clipboardText = Clipboard.GetText();

                if (string.IsNullOrEmpty(clipboardText)
                    || clipboardText.Length > 1000)
                {
                    return;
                }


                // 1. Import script
                await ScriptRepoUpdater.Instance.ImportScriptFromClipboard(clipboardText);
                // 2. Automatic redemption code
                await RedeemCodeManager.ImportFromClipboard(clipboardText);
                // 3. Station B video link: Ask whether to open it in a floating window
                await PromptOpenGuideFromClipboardAsync(clipboardText);
            }
        }
        catch
        {
            // Ignore the exception, probably because you don't have permission to access the clipboard
        }
    }

    /// <summary>
    /// When there is a video link from Station B in the clipboard, you will be asked whether to open it in the floating small window; you will only be asked once for the same link and will not be asked when the video is being played in the small window.
    /// </summary>
    private async Task PromptOpenGuideFromClipboardAsync(string clipboardText)
    {
        if (!_guideWindowService.IsAvailable || !_guideWindowService.Config.ClipboardPromptEnabled)
        {
            return;
        }

        if (!GuideLinkResolver.TryResolve(clipboardText, allowAnyUrl: false, out var link)
            || string.Equals(link.Url, _lastGuideClipboardUrl, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _lastGuideClipboardUrl = link.Url;
        var videoKey = GuideLinkResolver.GetVideoKey(link.Url);
        var state = _guideWindowService.State;
        if (videoKey is not null && state.IsOpen && videoKey == GuideLinkResolver.GetVideoKey(state.Url))
        {
            return;
        }

        var result = await ThemedMessageBox.QuestionAsync(
            $"There is a video link to Station B in the clipboard: \n{link.Url}\n\nDo you want to open it in a small floating window? \n\nYou can turn off this prompt on the 'Suspended Window' settings page.",
            "floating window");
        if (result == System.Windows.MessageBoxResult.Yes)
        {
            _guideWindowService.Open(new GuideOpenRequest(link.Url, GuideOpenSource.Clipboard));
        }
    }

    [RelayCommand]
    private void OnHide()
    {
        IsVisible = false;
    }

    [RelayCommand]
    private void OnSwitchBackdrop()
    {
        // Versions below Windows 11_22523 support basic light and dark theme switching, and above versions also support Mica/Acrylic theme switching.
        if (!OsVersionHelper.IsWindows11_22523_OrGreater)
        {
            Config.CommonConfig.CurrentThemeType = Config.CommonConfig.CurrentThemeType switch
            {
                ThemeType.DarkNone => ThemeType.LightNone,
                ThemeType.LightNone => ThemeType.DarkNone,
                _ => ThemeType.DarkNone
            };
        }
        else
        {
            Config.CommonConfig.CurrentThemeType = Config.CommonConfig.CurrentThemeType switch
            {
                ThemeType.DarkMica => ThemeType.DarkAcrylic,
                ThemeType.DarkAcrylic => ThemeType.LightMica,
                ThemeType.LightMica => ThemeType.LightAcrylic,
                ThemeType.LightAcrylic => ThemeType.DarkMica,
                _ => ThemeType.DarkMica
            };
        }

        ApplyTheme(Config.CommonConfig.CurrentThemeType);
        _configService.Save();
    }

    private void ApplyTheme(ThemeType themeType)
    {
        var originalThemeType = themeType;

        // Set application theme (Dark/Light) and background effect type (Mica/Acrylic/None) based on theme type
        if (!OsVersionHelper.IsWindows11_22523_OrGreater)
        {
            // Versions below 22523 only support switching between dark and light colors, and the background material is corrected to be solid color.
            if (themeType == ThemeType.DarkMica || themeType == ThemeType.DarkAcrylic)
            {
                themeType = ThemeType.DarkNone;
            }
            else if (themeType == ThemeType.LightMica || themeType == ThemeType.LightAcrylic)
            {
                themeType = ThemeType.LightNone;
            }
        }

        // If the theme type is corrected, update the configuration and save it
        if (themeType != originalThemeType)
        {
            Config.CommonConfig.CurrentThemeType = themeType;
            _configService.Save();
            _logger.LogInformation($"The theme type has been corrected from {originalThemeType} to {themeType} because the current system does not support this theme effect");
        }

        if (WinePlatformAddon.IsRunningOnWine)
        {
            // Theme is not applied under the Wine platform
            _logger.LogInformation("Detected running on Wine platform, skipping theme application");
            return;
        }

        switch (themeType)
        {
            case ThemeType.DarkNone:
                Wpf.Ui.Appearance.ApplicationThemeManager.Apply(Wpf.Ui.Appearance.ApplicationTheme.Dark);
                CurrentBackdropType = WindowBackdropType.None;
                break;
            case ThemeType.DarkMica:
                Wpf.Ui.Appearance.ApplicationThemeManager.Apply(Wpf.Ui.Appearance.ApplicationTheme.Dark);
                CurrentBackdropType = WindowBackdropType.Mica;
                break;
            case ThemeType.DarkAcrylic:
                Wpf.Ui.Appearance.ApplicationThemeManager.Apply(Wpf.Ui.Appearance.ApplicationTheme.Dark);
                CurrentBackdropType = WindowBackdropType.Acrylic;
                break;
            case ThemeType.LightNone:
                Wpf.Ui.Appearance.ApplicationThemeManager.Apply(Wpf.Ui.Appearance.ApplicationTheme.Light);
                CurrentBackdropType = WindowBackdropType.None;
                break;
            case ThemeType.LightMica:
                Wpf.Ui.Appearance.ApplicationThemeManager.Apply(Wpf.Ui.Appearance.ApplicationTheme.Light);
                CurrentBackdropType = WindowBackdropType.Mica;
                break;
            case ThemeType.LightAcrylic:
                Wpf.Ui.Appearance.ApplicationThemeManager.Apply(Wpf.Ui.Appearance.ApplicationTheme.Light);
                CurrentBackdropType = WindowBackdropType.Acrylic;
                break;
        }

        Wpf.Ui.Violeta.Appearance.SystemMenuThemeManager.Apply(
            themeType is ThemeType.DarkNone or ThemeType.DarkMica or ThemeType.DarkAcrylic
                ? Wpf.Ui.Violeta.Appearance.SystemMenuTheme.Dark
                : Wpf.Ui.Violeta.Appearance.SystemMenuTheme.Light);

        // Immediately apply the theme to the current window
        if (Application.Current.MainWindow != null)
        {
            WindowHelper.ApplyThemeToWindow(Application.Current.MainWindow, themeType);
        }

        // Update the default foreground color of the redemption code button based on the current theme (if the highlight is not updated)
        if (!HasPendingRedeemCodeUpdate)
        {
            UpdateRedeemCodeButtonDefaultForeground();
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task OnClosingAsync(CancelEventArgs e)
    {
        // "Close to Tray" only hides the current instance and should not prevent the window from being hidden because other instances are still running.
        if (Config.CommonConfig.ExitToTray)
        {
            e.Cancel = true;
            OnHide();
            return;
        }

        // The sub-instance is only responsible for its own life cycle; only the sharing capabilities provided by the main instance need to be protected when it exits.
        // The WebView2 instance relies on the main instance to provide IPC services. You should close the web version instance first and then exit the main instance.
        if (_instanceVisualIdentity.IsPrimary && _instanceService.HasConnectedWebViewInstance())
        {
            e.Cancel = true;
            ThemedMessageBox.Warning(
                "WebView2 Yuanyuanshin instances are still running. Please close all WebView2 instances first and then close the main window.",
                "WebView2 instance is not closed");
            return;
        }

        if (_instanceVisualIdentity.IsPrimary && _childSessionService.HasActiveChildSession())
        {
            e.Cancel = true;
            ThemedMessageBox.Warning(
                "The desktop clone is still running. Please close the desktop clone first and then close the main window.",
                "The desktop clone is not closed");
            return;
        }

        if (_questVoiceCloseApproved) return;
        e.Cancel = true;
        if (_questVoiceClosePending) return;
        _questVoiceClosePending = true;
        try
        {
            if (!await QuestVoiceSettingsExitGuard.PrepareAsync()) return;
            // Confirm to exit when downloading is in progress, and the downloaded part will be retained for next resumption.
            // Confirm after the dubbing draft is successfully saved to avoid failing to save but retaining the download and exit authorization.
            if (!DownloadCenter.ConfirmExit()) return;
            _questVoiceCloseApproved = true;
            Application.Current.MainWindow.Close();
        }
        finally { _questVoiceClosePending = false; }
    }

    [RelayCommand]
    private void OnOpenFeed()
    {
        if (HasPendingRedeemCodeUpdate)
        {
            if (_redeemCodeCnUpdateNewVersion != null)
            {
                Config.CommonConfig.RedeemCodeFeedsUpdateVersion = _redeemCodeCnUpdateNewVersion;
                _redeemCodeCnUpdateNewVersion = null;
            }

            if (_redeemCodeGlobalUpdateNewVersion != null)
            {
                Config.CommonConfig.RedeemCodeGlobalFeedsUpdateVersion = _redeemCodeGlobalUpdateNewVersion;
                _redeemCodeGlobalUpdateNewVersion = null;
            }

            // Reset to the default foreground color of the theme to avoid appearing white in light themes
            UpdateRedeemCodeButtonDefaultForeground();
        }

        // Close notification card
        IsRedeemCodeInfoBarOpen = false;

        // Reuse the opened redemption code window and then create a new instance after closing it.
        if (_feedWindow == null)
        {
            _feedWindow = new FeedWindow(new FeedWindowViewModel());
            _feedWindow.Closed += (_, _) => _feedWindow = null;
        }

        _feedWindow.Show();
        if (_feedWindow.WindowState == WindowState.Minimized)
        {
            _feedWindow.WindowState = WindowState.Normal;
        }

        _feedWindow.Activate();
    }

    [RelayCommand]
    private void OnDismissRedeemCode()
    {
        // Only close the notification card and mark it as read, do not open the window
        IsRedeemCodeInfoBarOpen = false;
    }

    private async Task AutoDismissRedeemCodeCardAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(20), ct);
            if (IsRedeemCodeInfoBarOpen)
            {
                IsRedeemCodeInfoBarOpen = false;
            }
        }
        catch (OperationCanceledException)
        {
            // The timer was canceled (the user closed the card manually), no processing required
        }
    }

    [RelayCommand]
    private async Task OnLoaded()
    {

        // Apply last saved theme
        ApplyTheme(Config.CommonConfig.CurrentThemeType);

        // The non-master instance only applies its own window theme; subsequent startup operations such as migration and checking for updates are uniformly performed by the master instance.
        if (!InstanceBootstrap.Current.Context.IsRoot)
        {
            return;
        }

        // Has the version been run?
        if (Config.CommonConfig.RunForVersion != Global.Version)
        {
            ModifyFolderSecurity();

            // The main program only has PP-OCRv6 built-in, which is used by default. There is no need to force switching the OCR model when upgrading.

            Config.CommonConfig.RunForVersion = Global.Version;
        }

        // Friendly verification is only performed after the user applies new settings, no ancient tree warm-up or speed check is performed on daily startup.
        await ValidateInferenceAsync();
        if (_inferenceRuntime.IsStopping) return;

        // Warm up OCR
        await OcrPreheating();

        if (CommandLineOptions.Instance.HasTaskArgs)
        {
            return;
        }

        // Automatically handle directory configuration
        await Patch1();

        // Delete redundant feature points
        Patch2();

        // Turn off layout editing mode on startup
        if (Config.MaskWindowConfig.OverlayLayoutEditEnabled)
        {
            Config.MaskWindowConfig.OverlayLayoutEditEnabled = false;
        }

        // first run
        if (Config.CommonConfig.IsFirstRun)
        {
            // Automatically initialize key bindings
            // InitKeyBinding();
            Config.AutoFightConfig.TeamNames = ""; // This configuration will be useless in the future
            Config.CommonConfig.IsFirstRun = false;
        }

        OnceRun();

        // Check for Updates
        await App.GetService<IUpdateService>()!.CheckUpdateAsync(new UpdateOption());
        
        // Check for redemption code updates
        await CheckRedeemCodeFeedsUpdateAsync();

        //  The BitBlt screenshot method is not available under Win11, and Genshin Impact’s window optimization needs to be turned off.
        WindowedOptimizationRegistryHelper.DisableIfEnabled(Config, _logger, Config.GenshinStartConfig.InstallPath);

        // Update Repo
        // ScriptRepoUpdater.Instance.AutoUpdate();

        // Prompt the last unrestored script data backup (the backup will be retained in case of update interruption, etc.) without blocking the subsequent startup process.
        _ = PromptUnrestoredScriptBackupsAsync();

        // Automatically updating subscribed scripts will update the warehouse first; it will wait for this update to be completed before starting the task.
        ScriptRepoUpdater.Instance.StartAutoUpdate();

        // The temporary directory is cleaned up by ITempFileService when it exits, and the directory left by the abnormal end is recycled at startup.
    }

    /// <summary>
    /// When a backup of script data left before this startup that has not yet been restored is found, the user is prompted and the backup directory can be opened.
    /// </summary>
    private async Task PromptUnrestoredScriptBackupsAsync()
    {
        try
        {
            var backups = ScriptRepoUpdater.FindUnrestoredBackups(InstanceBootstrap.Current.Context.StartedAt);
            if (backups.Count == 0)
            {
                return;
            }

            var backupPath = ScriptRepoUpdater.ScriptUpdateBackupPath;
            _logger.LogWarning("Found {Count} unrestored script data backups: {Path}", backups.Count, backupPath);
            var result = await ThemedMessageBox.WarningAsync(
                $"Found {backups.Count} unrestored script data backups. \n" +
                "It's possible that the last subscription script update was interrupted, or that the new version of the script no longer retains these files. \n\n" +
                $"The backup is located at: {backupPath}\n" +
                "Delete the directory after confirming that it is no longer needed and you will no longer be prompted. \n\nDo you want to open the backup directory?",
                "Script data backup",
                System.Windows.MessageBoxButton.YesNo);
            if (result == System.Windows.MessageBoxResult.Yes)
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{backupPath}\"") { UseShellExecute = true });
            }
        }
        catch (Exception e)
        {
            _logger.LogWarning(e, "Check script data backup failed");
        }
    }

    private void ModifyFolderSecurity()
    {
        // Check if the program is located on the C drive
        if (Global.StartUpPath.StartsWith(@"C:", StringComparison.OrdinalIgnoreCase))
        {
            // Modify folder permissions
            SecurityControlHelper.AllowFullFolderSecurity(Global.StartUpPath);
        }
    }

    /*
    private void InitKeyBinding()
    {
        try
        {
            var kbVm = App.GetService<KeyBindingsSettingsPageViewModel>();
            if (kbVm != null)
            {
                kbVm.FetchFromRegistryCommand.Execute(null);
            }
        }
        catch (Exception e)
        {
            _logger.LogError("Automatic initialization key binding exception during first run:" + e.Source + "\r\n--" + Environment.NewLine + e.StackTrace + "\r\n---" + Environment.NewLine + e.Message);

            await ThemedMessageBox.ErrorAsync("An exception occurred when reading the Genshin Impact key and setting the key binding data: " + e.Message + ", you can set it manually later");
        }
    }
    */

    /**
     * Handling different installation directories
     * There may be BetterGI files in the current directory and need to be moved to a new directory.
     */
    private async Task Patch1()
    {
        var embeddedPath = Global.Absolute("BetterGI");
        var embeddedUserPath = Global.Absolute("BetterGI/User");
        var exePath = Global.Absolute("BetterGI/BetterGI.exe");
        if (Directory.Exists(embeddedPath)
            && File.Exists(exePath)
            && Directory.Exists(embeddedUserPath)
           )
        {
            var fileVersionInfo = FileVersionInfo.GetVersionInfo(exePath);
            // Only lower versions need to be migrated
            if (fileVersionInfo.FileVersion != null && !Global.IsNewVersion(fileVersionInfo.FileVersion))
            {
                var res = await ThemedMessageBox.ShowAsync("Old BetterGI configuration detected, migrate the configuration and clean the old directory?", "BetterGI",
                    System.Windows.MessageBoxButton.YesNo, ThemedMessageBox.MessageBoxIcon.Question);
                if (res == System.Windows.MessageBoxResult.Yes)
                {
                    // Migrate the configuration, copy the entire directory and overwrite it
                    DirectoryHelper.CopyDirectory(embeddedUserPath, Global.Absolute("User"));
                    // delete old directory
                    DirectoryHelper.DeleteReadOnlyDirectory(embeddedPath);
                    await ThemedMessageBox.InformationAsync("If the configuration is migrated successfully, the software will automatically exit. Please restart BetterGI manually!");
                    Application.Current.Shutdown();
                }
            }
        }
    }

    /**
     * Starting from version 0.45
     * Storage format changes for map features
     */
    private void Patch2()
    {
        List<string> files =
        [
            Global.Absolute(@"Assets\Map\mainMap256Block_SIFT.kp"),
            Global.Absolute(@"Assets\Map\mainMap256Block_SIFT.mat"),
            Global.Absolute(@"Assets\Map\mainMap2048Block_SIFT.kp"),
            Global.Absolute(@"Assets\Map\mainMap2048Block_SIFT.mat"),
            Global.Absolute(@"Assets\Map\Teyvat\map_info.json"),
        ];

        // Loop delete
        foreach (var file in files.Where(File.Exists))
        {
            File.Delete(file);
        }
    }

    private async Task ValidateInferenceAsync()
    {
        if (_inferenceStartupHandled || !InstanceBootstrap.Current.Context.IsRoot) return;
        _inferenceStartupHandled = true;
        try
        {
            await _inferenceRuntime.ValidatePendingAsync();
            if (!_inferenceRuntime.IsStopping && !string.IsNullOrWhiteSpace(_inferenceRuntime.StartupMessage))
                await ThemedMessageBox.WarningAsync(_inferenceRuntime.StartupMessage);
        }
        catch (Exception e)
        {
            // This is a friendly reminder after the main window loads, and exceptions to the verification process should not prevent continued use of the software.
            _logger.LogWarning(e, "Inference engine startup verification not completed");
            if (!_inferenceRuntime.IsStopping)
                await ThemedMessageBox.WarningAsync("Inference engine validation failed to complete properly. \r\n\r\n" +
                                                    "The software can continue to be used; detailed errors have been written to the log. Please recheck in the 'Hardware Acceleration Settings' on the homepage and try again.");
        }
    }

    private async Task OcrPreheating()
    {
        try
        {
            await Task.Run(async () =>
            {
                try
                {
                    // Now OCR will read the settings by itself when creating it.
                    // string gameCultureInfoName = Config.OtherConfig.GameCultureInfoName;
                    // await OcrFactory.ChangeCulture(gameCultureInfoName);
                    await _inferenceDiagnostics.PreheatOcrAsync();
                }
                catch (Exception e)
                {
                    Console.WriteLine(e);
                    _logger.LogError("PaddleOcr预热异常，解决方案：【https://www.bettergi.com/faq.html】\r\n" + e.Source + "\r\n--" +
                                     Environment.NewLine + e.StackTrace + "\r\n---" + Environment.NewLine + e.Message);
                    var innerException = e.InnerException;
                    if (innerException != null)
                    {
                        _logger.LogError("PaddleOcr预热内部异常，解决方案：【https://www.bettergi.com/faq.html】\r\n" +
                                         innerException.Source + "\r\n--" + Environment.NewLine +
                                         innerException.StackTrace + "\r\n---" + Environment.NewLine +
                                         innerException.Message);
                        throw innerException;
                    }
                    else
                    {
                        throw;
                    }
                }
            });
        }
        catch (OperationCanceledException) when (_inferenceRuntime.IsStopping) { }
        catch (Exception e)
        {
            if (_inferenceRuntime.IsStopping) return;
            ThemedMessageBox.Warning("PaddleOcr预热失败，解决方案：【https://www.bettergi.com/faq.html】   \r\n" + e.Source + "\r\n--" +
                               Environment.NewLine + e.StackTrace + "\r\n---" + Environment.NewLine + e.Message);
            Process.Start(
                new ProcessStartInfo(
                        "https://www.bettergi.com/faq.html#%E2%9D%93-%E6%8F%90%E7%A4%BA-paddleocr-%E9%A2%84%E7%83%AD%E5%A4%B1%E8%B4%A5-%E5%BA%94%E8%AF%A5%E5%A6%82%E4%BD%95%E8%A7%A3%E5%86%B3")
                { UseShellExecute = true });
        }
    }

    private void OnceRun()
    {
        string deviceId = DeviceIdHelper.DeviceId;
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            deviceId = "default"; // If obtaining the device ID fails, use the default value
        }

        // Runs only once per device | Crashes on Wine
        if (!Config.CommonConfig.OnceHadRunDeviceIdList.Contains(deviceId) && !WinePlatformAddon.IsRunningOnWine)
        {
            WelcomeDialog prompt = new WelcomeDialog
            {
                Owner = Application.Current.MainWindow
            };
            prompt.ShowDialog();
            prompt.Focus();

            Config.CommonConfig.OnceHadRunDeviceIdList.Add(deviceId);
            _configService.Save();
        }
    }
    
    private async Task CheckRedeemCodeFeedsUpdateAsync()
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Get, FeedWindowViewModel.CodesJsonUrl);
            var response = await App.GetService<IHttpClientFactory>()!.CreateClient(HttpClientNames.Default).SendAsync(request);
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadAsStringAsync();
            var items = JsonConvert.DeserializeObject<List<FeedItem>>(json) ?? [];
            var (cnFeeds, globalFeeds) = FeedWindowViewModel.SplitByServer(items);

            var hasUpdate = false;
            var cnVersion = FeedWindowViewModel.GetFeedVersion(cnFeeds);
            if (Config.CommonConfig.RedeemCodeCnFeedsNotificationEnabled
                && !string.IsNullOrEmpty(cnVersion)
                && cnVersion != Config.CommonConfig.RedeemCodeFeedsUpdateVersion)
            {
                _redeemCodeCnUpdateNewVersion = cnVersion;
                hasUpdate = true;
            }

            var globalVersion = FeedWindowViewModel.GetFeedVersion(globalFeeds);
            if (Config.CommonConfig.RedeemCodeGlobalFeedsNotificationEnabled
                && !string.IsNullOrEmpty(globalVersion)
                && globalVersion != Config.CommonConfig.RedeemCodeGlobalFeedsUpdateVersion)
            {
                _redeemCodeGlobalUpdateNewVersion = globalVersion;
                hasUpdate = true;
            }

            if (hasUpdate)
            {
                RedeemCodeButtonForeground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1E9BFA"));
                // Show notification card
                IsRedeemCodeInfoBarOpen = true;
                // Cancel old timer and start new auto-disappear timer
                _redeemCodeDismissCts?.Cancel();
                _redeemCodeDismissCts?.Dispose();
                _redeemCodeDismissCts = new CancellationTokenSource();
                _ = AutoDismissRedeemCodeCardAsync(_redeemCodeDismissCts.Token);
            }
            
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, $"Check whether there is an update failure in obtaining the redemption code.");
        }
    }

    // Update the default foreground color of the redemption code button under the current theme
    private void UpdateRedeemCodeButtonDefaultForeground()
    {
        try
        {
            var brush = Application.Current.TryFindResource("TextFillColorPrimaryBrush") as Brush;
            if (brush != null)
            {
                RedeemCodeButtonForeground = brush;
                return;
            }
        }
        catch
        {
            // Ignore resource search exceptions and use fallback logic
        }

        // Fallback: Use black/white based on current theme type
        var isLightTheme = Config.CommonConfig.CurrentThemeType == ThemeType.LightNone
                           || Config.CommonConfig.CurrentThemeType == ThemeType.LightMica
                           || Config.CommonConfig.CurrentThemeType == ThemeType.LightAcrylic;
        RedeemCodeButtonForeground = isLightTheme ? Brushes.Black : Brushes.White;
    }
}
