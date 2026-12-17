using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Service.Interface;
using BetterGenshinImpact.View.Controls.Webview;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using BetterGenshinImpact.Model;
using BetterGenshinImpact.Service.ChildSession;
using BetterGenshinImpact.Service.Guide;
using BetterGenshinImpact.Service.Instance;
using BetterGenshinImpact.View.Pages;
using BetterGenshinImpact.View.Windows;
using BetterGenshinImpact.ViewModel.Pages;
using System.ComponentModel;
using Vanara.PInvoke;
using Wpf.Ui;

namespace BetterGenshinImpact.ViewModel;

public partial class NotifyIconViewModel : ObservableObject, IDisposable
{
    private readonly ChildSessionService _childSessionService;
    /// <summary>
    /// Provide the instance name, role, and accent color for the current tray entry.
    /// </summary>
    private readonly InstanceVisualIdentity _instanceVisualIdentity;
    /// <summary>
    /// Provides the status of the WebView2 child instances currently connected to the master instance.
    /// </summary>
    private readonly InstanceService _instanceService;
    /// <summary>
    /// Check whether there is a download in progress before exiting.
    /// </summary>
    private readonly DownloadCenterViewModel _downloadCenter;
    /// <summary>
    /// A floating window service, the tray menu provides show/hide, restore and open clipboard links.
    /// </summary>
    private readonly IGuideWindowService _guideWindowService;
    /// <summary>
    /// Main window navigation, used to open the floating window settings page.
    /// </summary>
    private readonly INavigationService _navigationService;
    /// <summary>
    /// Marks the ViewModel as released to prevent the exit phase from processing late instance events.
    /// </summary>
    private bool _disposed;

    /// <summary>
    /// Child instances always assume identity; the master instance only assumes identity when at least one child instance is online.
    /// </summary>
    [ObservableProperty]
    private bool _isInstanceIdentityVisible;

    /// <summary>
    /// Whether the current tray menu can display the main instance-specific maintenance and instance management entrance.
    /// </summary>
    public bool IsPrimaryInstance => _instanceVisualIdentity.IsPrimary;

    /// <summary>
    /// The name of the current instance displayed at the top of the tray menu.
    /// </summary>
    public string InstanceDisplayName => _instanceVisualIdentity.DisplayName;

    /// <summary>
    /// Explicitly scope the exit action based on the instance role.
    /// </summary>
    public string ExitMenuText => _instanceVisualIdentity.IsPrimary ? "Exit BetterGI" : "Exit this instance";

    /// <summary>
    /// The accent color brush used by the current instance in the tray menu.
    /// </summary>
    public Brush InstanceAccentBrush => _instanceVisualIdentity.AccentBrush;

    /// <summary>
    /// Whether the tray menu displays the floating window entrance (only available in the main instance).
    /// </summary>
    public bool IsGuideWindowAvailable => _guideWindowService.IsAvailable;

    /// <summary>
    /// The floating small window displays/hides the text of the menu item, which changes with the current state of the small window.
    /// </summary>
    public string GuideToggleText => _guideWindowService.State.IsShown ? "Hide floating window" : "Show floating window";

    public NotifyIconViewModel(
        ChildSessionService childSessionService,
        InstanceService instanceService,
        InstanceVisualIdentity instanceVisualIdentity,
        DownloadCenterViewModel downloadCenter,
        IGuideWindowService guideWindowService,
        INavigationService navigationService)
    {
        _downloadCenter = downloadCenter;
        _childSessionService = childSessionService;
        _instanceService = instanceService;
        _instanceVisualIdentity = instanceVisualIdentity;
        _guideWindowService = guideWindowService;
        _navigationService = navigationService;
        IsInstanceIdentityVisible = !instanceVisualIdentity.IsPrimary
                                    || instanceService.GetConnectedChildInstances().Length > 0;

        if (instanceVisualIdentity.IsPrimary)
        {
            _instanceService.ConnectedInstancesChanged += OnConnectedInstancesChanged;
        }

        // Refresh the tray menu text when the small window display status changes
        _guideWindowService.State.PropertyChanged += OnGuideStateChanged;
    }

    /// <summary>
    /// Releases the instance status event subscription held by the master instance tray menu.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _instanceService.ConnectedInstancesChanged -= OnConnectedInstancesChanged;
        _guideWindowService.State.PropertyChanged -= OnGuideStateChanged;
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Notify the tray menu text update when the small window display status changes (the status is only written in the interface thread).
    /// </summary>
    private void OnGuideStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GuideWindowState.IsShown))
        {
            OnPropertyChanged(nameof(GuideToggleText));
        }
    }

    /// <summary>
    /// Refresh the primary instance identity entry in the tray menu after an instance connection change.
    /// </summary>
    private void OnConnectedInstancesChanged(object? sender, EventArgs e)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (_disposed || dispatcher is null || dispatcher.HasShutdownStarted)
        {
            return;
        }

        if (dispatcher.CheckAccess())
        {
            RefreshInstanceIdentityVisibility();
            return;
        }

        _ = dispatcher.BeginInvoke(new Action(RefreshInstanceIdentityVisibility));
    }

    /// <summary>
    /// Refresh the identity portal visibility based on the master instance's current child instance connection snapshot.
    /// </summary>
    private void RefreshInstanceIdentityVisibility()
    {
        if (!_disposed)
        {
            IsInstanceIdentityVisible = _instanceService.GetConnectedChildInstances().Length > 0;
        }
    }

    [RelayCommand]
    private void OpenChildSessionWindow()
    {
        _childSessionService.ShowWindow();
    }

    /// <summary>
    /// Show or hide the floating small window and open it when it is not open.
    /// </summary>
    [RelayCommand]
    private void ToggleGuideWindow() => _guideWindowService.ToggleVisible();

    /// <summary>
    /// Restore small windows with one click: turn off mouse penetration, set opacity to 100% and move back to visible position.
    /// </summary>
    [RelayCommand]
    private void RestoreGuideWindow() => _guideWindowService.RestoreEmergency();

    /// <summary>
    /// Open the video link in the clipboard in a small window.
    /// </summary>
    [RelayCommand]
    private void OpenGuideFromClipboard() => _guideWindowService.OpenFromClipboard();

    /// <summary>
    /// Display the main window and open the floating window settings page.
    /// </summary>
    [RelayCommand]
    private void OpenGuideSettings()
    {
        var main = Application.Current.MainWindow;
        if (main is null)
        {
            return;
        }

        main.Show();
        WindowBacktray.Show(main);
        main.Activate();
        _navigationService.Navigate(typeof(GuideWindowSettingsPage));
    }

    [RelayCommand]
    public void ShowOrHide()
    {
        if (Application.Current.MainWindow.Visibility == Visibility.Visible)
        {
            Application.Current.MainWindow.Hide();
        }
        else
        {
            Application.Current.MainWindow.Activate();
            Application.Current.MainWindow.Focus();
            Application.Current.MainWindow.Show();
            WindowBacktray.Show(Application.Current.MainWindow);
        }
    }

    [RelayCommand]
    public async Task ExitAsync()
    {
        // The sub-instance only exits the current process; the sharing capabilities provided by the main instance need to be protected before exiting.
        if (!_instanceVisualIdentity.IsPrimary)
        {
            await SaveAndShutdownAsync();
            return;
        }

        // The WebView2 instance relies on the main instance to provide IPC services. You should close the web version instance first and then exit the main instance.
        if (_instanceService.HasConnectedWebViewInstance())
        {
            ThemedMessageBox.Warning(
                "WebView2 Yunshen instances are still running. Please close all WebView2 instances before exiting BetterGI.",
                "WebView2 instance is not closed");
            return;
        }

        if (_childSessionService.HasActiveChildSession())
        {
            ThemedMessageBox.Warning(
                "The desktop clone is still running. Please close the desktop clone first and then exit BetterGI.",
                "The desktop clone is not closed");
            return;
        }

        await SaveAndShutdownAsync();
    }

    /// <summary>
    /// After confirming downloading and saving the dubbing draft and sharing configuration, close the current instance process.
    /// </summary>
    private async Task SaveAndShutdownAsync()
    {
        if (!await QuestVoiceSettingsExitGuard.PrepareAsync()) return;
        // Confirm to exit when downloading is in progress, and the downloaded part will be retained for next resumption.
        // Prevent unsaved dubbing drafts from consuming this download and exit confirmation.
        if (!_downloadCenter.ConfirmExit())
        {
            return;
        }

        App.GetService<IConfigService>()?.Save();
        Application.Current.Shutdown();
    }

    [RelayCommand]
    public async Task CheckUpdateAsync()
    {
        // Check for Updates
        await App.GetService<IUpdateService>()!.CheckUpdateAsync(new UpdateOption
        {
            Trigger = UpdateTrigger.Manual
        });
    }
}

file static class WindowBacktray
{
    public static void Hide(Window window)
    {
        if (window != null)
        {
            window.Visibility = Visibility.Hidden;
            window.WindowState = WindowState.Minimized;
        }
    }

    public static void Show(Window window)
    {
        if (window != null)
        {
            if (window.Visibility != Visibility.Visible)
            {
                window.Visibility = Visibility.Visible;
            }

            if (window.WindowState == WindowState.Minimized)
            {
                nint hWnd = new WindowInteropHelper(Application.Current.MainWindow).Handle;
                _ = User32.SendMessage(hWnd, User32.WindowMessage.WM_SYSCOMMAND, User32.SysCommand.SC_RESTORE, IntPtr.Zero);
            }
        }
    }
}
