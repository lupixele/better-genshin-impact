using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Service.ChildSession;
using BetterGenshinImpact.View.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.ViewModel.Windows;

public partial class ChildSessionWindowViewModel : ViewModel
{
    private const string DesktopHelpUrl = "https://www.bettergi.com/feats/command/session.html";
    private const double DefaultWindowWidth = 1280d;
    private const double SmallWindowWidth = 500d;

    private readonly ChildSessionService _childSessionService;
    private readonly DispatcherTimer _notificationTimer;
    private bool _startRequested;
    private ChildSessionDiagnosticsWindow? _diagnosticsWindow;

    [ObservableProperty]
    private bool _isDiagnosticsSuggested;

    [ObservableProperty]
    private Brush _connectionStatusBrush = Brushes.Red;

    [ObservableProperty]
    private string _connectionStatusToolTip = "Desktop clone is not started";

    [ObservableProperty]
    private string _connectionStatusTitle = "The desktop clone has not been started yet";

    [ObservableProperty]
    private string _connectionStatusDescription = "Click 'Launch and Connect' and BetterGI will create a standalone desktop and establish an RDP connection.";

    [ObservableProperty]
    private string _rdpStatusText = "RDP not connected";

    [ObservableProperty]
    private string _childSessionStatusText = "Desktop clone session not created";

    [ObservableProperty]
    private bool _isRdpConnected;

    [ObservableProperty]
    private bool _isConnectionPromptVisible = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSessionInteractionEnabled))]
    private bool _isSessionClosing;

    [ObservableProperty]
    private bool _isTopmost;

    [ObservableProperty]
    private bool _isAdaptive = true;

    [ObservableProperty]
    private bool _isOneToOne;

    [ObservableProperty]
    private bool _keepAspectRatio = true;

    [ObservableProperty]
    private WindowPositionConfig? _normalWindowPosition;

    [ObservableProperty]
    private WindowPositionConfig? _smallWindowPosition;

    [ObservableProperty]
    private int _smallWindowResizeRequest;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowSizeModeMenuHeader))]
    [NotifyPropertyChangedFor(nameof(WindowSizeModeMenuToolTip))]
    [NotifyPropertyChangedFor(nameof(WindowResizeTargetWidth))]
    private bool _isSmallWindowMode;

    [ObservableProperty]
    private bool _sendSystemShortcutsToRemote = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GameMouseModeButtonText))]
    [NotifyPropertyChangedFor(nameof(GameMouseModeButtonToolTip))]
    private bool _isGameMouseModeEnabled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WatchModeMenuHeader))]
    [NotifyPropertyChangedFor(nameof(WatchModeMenuToolTip))]
    private bool _isWatchModeEnabled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AudioButtonToolTip))]
    private bool _isAudioMuted;

    [ObservableProperty]
    private bool _isNotificationOpen;

    [ObservableProperty]
    private string _notificationTitle = "";

    [ObservableProperty]
    private string _notificationMessage = "";

    [ObservableProperty]
    private InfoBarSeverity _notificationSeverity = InfoBarSeverity.Informational;

    /// <summary>
    /// Whether the current notification comes with a "Diagnosis and Repair" entry. Only follow a single notification,
    /// Prevent other irrelevant notifications (such as mute, game mouse switching) from displaying diagnostic buttons after connection failure.
    /// </summary>
    [ObservableProperty]
    private bool _isNotificationDiagnosticsVisible;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ToggleSendSystemShortcutsToRemoteCommand))]
    private bool _isSystemShortcutsReconnectPending;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ToggleAudioMutedCommand))]
    private bool _isAudioReconnectPending;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ClearSavedCredentialCommand))]
    private bool _hasSavedCredential;

    public bool IsDefaultResolutionSelected => true;

    public string TopmostButtonToolTip => IsTopmost ? "Unpin" : "pin to top";

    public string GameMouseModeButtonText =>
        IsGameMouseModeEnabled ? "gaming mouse" : "Ordinary mouse";

    public string GameMouseModeButtonToolTip => IsGameMouseModeEnabled
        ? "It takes effect when BetterGI in the desktop clone is opened; when the current window is in focus, the mouse will be locked in the window; hold down Alt to temporarily release the mouse."
        : "Switch to gaming mouse mode. It takes effect when BetterGI in the desktop clone is opened; when the current window is in the foreground, the mouse will be locked in the window; hold down Alt to temporarily release the mouse.";

    public string AudioButtonToolTip => IsAudioMuted
        ? "Turning on desktop clone sound will not affect other programs on the main desktop; RDP will automatically reconnect when switching"
        : "Turn off the desktop clone sound without affecting other programs on the main desktop; RDP will automatically reconnect when switching";

    public string WindowSizeModeMenuHeader => IsSmallWindowMode ? "restore window" : "small window mode";

    public string WindowSizeModeMenuToolTip => IsSmallWindowMode
        ? "Restore desktop clone window to default size"
        : "Scale the desktop clone window to a width of 750 and simultaneously shrink the height according to a 16:9 ratio";

    public string WatchModeMenuHeader => IsWatchModeEnabled ? "control mode" : "viewing mode";

    public string WatchModeMenuToolTip => IsWatchModeEnabled
        ? "Exit viewing mode"
        : "The desktop clone screen can only be viewed, and the keyboard and mouse will not work.";

    public double WindowResizeTargetWidth => IsSmallWindowMode
        ? SmallWindowWidth
        : DefaultWindowWidth;

    public bool HasChildSession => _childSessionService.ChildSessionId is not null;

    public bool IsSessionInteractionEnabled => !IsSessionClosing;

    public ChildSessionWindowViewModel(ChildSessionService childSessionService)
    {
        _childSessionService = childSessionService;
        _isTopmost = _childSessionService.TopmostEnabled;
        _isAdaptive = _childSessionService.SmartSizingEnabled;
        _isOneToOne = !_isAdaptive;
        _keepAspectRatio = _childSessionService.KeepAspectRatio;
        _normalWindowPosition = _childSessionService.NormalWindowPosition;
        _smallWindowPosition = _childSessionService.SmallWindowPosition;
        _sendSystemShortcutsToRemote = _childSessionService.SendSystemShortcutsToRemote;
        _isGameMouseModeEnabled = _childSessionService.IsGameMouseModeEnabled;
        _isAudioMuted = _childSessionService.AudioMuted;
        _hasSavedCredential = _childSessionService.HasSavedCredential;
        _notificationTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(5)
        };
        _notificationTimer.Tick += OnNotificationTimerTick;
        _childSessionService.StateChanged += OnChildSessionStateChanged;
        _childSessionService.ConnectionFailed += OnChildSessionConnectionFailed;
        _childSessionService.SystemShortcutsReconnectCompleted +=
            OnSystemShortcutsReconnectCompleted;
        _childSessionService.AudioReconnectCompleted += OnAudioReconnectCompleted;
        UpdateConnectionStatus();
    }

    partial void OnNormalWindowPositionChanged(WindowPositionConfig? value)
    {
        _childSessionService.NormalWindowPosition = value;
    }

    partial void OnSmallWindowPositionChanged(WindowPositionConfig? value)
    {
        _childSessionService.SmallWindowPosition = value;
    }

    public async Task LogoffAndHideAsync()
    {
        if (IsSessionClosing)
        {
            return;
        }

        IsSessionClosing = true;
        UpdateConnectionStatus();

        try
        {
            // Let the "closing" state finish rendering before performing the potentially time-consuming logout operation.
            await Dispatcher.Yield(DispatcherPriority.Render);
            await _childSessionService.LogoffAndHideAsync();
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
        finally
        {
            IsSessionClosing = false;
            UpdateConnectionStatus();
        }
    }

    partial void OnIsTopmostChanged(bool value)
    {
        OnPropertyChanged(nameof(TopmostButtonToolTip));
    }

    /// <summary>
    /// Launch the command entry for the desktop clone. Directly try to connect and provide a diagnostic button after failure.
    /// The user takes the initiative to open the diagnostic panel to check the environment.
    /// </summary>
    [RelayCommand]
    private async Task StartAsync()
    {
        // Environmental conditions are only checked during user-initiated diagnostics to avoid blocking users who could otherwise connect.
        IsDiagnosticsSuggested = false;
        _startRequested = true;
        IsConnectionPromptVisible = false;

        try
        {
            await Dispatcher.Yield(DispatcherPriority.Background);
            await ExecuteAsync(_childSessionService.StartAsync, suggestDiagnosticsOnError: true);
        }
        finally
        {
            _startRequested = false;
            UpdateConnectionStatus();
        }
    }

    [RelayCommand]
    private void Hide()
    {
        Execute(_childSessionService.HideWindow);
    }

    [RelayCommand]
    private void SwitchWindow()
    {
        Execute(_childSessionService.ShowChildSessionTaskView);
    }

    [RelayCommand]
    private Task LaunchBetterGiAsync()
    {
        return ExecuteAsync(_childSessionService.LaunchBetterGiAsync);
    }

    [RelayCommand]
    private void SelectDefaultResolution()
    {
        OnPropertyChanged(nameof(IsDefaultResolutionSelected));
    }

    [RelayCommand]
    private void UseAdaptive()
    {
        if (!Execute(() => _childSessionService.SetSmartSizing(true)))
        {
            return;
        }

        IsAdaptive = true;
        IsOneToOne = false;
        OnPropertyChanged(nameof(IsAdaptive));
        OnPropertyChanged(nameof(IsOneToOne));
    }

    [RelayCommand]
    private void UseOneToOne()
    {
        if (!Execute(() => _childSessionService.SetSmartSizing(false)))
        {
            return;
        }

        IsAdaptive = false;
        IsOneToOne = true;
        OnPropertyChanged(nameof(IsAdaptive));
        OnPropertyChanged(nameof(IsOneToOne));
    }

    [RelayCommand]
    private void ToggleSmallWindowMode()
    {
        IsSmallWindowMode = !IsSmallWindowMode;
        SmallWindowResizeRequest++;
    }

    [RelayCommand]
    private void ToggleKeepAspectRatio()
    {
        if (!Execute(() => _childSessionService.SetKeepAspectRatio(!KeepAspectRatio)))
        {
            return;
        }

        KeepAspectRatio = _childSessionService.KeepAspectRatio;
    }

    [RelayCommand(CanExecute = nameof(CanToggleSendSystemShortcutsToRemote))]
    private void ToggleSendSystemShortcutsToRemote()
    {
        try
        {
            var reconnectStarted = _childSessionService.SetSendSystemShortcutsToRemote(
                !SendSystemShortcutsToRemote);
            SendSystemShortcutsToRemote = _childSessionService.SendSystemShortcutsToRemote;
            IsSystemShortcutsReconnectPending = reconnectStarted;
            UpdateConnectionStatus();

            ShowNotification(
                reconnectStarted ? "Applying settings" : "Settings saved",
                reconnectStarted
                    ? "RDP is automatically reconnecting, and the system key combination settings will take effect after the connection is completed."
                    : "There is currently no desktop clone session, and the system key combination settings will take effect the next time you connect.",
                InfoBarSeverity.Informational);
        }
        catch (Exception exception)
        {
            IsSystemShortcutsReconnectPending = false;
            SendSystemShortcutsToRemote = _childSessionService.SendSystemShortcutsToRemote;
            ShowNotification(
                "Settings switch failed",
                exception.GetBaseException().Message,
                InfoBarSeverity.Error,
                TimeSpan.FromSeconds(8));
            UpdateConnectionStatus();
        }
    }

    private bool CanToggleSendSystemShortcutsToRemote()
    {
        return !IsSystemShortcutsReconnectPending;
    }

    [RelayCommand]
    private void ToggleGameMouseMode()
    {
        var enabled = !IsGameMouseModeEnabled;
        if (!Execute(() => _childSessionService.SetGameMouseModeEnabled(enabled)))
        {
            IsGameMouseModeEnabled = _childSessionService.IsGameMouseModeEnabled;
            return;
        }

        IsGameMouseModeEnabled = _childSessionService.IsGameMouseModeEnabled;
        ShowNotification(
            enabled ? "Gaming mouse is on" : "Ordinary mouse is turned on",
            enabled
                ? "It takes effect when BetterGI is opened in the desktop clone. While the current window is in focus, the mouse will be locked within the window. Hold down Alt to temporarily release the mouse."
                : "BetterGI no longer forwards relative mouse information to desktop clones.",
            enabled ? InfoBarSeverity.Informational : InfoBarSeverity.Success);
    }

    [RelayCommand]
    private void ToggleWatchMode()
    {
        var enabled = !IsWatchModeEnabled;
        if (!Execute(() => _childSessionService.SetWatchModeEnabled(enabled)))
        {
            IsWatchModeEnabled = _childSessionService.WatchModeEnabled;
            return;
        }

        IsWatchModeEnabled = _childSessionService.WatchModeEnabled;
        ShowNotification(
            enabled ? "View mode is on" : "View mode is off",
            enabled
                ? "The native keyboard and mouse will not work on the clone, but the key combinations in the Control Center will still work."
                : "The native keyboard and mouse restore the desktop clone.",
            enabled ? InfoBarSeverity.Informational : InfoBarSeverity.Success);
    }

    [RelayCommand(CanExecute = nameof(CanToggleAudioMuted))]
    private void ToggleAudioMuted()
    {
        try
        {
            var reconnectStarted = _childSessionService.SetAudioMuted(!IsAudioMuted);
            IsAudioMuted = _childSessionService.AudioMuted;
            IsAudioReconnectPending = reconnectStarted;
            UpdateConnectionStatus();

            ShowNotification(
                reconnectStarted ? "Applying audio settings" : "Audio settings saved",
                reconnectStarted
                    ? "RDP is automatically reconnecting, audio settings will take effect when the connection is complete."
                    : IsAudioMuted
                        ? "The desktop clone will remain muted the next time it connects."
                        : "The desktop clone will play the sound the next time it connects.",
                InfoBarSeverity.Informational);
        }
        catch (Exception exception)
        {
            IsAudioReconnectPending = false;
            IsAudioMuted = _childSessionService.AudioMuted;
            ShowNotification(
                "Audio settings switching failed",
                exception.GetBaseException().Message,
                InfoBarSeverity.Error,
                TimeSpan.FromSeconds(8));
            UpdateConnectionStatus();
        }
    }

    private bool CanToggleAudioMuted()
    {
        return !IsAudioReconnectPending;
    }

    [RelayCommand]
    private void ShowDesktop()
    {
        Execute(_childSessionService.ShowChildSessionDesktop);
    }

    [RelayCommand]
    private void ShowTaskView()
    {
        Execute(_childSessionService.ShowChildSessionTaskView);
    }

    [RelayCommand]
    private async Task LaunchExecutableAsync()
    {
        var fileDialog = new OpenFileDialog
        {
            Title = "Select programs to launch with administrator rights in the BetterGI desktop clone",
            Filter = "Windows programs (*.exe)|*.exe",
            CheckFileExists = true,
            CheckPathExists = true,
            DereferenceLinks = true,
            Multiselect = false
        };

        if (fileDialog.ShowDialog() != true)
        {
            return;
        }

        var executablePath = Path.GetFullPath(fileDialog.FileName);
        await ExecuteAsync(() => _childSessionService.LaunchExecutableAsync(executablePath));
    }

    /// <summary>
    /// Some computers (such as PIN login) require you to enter a password every time you connect to the desktop clone.
    /// Here the user is allowed to enter once, save it to Windows Credential Manager and then log in automatically.
    /// </summary>
    [RelayCommand]
    private void SaveCredential()
    {
        try
        {
            var owner = Application.Current.Windows.OfType<ChildSessionWindow>().FirstOrDefault()
                        ?? Application.Current.MainWindow;
            var ownerHandle = owner is null ? IntPtr.Zero : new WindowInteropHelper(owner).Handle;
            var credential = ChildSessionCredentialStore.Prompt(
                ownerHandle,
                ChildSessionCredentialStore.GetDefaultUserName());
            if (credential is null)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(credential.UserName)
                || string.IsNullOrEmpty(credential.Password))
            {
                ShowNotification(
                    "Login password not saved",
                    "Username and password cannot be empty.",
                    InfoBarSeverity.Warning);
                return;
            }

            _childSessionService.SaveCredential(credential);
            ShowNotification(
                "Login password has been saved",
                IsRdpConnected
                    ? "The next time you connect to the desktop clone, you will be logged in automatically without having to enter a password."
                    : "When connecting to the desktop clone, you will be automatically logged in without having to enter a password.",
                InfoBarSeverity.Success);
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
        finally
        {
            HasSavedCredential = _childSessionService.HasSavedCredential;
            UpdateConnectionStatus();
        }
    }

    [RelayCommand(CanExecute = nameof(HasSavedCredential))]
    private void ClearSavedCredential()
    {
        if (Execute(_childSessionService.ClearSavedCredential))
        {
            ShowNotification(
                "Login password cleared",
                "After that, the desktop clone will use the system's default login method.",
                InfoBarSeverity.Informational);
        }

        HasSavedCredential = _childSessionService.HasSavedCredential;
    }

    [RelayCommand]
    private void ToggleTopmost()
    {
        if (!Execute(() => _childSessionService.SetTopmost(!IsTopmost)))
        {
            return;
        }

        IsTopmost = _childSessionService.TopmostEnabled;
    }

    [RelayCommand]
    private static void OpenDesktopHelp()
    {
        Process.Start(new ProcessStartInfo(DesktopHelpUrl)
        {
            UseShellExecute = true
        });
    }

    private async Task ExecuteAsync(Func<Task> action, bool suggestDiagnosticsOnError = false)
    {
        try
        {
            await action();
        }
        catch (Exception exception)
        {
            // When starting to directly throw an exception (for example, the system lacks Child Session API), a diagnostic entry must also be provided:
            // Check the environment after the user clicks to help locate specific missing conditions.
            if (suggestDiagnosticsOnError)
            {
                SuggestDiagnosticsOnFailure();
            }

            ShowError(exception);
        }
        finally
        {
            UpdateConnectionStatus();
        }
    }

    private bool Execute(Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception exception)
        {
            ShowError(exception);
            return false;
        }
        finally
        {
            UpdateConnectionStatus();
        }
    }

    private void OnChildSessionStateChanged(object? sender, EventArgs e)
    {
        if (Application.Current.Dispatcher.CheckAccess())
        {
            UpdateConnectionStatus();
            return;
        }

        _ = Application.Current.Dispatcher.BeginInvoke(UpdateConnectionStatus);
    }

    /// <summary>
    /// Open the Diagnosis and Repair panel. When it is already opened, call it to the front and do not create it again.
    /// </summary>
    [RelayCommand]
    private void OpenDiagnostics()
    {
        if (_diagnosticsWindow is { IsLoaded: true } existing)
        {
            // Activate() will not restore the window when it is minimized, and the user will think there is no response when clicking the menu.
            if (existing.WindowState == WindowState.Minimized)
            {
                existing.WindowState = WindowState.Normal;
            }

            existing.Activate();
            return;
        }

        var window = App.GetService<ChildSessionDiagnosticsWindow>();
        if (window is null)
        {
            return;
        }

        // The panel belongs to the desktop clone window and is closed together with it after being hung up.
        window.Owner = Application.Current.Windows.OfType<ChildSessionWindow>().FirstOrDefault()
                       ?? Application.Current.MainWindow;
        window.Closed += (_, _) => _diagnosticsWindow = null;
        _diagnosticsWindow = window;
        window.Show();
    }

    /// <summary>
    /// When the startup fails, the diagnostic portal is displayed, and the panel is opened after the user clicks it.
    ///
    /// Failure will be triggered multiple times by the retry process. Here only the visible state of the button is updated.
    /// Users can also open it through the menu without repeatedly grabbing the focus.
    /// </summary>
    private void SuggestDiagnosticsOnFailure()
    {
        IsDiagnosticsSuggested = true;
    }

    private void OnChildSessionConnectionFailed(
        object? sender,
        ChildSessionConnectionFailedEventArgs e)
    {
        _ = Application.Current.Dispatcher.BeginInvoke(
            DispatcherPriority.Normal,
            new Action(() =>
            {
                IsSystemShortcutsReconnectPending = false;
                IsAudioReconnectPending = false;
                UpdateConnectionStatus();
                ShowNotification(
                    "RDP connection failed",
                    e.Message,
                    InfoBarSeverity.Error,
                    TimeSpan.FromSeconds(10),
                    showDiagnostics: true);

                // The cause of failure is often in the environment (service is disabled, taken over by a patch, etc.),
                // A diagnostic button is provided to allow users to proactively check without having to read logs themselves.
                SuggestDiagnosticsOnFailure();
            }));
    }

    private void OnSystemShortcutsReconnectCompleted(object? sender, EventArgs e)
    {
        _ = Application.Current.Dispatcher.BeginInvoke(
            DispatcherPriority.Normal,
            new Action(() =>
            {
                IsSystemShortcutsReconnectPending = false;
                UpdateConnectionStatus();
                ShowNotification(
                    "Settings have taken effect",
                    SendSystemShortcutsToRemote
                        ? "System key combinations are now sent to the desktop clone."
                        : "System key combinations will now take effect locally.",
                    InfoBarSeverity.Success);
            }));
    }

    private void OnAudioReconnectCompleted(object? sender, EventArgs e)
    {
        _ = Application.Current.Dispatcher.BeginInvoke(
            DispatcherPriority.Normal,
            new Action(() =>
            {
                IsAudioReconnectPending = false;
                IsAudioMuted = _childSessionService.AudioMuted;
                UpdateConnectionStatus();
                ShowNotification(
                    IsAudioMuted ? "Desktop clone is muted" : "Desktop clone sound is turned on",
                    IsAudioMuted
                        ? "Only the sound of the desktop clone is turned off, and other programs on the main desktop are not affected."
                        : "Desktop clone sound has been restored.",
                    InfoBarSeverity.Success);
            }));
    }

    private void ShowNotification(
        string title,
        string message,
        InfoBarSeverity severity,
        TimeSpan? duration = null,
        bool showDiagnostics = false)
    {
        _notificationTimer.Stop();
        NotificationTitle = title;
        NotificationMessage = message;
        NotificationSeverity = severity;
        IsNotificationDiagnosticsVisible = showDiagnostics;
        IsNotificationOpen = true;
        _notificationTimer.Interval = duration ?? TimeSpan.FromSeconds(5);
        _notificationTimer.Start();
    }

    private void OnNotificationTimerTick(object? sender, EventArgs e)
    {
        _notificationTimer.Stop();
        IsNotificationOpen = false;
    }

    private void UpdateConnectionStatus()
    {
        var connectedState = _childSessionService.ConnectedState;
        var childSessionId = _childSessionService.ChildSessionId;
        IsTopmost = _childSessionService.TopmostEnabled;
        IsAdaptive = _childSessionService.SmartSizingEnabled;
        IsOneToOne = !IsAdaptive;
        KeepAspectRatio = _childSessionService.KeepAspectRatio;
        SendSystemShortcutsToRemote = _childSessionService.SendSystemShortcutsToRemote;
        IsGameMouseModeEnabled = _childSessionService.IsGameMouseModeEnabled;
        IsWatchModeEnabled = _childSessionService.WatchModeEnabled;
        IsAudioMuted = _childSessionService.AudioMuted;
        HasSavedCredential = _childSessionService.HasSavedCredential;
        IsRdpConnected = connectedState == 1;
        IsConnectionPromptVisible = IsSessionClosing || connectedState == 0 && !_startRequested;

        if (IsSessionClosing)
        {
            ConnectionStatusBrush = Brushes.Orange;
            ConnectionStatusTitle = "Closing desktop clone";
            ConnectionStatusDescription = "Disconnecting RDP and logging out of the desktop clone session, this process may take some time.";
            RdpStatusText = connectedState == 0 ? "RDP is down" : "Disconnecting RDP";
            ChildSessionStatusText = childSessionId is null
                ? "Confirming desktop clone session has been logged out"
                : $"Logging out of desktop clone session {childSessionId.Value}";
            ConnectionStatusToolTip = "The desktop clone operation has been suspended during shutdown, and the window will be automatically hidden after completion.";
            OnPropertyChanged(nameof(HasChildSession));
            return;
        }

        if (IsRdpConnected)
        {
            IsDiagnosticsSuggested = false;
            ConnectionStatusBrush = Brushes.LimeGreen;
            ConnectionStatusTitle = "Desktop clone is connected";
            ConnectionStatusDescription = "The RDP connection is normal and can be operated directly on the desktop clone.";
        }
        else if (connectedState == 2)
        {
            ConnectionStatusBrush = childSessionId is null ? Brushes.Red : Brushes.DodgerBlue;
            ConnectionStatusTitle = "Connecting to desktop clone";
            ConnectionStatusDescription = "Creating or resuming the RDP connection, please wait.";
        }
        else if (childSessionId is not null)
        {
            ConnectionStatusBrush = Brushes.DodgerBlue;
            ConnectionStatusTitle = "The desktop clone has been started and is waiting for connection";
            ConnectionStatusDescription = "The desktop clone session is still running, click Start and Connect to re-establish the RDP connection.";
        }
        else
        {
            ConnectionStatusBrush = Brushes.Red;
            ConnectionStatusTitle = "The desktop clone has not been started yet";
            ConnectionStatusDescription = "Click 'Launch and Connect' and BetterGI will create a standalone desktop and establish an RDP connection.";
        }

        RdpStatusText = connectedState switch
        {
            0 => "RDP not connected",
            1 => "RDP connected",
            2 => "RDP connecting",
            _ => $"RDP status unknown ({connectedState})"
        };
        ChildSessionStatusText = childSessionId is null
            ? "Desktop clone session not created"
            : $"Desktop clone session {childSessionId.Value}";
        ConnectionStatusToolTip = _childSessionService.StatusText;
        OnPropertyChanged(nameof(HasChildSession));
    }

    private static void ShowError(Exception exception)
    {
        var actualException = exception.GetBaseException();
        var suggestion = actualException is System.ComponentModel.Win32Exception { NativeErrorCode: 5 }
            ? "\n\nThe operation was rejected by the system. Please confirm that BetterGI is running with administrator privileges."
            : string.Empty;

        ThemedMessageBox.Error(
            $"{actualException.Message}{suggestion}",
            "BetterGI Virtual Desktop");
    }
}
