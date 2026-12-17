using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Service.I18n;
using BetterGenshinImpact.Service.Interface;
using BetterGenshinImpact.Service.Notification;
using BetterGenshinImpact.Service.Notification.Model.Enum;
using BetterGenshinImpact.Service.Notifier;
using BetterGenshinImpact.View.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Windows.System;
using Wpf.Ui.Violeta.Controls;

namespace BetterGenshinImpact.ViewModel.Pages;

public partial class NotificationSettingsPageViewModel : ObservableObject, IViewModel
{
    private static readonly Microsoft.Extensions.Logging.ILogger<NotificationSettingsPageViewModel> Logger =
        App.GetLogger<NotificationSettingsPageViewModel>();

    private readonly NotificationService _notificationService;
    private readonly HashSet<string> _knownNotificationEventCodes;
    private bool _isSyncingNotificationEventSelection;

    [ObservableProperty] private string _barkStatus = string.Empty;

    /// <summary>
    ///     DingTalk notification test status
    /// </summary>
    [ObservableProperty] private string _dingDingStatus = string.Empty;

    [ObservableProperty] private string _emailStatus = string.Empty;

    [ObservableProperty] private string _feishuStatus = string.Empty;

    [ObservableProperty] private string _oneBotStatus = string.Empty;

    [ObservableProperty] private bool _isLoading;

    [ObservableProperty] private ObservableCollection<NotificationEventOption> _notificationEventOptions = [];

    [ObservableProperty] private string _notificationEventSelectionSummary = string.Empty;

    [ObservableProperty] private string _telegramStatus = string.Empty;

    [ObservableProperty] private string _webhookStatus = string.Empty;

    [ObservableProperty] private string _webSocketStatus = string.Empty;

    [ObservableProperty] private string _windowsUwpStatus = string.Empty;

    [ObservableProperty] private string _workWeixinStatus = string.Empty;

    [ObservableProperty] private string _xxtuiStatus = string.Empty;

    [ObservableProperty] private string _discordStatus = string.Empty;

    /// <summary>
    ///     Discord Bot push target summary, displayed on the settings page
    /// </summary>
    [ObservableProperty] private string _discordBotTargetSummary = string.Empty;

    [ObservableProperty] private string[] _discordImageEncoderNames =
    [
        nameof(DiscordWebhookNotifier.ImageEncoderEnum.Png),
        nameof(DiscordWebhookNotifier.ImageEncoderEnum.Jpeg),
        nameof(DiscordWebhookNotifier.ImageEncoderEnum.WebP)
    ];

    [ObservableProperty] private string _serverChanStatus = string.Empty;

    [ObservableProperty] private string _meowStatus = string.Empty;

    [ObservableProperty] private string _gotifyStatus = string.Empty;

    [ObservableProperty] private string _qqStatus = string.Empty;

    [ObservableProperty] private string _wechatClawbotStatus = string.Empty;

    /// <summary>
    /// Whether the binding process is being executed (the control button displays "Bind" or "Cancel")
    /// </summary>
    [ObservableProperty] private bool _isBinding;

    /// <summary>
    /// Whether the WeChat Clawbot login/binding process is being executed
    /// </summary>
    [ObservableProperty] private bool _isWechatClawbotBinding;

    /// <summary>
    /// Whether the group QQ binding process is being executed
    /// </summary>
    [ObservableProperty] private bool _isBindingGroup;

    /// <summary>
    /// Cancellation token source of the binding process, used to interrupt the WebSocket connection when the user clicks Cancel
    /// </summary>
    private CancellationTokenSource? _bindCts;

    /// <summary>
    /// Cancellation token source for WeChat Clawbot login/binding process
    /// </summary>
    private CancellationTokenSource? _wechatClawbotBindCts;

    /// <summary>
    /// Cancellation token source of group QQ binding process
    /// </summary>
    private CancellationTokenSource? _groupBindCts;

    /// <summary>
    /// Construct a notification settings page ViewModel and subscribe to the WeChat Clawbot push session expiration event.
    /// When ordinary sending fails, the user can be prompted on the settings page status text on how to reactivate the push port.
    /// </summary>
    public NotificationSettingsPageViewModel(IConfigService configService, NotificationService notificationService)
    {
        Config = configService.Get();
        _notificationService = notificationService;

        _knownNotificationEventCodes = NotificationEvent
            .GetAll()
            .Select(notificationEvent => notificationEvent.Code)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        NotificationEventOptions = new ObservableCollection<NotificationEventOption>(
            NotificationEvent
                .GetAll()
                .Select(notificationEvent => new NotificationEventOption(notificationEvent.Code, notificationEvent.Msg)));

        foreach (var option in NotificationEventOptions)
        {
            option.PropertyChanged += OnNotificationEventOptionPropertyChanged;
        }

        Config.NotificationConfig.PropertyChanged += OnNotificationConfigPropertyChanged;
        ApplyNotificationEventSelectionFromConfig();
        UpdateDiscordBotTargetSummary();

        // Subscribe to the WeChat Clawbot push session expiration event: when ordinary sending (non-test button) fails,
        // It can also promptly prompt users on how to reactivate the push port in the status text on the settings page.
        WechatClawbotNotifier.SessionExpired += OnWechatClawbotSessionExpired;
    }

    /// <summary>
    /// WeChat Clawbot pushes the session expiration callback (triggered by the background thread) and groups it back to the UI thread to update the status prompt.
    /// </summary>
    private void OnWechatClawbotSessionExpired(string hint)
    {
        System.Windows.Application.Current.Dispatcher.Invoke(() => WechatClawbotStatus = hint);
    }

    public AllConfig Config { get; set; }

    /// <summary>
    ///     Whether the current Discord notification method is Webhook is used to switch the display of two sets of configuration items on the settings page.
    /// </summary>
    public bool IsDiscordWebhookMode =>
        !DiscordNotificationModes.IsBot(Config.NotificationConfig.DiscordNotificationMode);

    /// <summary>
    ///     Whether the current Discord notification method is bot (Bot API).
    /// </summary>
    public bool IsDiscordBotMode =>
        DiscordNotificationModes.IsBot(Config.NotificationConfig.DiscordNotificationMode);

    [RelayCommand]
    private void SelectAllNotificationEvents()
    {
        SetNotificationEventSelection(true);
    }

    [RelayCommand]
    private void ClearNotificationEventSelection()
    {
        SetNotificationEventSelection(false);
    }

    private void SetNotificationEventSelection(bool isSelected)
    {
        _isSyncingNotificationEventSelection = true;
        try
        {
            foreach (var option in NotificationEventOptions)
            {
                option.IsSelected = isSelected;
            }
        }
        finally
        {
            _isSyncingNotificationEventSelection = false;
        }

        UpdateNotificationEventSubscribeFromSelection();
    }

    /// <summary>
    /// Notification configuration property change callback: Refresh the interface display when the Discord notification method or push target list changes.
    /// The remaining properties only reapply the check state when the notification event subscription changes.
    /// </summary>
    private void OnNotificationConfigPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // When switching Discord notification mode, refresh the display status of two sets of configuration items
        if (e.PropertyName == nameof(NotificationConfig.DiscordNotificationMode))
        {
            OnPropertyChanged(nameof(IsDiscordWebhookMode));
            OnPropertyChanged(nameof(IsDiscordBotMode));
            return;
        }

        // Refresh summary text when push target list changes
        if (e.PropertyName == nameof(NotificationConfig.DiscordBotTargets))
        {
            UpdateDiscordBotTargetSummary();
            return;
        }

        if (e.PropertyName != nameof(NotificationConfig.NotificationEventSubscribe))
        {
            return;
        }

        if (_isSyncingNotificationEventSelection)
        {
            return;
        }

        ApplyNotificationEventSelectionFromConfig();
    }

    private void OnNotificationEventOptionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(NotificationEventOption.IsSelected))
        {
            return;
        }

        if (_isSyncingNotificationEventSelection)
        {
            return;
        }

        UpdateNotificationEventSubscribeFromSelection();
    }

    private void ApplyNotificationEventSelectionFromConfig()
    {
        var parsedEventCodes = NotificationEventSubscriptionHelper.ParseEventCodes(
            Config.NotificationConfig.NotificationEventSubscribe);
        var selectedEventCodes = parsedEventCodes
            .Where(eventCode => _knownNotificationEventCodes.Contains(eventCode))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unknownEventCodeCount = parsedEventCodes.Count - selectedEventCodes.Count;

        _isSyncingNotificationEventSelection = true;
        try
        {
            foreach (var option in NotificationEventOptions)
            {
                option.IsSelected = selectedEventCodes.Contains(option.Code);
            }
        }
        finally
        {
            _isSyncingNotificationEventSelection = false;
        }

        UpdateNotificationEventSelectionSummary(unknownEventCodeCount);
    }

    private void UpdateNotificationEventSubscribeFromSelection()
    {
        var normalizedEventCodes = NotificationEventSubscriptionHelper.NormalizeEventCodes(
            NotificationEventOptions
                .Where(option => option.IsSelected)
                .Select(option => option.Code));

        UpdateNotificationEventSelectionSummary();

        if (string.Equals(
                Config.NotificationConfig.NotificationEventSubscribe,
                normalizedEventCodes,
                StringComparison.Ordinal))
        {
            return;
        }

        Config.NotificationConfig.NotificationEventSubscribe = normalizedEventCodes;
    }

    private void UpdateNotificationEventSelectionSummary(int unknownEventCodeCount = 0)
    {
        if (NotificationEventOptions.Count == 0)
        {
            NotificationEventSelectionSummary = "There are no configurable notification events in the current version";
            return;
        }

        var selectedCount = NotificationEventOptions.Count(option => option.IsSelected);
        if (unknownEventCodeCount > 0)
        {
            NotificationEventSelectionSummary = selectedCount == 0
                ? $"{unknownEventCodeCount} unknown event codes were detected and are not currently displayed; they will be automatically cleared after modification. When no event is checked, press 'All Notifications'"
                : $"Selected{selectedCount} / {NotificationEventOptions.Count}events; another{unknownEventCodeCount}unknown event code, it will be automatically cleared after modification";
            return;
        }

        NotificationEventSelectionSummary = selectedCount == 0
            ? "No events are currently checked and will be processed as 'All Notifications'"
            : $"Selected{selectedCount} / {NotificationEventOptions.Count}events";
    }

    [RelayCommand]
    private async Task OnTestWebhook()
    {
        IsLoading = true;
        WebhookStatus = string.Empty;

        var res = await _notificationService.TestNotifierAsync<WebhookNotifier>();

        WebhookStatus = res.Message;

        // Add Toast prompt
        if (res.IsSuccess)
            Toast.Success(res.Message);
        else
            Toast.Error(res.Message);

        IsLoading = false;
    }

    [RelayCommand]
    private async Task OnTestWindowsUwpNotification()
    {
        IsLoading = true;
        WindowsUwpStatus = string.Empty;

        var res = await _notificationService.TestNotifierAsync<WindowsUwpNotifier>();

        WindowsUwpStatus = res.Message;

        // Add Toast prompt
        if (res.IsSuccess)
            Toast.Success(res.Message);
        else
            Toast.Error(res.Message);

        IsLoading = false;
    }

    [RelayCommand]
    private async Task OnTestFeishuNotification()
    {
        IsLoading = true;
        FeishuStatus = string.Empty;

        var res = await _notificationService.TestNotifierAsync<FeishuNotifier>();

        FeishuStatus = res.Message;

        // Add Toast prompt
        if (res.IsSuccess)
            Toast.Success(res.Message);
        else
            Toast.Error(res.Message);

        IsLoading = false;
    }

    [RelayCommand]
    private async Task OnTestOneBotNotification()
    {
        IsLoading = true;
        OneBotStatus = string.Empty;

        var res = await _notificationService.TestNotifierAsync<OneBotNotifier>();

        OneBotStatus = res.Message;

        // Add Toast prompt
        if (res.IsSuccess)
            Toast.Success(res.Message);
        else
            Toast.Error(res.Message);

        IsLoading = false;
    }

    [RelayCommand]
    private async Task OnTestWorkWeixinNotification()
    {
        IsLoading = true;
        WorkWeixinStatus = string.Empty;

        var res = await _notificationService.TestNotifierAsync<WorkWeixinNotifier>();

        WorkWeixinStatus = res.Message;

        // Add Toast prompt
        if (res.IsSuccess)
            Toast.Success(res.Message);
        else
            Toast.Error(res.Message);

        IsLoading = false;
    }

    [RelayCommand]
    private async Task OnTestWebSocketNotification()
    {
        IsLoading = true;
        WebSocketStatus = string.Empty;

        var res = await _notificationService.TestNotifierAsync<WebSocketNotifier>();

        WebSocketStatus = res.Message;

        // Add Toast prompt
        if (res.IsSuccess)
            Toast.Success(res.Message);
        else
            Toast.Error(res.Message);

        IsLoading = false;
    }

    [RelayCommand]
    private async Task OnTestEmailNotification()
    {
        IsLoading = true;
        EmailStatus = string.Empty;

        var res = await _notificationService.TestNotifierAsync<EmailNotifier>();

        EmailStatus = res.Message;

        // Add Toast prompt
        if (res.IsSuccess)
            Toast.Success(res.Message);
        else
            Toast.Error(res.Message);

        IsLoading = false;
    }

    [RelayCommand]
    private async Task OnTestBarkNotification()
    {
        IsLoading = true;
        BarkStatus = string.Empty;

        var res = await _notificationService.TestNotifierAsync<BarkNotifier>();

        BarkStatus = res.Message;

        // Add Toast prompt
        if (res.IsSuccess)
            Toast.Success(res.Message);
        else
            Toast.Error(res.Message);

        IsLoading = false;
    }

    [RelayCommand]
    private async Task OnTestTelegramNotification()
    {
        IsLoading = true;
        TelegramStatus = string.Empty;

        var res = await _notificationService.TestNotifierAsync<TelegramNotifier>();

        TelegramStatus = res.Message;

        // Add Toast prompt
        if (res.IsSuccess)
            Toast.Success(res.Message);
        else
            Toast.Error(res.Message);

        IsLoading = false;
    }

    [RelayCommand]
    private async Task OnTestXxtuiNotification()
    {
        IsLoading = true;
        XxtuiStatus = string.Empty;

        var res = await _notificationService.TestNotifierAsync<XxtuiNotifier>();

        XxtuiStatus = res.Message;

        // Add Toast prompt
        if (res.IsSuccess)
            Toast.Success(res.Message);
        else
            Toast.Error(res.Message);

        IsLoading = false;
    }

    [RelayCommand]
    private async Task OnTestDingDingWebhookNotification()
    {
        IsLoading = true;
        DingDingStatus = string.Empty; // Use specialized state variables, consistent with xxtui

        var res = await _notificationService.TestNotifierAsync<DingDingWebhook>();

        DingDingStatus = res.Message;

        // Add Toast prompt
        if (res.IsSuccess)
            Toast.Success(res.Message);
        else
            Toast.Error(res.Message);

        IsLoading = false;
    }

    /// <summary>
    ///     Test Discord notifications: Test the corresponding notifier according to the currently selected notification method.
    ///     When not enabled, the corresponding notifier will not be registered, and the test will return a prompt that the notifier was not found.
    /// </summary>
    [RelayCommand]
    private async Task OnTestDiscordNotification()
    {
        IsLoading = true;
        DiscordStatus = string.Empty;

        var res = IsDiscordBotMode
            ? await _notificationService.TestNotifierAsync<DiscordBotNotifier>()
            : await _notificationService.TestNotifierAsync<DiscordWebhookNotifier>();

        DiscordStatus = res.Message;

        // Add Toast prompt
        if (res.IsSuccess)
            Toast.Success(res.Message);
        else
            Toast.Error(res.Message);

        IsLoading = false;
    }

    /// <summary>
    ///     Opens the Discord push target selection dialog.
    ///     After confirmation, replace the target list as a whole, let NotificationConfig trigger attribute changes, and the notifier is rebuilt according to the new target.
    /// </summary>
    [RelayCommand]
    private void OnManageDiscordTargets()
    {
        if (string.IsNullOrWhiteSpace(Config.NotificationConfig.DiscordBotToken))
        {
            Toast.Error(I18nService.Instance.Translate("Please fill in the bot token first"));
            return;
        }

        var window = new DiscordTargetWindow(
            Config.NotificationConfig.DiscordBotToken,
            Config.NotificationConfig.DiscordBotTargets);

        if (window.ShowDialog() != true)
        {
            return;
        }

        Config.NotificationConfig.DiscordBotTargets =
            new ObservableCollection<DiscordBotTarget>(window.Result);
        UpdateDiscordBotTargetSummary();
    }

    /// <summary>
    ///     Refresh the Discord Bot push target summary.
    ///     Only the quantity and type distribution are displayed: the target name may be very long (channel name + server name), and listing them one by one will clutter the settings page.
    ///     The specific list can be viewed in the "Manage Targets" dialog box.
    /// </summary>
    private void UpdateDiscordBotTargetSummary()
    {
        var targets = Config.NotificationConfig.DiscordBotTargets;
        if (targets == null || targets.Count == 0)
        {
            DiscordBotTargetSummary = I18nService.Instance.Translate("No push target yet; use the button on the right to add one");
            return;
        }

        var directMessages = targets.Count(target => DiscordBotTargetTypes.IsDirectMessage(target.Type));

        DiscordBotTargetSummary = string.Format(
            I18nService.Instance.Translate("{0} target(s): {1} channel(s), {2} DM(s)"),
            targets.Count,
            targets.Count - directMessages,
            directMessages);
    }

    [RelayCommand]
    private async Task OnTestServerChanNotification()
    {
        IsLoading = true;
        ServerChanStatus = string.Empty;

        var res = await _notificationService.TestNotifierAsync<ServerChanNotifier>();

        ServerChanStatus = res.Message;

        // Add Toast prompt
        if (res.IsSuccess)
            Toast.Success(res.Message);
        else
            Toast.Error(res.Message);

        IsLoading = false;
    }

    [RelayCommand]
    private async Task OnTestMeowNotification()
    {
        IsLoading = true;
        MeowStatus = string.Empty;

        var res = await _notificationService.TestNotifierAsync<MeowNotifier>();

        MeowStatus = res.Message;

        if (res.IsSuccess)
            Toast.Success(res.Message);
        else
            Toast.Error(res.Message);

        IsLoading = false;
    }

    [RelayCommand]
    private async Task OnTestGotifyNotification()
    {
        IsLoading = true;
        GotifyStatus = string.Empty;

        var res = await _notificationService.TestNotifierAsync<GotifyNotifier>();

        GotifyStatus = res.Message;
        if (res.IsSuccess)
            Toast.Success(res.Message);
        else
            Toast.Error(res.Message);

        IsLoading = false;
    }

    [RelayCommand]
    private async Task OnTestQqNotification()
    {
        IsLoading = true;
        QqStatus = string.Empty;

        var res = await _notificationService.TestNotifierAsync<QqNotifier>();

        QqStatus = res.Message;
        if (res.IsSuccess)
            Toast.Success(res.Message);
        else
            Toast.Error(res.Message);

        IsLoading = false;
    }

    [RelayCommand]
    private async Task OnTestWechatClawbotNotification()
    {
        IsLoading = true;
        WechatClawbotStatus = string.Empty;

        var res = await _notificationService.TestNotifierAsync<WechatClawbotNotifier>();

        WechatClawbotStatus = res.Message;
        if (res.IsSuccess)
            Toast.Success(res.Message);
        else
            Toast.Error(res.Message);

        IsLoading = false;
    }

    /// <summary>
    /// Bind QQ button. Connect to the QQ gateway, wait for the user to send the verification code, and automatically backfill the OpenID.
    /// Supports cancellation (disrupts WebSocket connection when user clicks cancel).
    /// Prompts the user to try again when timeout occurs (no message received for 60 seconds).
    /// </summary>
    [RelayCommand]
    private async Task OnBindQq()
    {
        if (string.IsNullOrWhiteSpace(Config.NotificationConfig.QqAppId))
        {
            Toast.Error("Please fill in the QQ AppID first");
            return;
        }

        if (string.IsNullOrWhiteSpace(Config.NotificationConfig.QqClientSecret))
        {
            Toast.Error("Please fill in QQ AppSecret first");
            return;
        }

        IsBinding = true;
        QqStatus = "Connecting to QQ gateway...";
        _bindCts = new CancellationTokenSource();

        try
        {
            var openId = await QqWebSocketHelper.BindAsync(
                Config.NotificationConfig.QqAppId,
                Config.NotificationConfig.QqClientSecret,
                code =>
                {
                    // The callback is executed on the background thread and needs to be marshaled back to the UI thread to update the ObservableProperty
                    System.Windows.Application.Current.Dispatcher.Invoke(() =>
                    {
                        QqStatus = $"Please use the QQ private chat robot on your mobile phone to send the verification code [{code}]";
                    });
                },
                _bindCts.Token);

            // Binding is successful and OpenID is automatically backfilled (configuration auto-save + refresh notifier)
            Config.NotificationConfig.QqOpenId = openId;
            QqStatus = "Binding successful";
            Toast.Success("QQ binding successful");
        }
        catch (OperationCanceledException)
        {
            // The user actively clicks Cancel
            QqStatus = "Unbound";
        }
        catch (System.Exception ex)
        {
            // Timeout or other error (timeout has been converted to NotifierException by BindAsync)
            QqStatus = $"Binding failed: {ex.Message}";
            Toast.Error($"Binding failed: {ex.Message}");
        }
        finally
        {
            IsBinding = false;
            _bindCts.Dispose();
            _bindCts = null;
        }
    }

    /// <summary>
    /// Cancel binding button: Cancel the WebSocket connection and interrupt the binding process.
    /// </summary>
    [RelayCommand]
    private void OnCancelBindQq()
    {
        _bindCts?.Cancel();
    }

    /// <summary>
    /// Log in to WeChat Clawbot and bind the button. Scan the QR code to log in to obtain the bot_token, and then wait for the user to send a one-time verification code.
    /// Automatically backfill to_user_id and context_token. Cancellation is supported.
    /// </summary>
    [RelayCommand]
    private async Task OnBindWechatClawbot()
    {
        IsWechatClawbotBinding = true;
        WechatClawbotStatus = "Obtaining login QR code...";
        _wechatClawbotBindCts = new CancellationTokenSource();

        try
        {
            // Complete the entire login + binding process first, and then submit all the credentials at once.
            // Avoid leaving the mixed state of "new BotToken + old ToUserId" when canceled/failed midway.
            var login = await WechatClawbotHelper.LoginAsync(
                qrCodeUrl =>
                {
                    System.Windows.Application.Current.Dispatcher.Invoke(() =>
                    {
                        WechatClawbotStatus = "Please use your mobile phone WeChat to scan the QR code to log in to Clawbot";
                        try
                        {
                            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(qrCodeUrl) { UseShellExecute = true });
                        }
                        catch (System.Exception ex)
                        {
                            WechatClawbotStatus = $"Please use your mobile phone WeChat to scan the code to log in to Clawbot (QR code link: {qrCodeUrl})";
                            Logger.LogWarning("Failed to open WeChat Clawbot QR code link: {Ex}", ex.Message);
                        }
                    });
                },
                _wechatClawbotBindCts.Token);

            WechatClawbotStatus = "Login successful, waiting for binding message...";

            var bind = await WechatClawbotHelper.BindAsync(
                login.BotToken,
                login.BaseUrl,
                login.UserId,
                code =>
                {
                    System.Windows.Application.Current.Dispatcher.Invoke(() =>
                    {
                        WechatClawbotStatus = $"Please send Clawbot a verification code [{code}] Complete binding";
                    });
                },
                _wechatClawbotBindCts.Token);

            // Store session token/cursor in independent storage (does not trigger global configuration refresh)
            await WechatClawbotSessionStore.SaveAsync(login.BotToken, bind.ContextToken, bind.GetUpdatesBuf);

            // After all successes, submit the binding credentials once within the scope that suppresses refresh.
            using (_notificationService.SuppressRefreshNotifiers())
            {
                Config.NotificationConfig.WechatClawbotBotToken = login.BotToken;
                Config.NotificationConfig.WechatClawbotBaseUrl = login.BaseUrl;
                Config.NotificationConfig.WechatClawbotToUserId = bind.ToUserId;
            }

            // No need to explicitly refresh - SuppressRefreshNotifiers() already calls RefreshNotifiers() unconditionally on exit,
            // Make sure the notifier reloads the latest context_token from independent storage.
            // There is no need to call it repeatedly here to avoid the second refresh destroying the newly created session and causing the UI to freeze.

            WechatClawbotStatus = "Binding successful";
            Toast.Success("WeChat Clawbot binding successfully");
        }
        catch (OperationCanceledException)
        {
            WechatClawbotStatus = "已取消登录/绑定";
        }
        catch (System.Exception ex)
        {
            WechatClawbotStatus = $"登录/绑定失败：{ex.Message}";
            Toast.Error($"登录/绑定失败：{ex.Message}");
        }
        finally
        {
            IsWechatClawbotBinding = false;
            _wechatClawbotBindCts.Dispose();
            _wechatClawbotBindCts = null;
        }
    }

    /// <summary>
    /// Cancel the WeChat Clawbot login/bind button.
    /// </summary>
    [RelayCommand]
    private void OnCancelBindWechatClawbot()
    {
        _wechatClawbotBindCts?.Cancel();
    }

    /// <summary>
    /// Bind QQ group button. Connect to the QQ gateway, wait for the user to add the robot to the group chat or send a verification code, and automatically backfill the group OpenID.
    /// Supports cancellation (disrupts WebSocket connection when user clicks cancel).
    /// Prompts user to try again upon timeout (60 seconds).
    /// </summary>
    [RelayCommand]
    private async Task OnBindGroupQq()
    {
        if (string.IsNullOrWhiteSpace(Config.NotificationConfig.QqAppId))
        {
            Toast.Error("Please fill in the QQ AppID first");
            return;
        }

        if (string.IsNullOrWhiteSpace(Config.NotificationConfig.QqClientSecret))
        {
            Toast.Error("Please fill in QQ AppSecret first");
            return;
        }

        IsBindingGroup = true;
        QqStatus = "Connecting to QQ gateway...";
        _groupBindCts = new CancellationTokenSource();

        try
        {
            var groupOpenId = await QqWebSocketHelper.BindGroupAsync(
                Config.NotificationConfig.QqAppId,
                Config.NotificationConfig.QqClientSecret,
                code =>
                {
                    // The callback is executed on the background thread and needs to be marshaled back to the UI thread to update the ObservableProperty
                    System.Windows.Application.Current.Dispatcher.Invoke(() =>
                    {
                        QqStatus = $"Please add the robot to the group chat, or send the verification code @robot in the group [{code}]";
                    });
                },
                status =>
                {
                    System.Windows.Application.Current.Dispatcher.Invoke(() =>
                    {
                        QqStatus = status;
                    });
                },
                _groupBindCts.Token);

            // Binding is successful and the group OpenID is automatically backfilled (configuration auto-save + refresh notifier)
            Config.NotificationConfig.QqGroupOpenId = groupOpenId;
            QqStatus = "Group binding successful";
            Toast.Success("QQ group binding successful");
        }
        catch (OperationCanceledException)
        {
            // The user actively clicks Cancel
            QqStatus = "Group binding canceled";
        }
        catch (System.Exception ex)
        {
            // Timeout or other error (timeout has been converted to NotifierException by BindGroupAsync)
            QqStatus = $"Group binding failed: {ex.Message}";
            Toast.Error($"Group binding failed: {ex.Message}");
        }
        finally
        {
            IsBindingGroup = false;
            _groupBindCts?.Dispose();
            _groupBindCts = null;
        }
    }

    /// <summary>
    /// Cancel group QQ binding button: Cancel the WebSocket connection and interrupt the binding process.
    /// </summary>
    [RelayCommand]
    private void OnCancelBindGroupQq()
    {
        _groupBindCts?.Cancel();
    }

    [RelayCommand]
    private async Task OnOpenNotificationEventDocument()
    {
        await Launcher.LaunchUriAsync(new Uri("https://www.bettergi.com/dev/webhook.html#%E4%BA%8B%E4%BB%B6%E5%88%97%E8%A1%A8"));
    }
}
