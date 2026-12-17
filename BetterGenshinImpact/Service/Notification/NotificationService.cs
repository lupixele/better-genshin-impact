using System;
using System.Net.Http;
using BetterGenshinImpact.Infrastructure.Network;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Infrastructure.Temp;
using BetterGenshinImpact.Service.Notification.Model;
using BetterGenshinImpact.Service.Notification.Model.Enum;
using BetterGenshinImpact.Service.Notifier;
using BetterGenshinImpact.Service.Notifier.Exception;
using BetterGenshinImpact.Service.Notifier.Interface;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace BetterGenshinImpact.Service.Notification;

/// <summary>
///     Notification service class, manages and distributes various notifications
/// </summary>
public class NotificationService : IHostedService, IDisposable
{
    private readonly NotifierManager _notifierManager;
    private readonly GameRuntimeService _gameRuntimeService;

    /// <summary>
    ///     Injected configuration root, notification configuration is read from here
    /// </summary>
    private readonly AllConfig _config;

    private readonly HttpClient _notifyHttpClient;
    private readonly CancellationTokenSource? _webSocketCts;

    /// <summary>
    ///     Temporary file service, into which images for Windows notifications are written.
    /// </summary>
    private readonly ITempFileService _tempFileService;

    /// <summary>
    ///     Name the HttpClient factory, and the clients of each notification channel follow the global network settings
    /// </summary>
    private readonly IHttpClientFactory _httpClientFactory;

    // Cache configuration object reference
    private NotificationConfig? _notificationConfig;

    /// <summary>
    ///     Constructor
    /// </summary>
    public NotificationService(NotifierManager notifierManager, GameRuntimeService gameRuntimeService, AllConfig config,
        ITempFileService tempFileService, IHttpClientFactory httpClientFactory)
    {
        _notifierManager = notifierManager ?? throw new ArgumentNullException(nameof(notifierManager));
        _gameRuntimeService = gameRuntimeService;
        _config = config;
        _tempFileService = tempFileService;
        _httpClientFactory = httpClientFactory;
        _notifyHttpClient = httpClientFactory.CreateClient(HttpClientNames.Notification);
        _webSocketCts = new CancellationTokenSource();
    }

    /// <summary>
    ///     Release resources
    /// </summary>
    public void Dispose()
    {
        // First release all notifiers (including WeChat Clawbot background long polling session), and then release the shared HttpClient
        _notifierManager.RemoveAllNotifiers();
        // _webSocketCts?.Cancel();
        _webSocketCts?.Dispose();
        _notifyHttpClient?.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>
    ///     Initialize all notifiers when the service starts
    /// </summary>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _notificationConfig = _config.NotificationConfig;
        InitializeNotifiers();
        return Task.CompletedTask;
    }

    /// <summary>
    ///     Cancel WebSocket connection when service is stopped
    /// </summary>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        _webSocketCts?.Cancel();
        return Task.CompletedTask;
    }

    /// <summary>
    ///     Obtain the NotificationService singleton instance (resolved through the DI container and retained as a static forwarding entry)
    /// </summary>
    public static NotificationService Instance()
    {
        return App.GetService<NotificationService>()
               ?? throw new InvalidOperationException("NotificationService not initialized in container");
    }

    /// <summary>
    ///     Initialize all notifiers
    ///     Note: When adding a new notification channel, you need to add the corresponding initialization method call here
    /// </summary>
    private void InitializeNotifiers()
    {
        if (_notificationConfig == null) _notificationConfig = _config.NotificationConfig;

        // Initialize various notifiers
        InitializeWebhookNotifier();
        InitializeWindowsUwpNotifier();
        InitializeFeishuNotifier();
        InitializeOneBotNotifier();
        InitializeWorkWeixinNotifier();
        InitializeWebSocketNotifier();
        InitializeBarkNotifier();
        InitializeEmailNotifier();
        InitializeDingDingNotifier();
        InitializeTelegramNotifier();
        InitializeXxtuiNotifier();
        InitializeDiscordNotifier();
        InitializeServerChanNotifier();
        InitializeMeowNotifier();
        InitializeGotifyNotifier();
        InitializeQqNotifier();
        InitializeWechatClawbotNotifier();

        // When adding a new notification channel, add the corresponding initialization method call here
    }

    // =================== Various notifier initialization methods ===================
    // When adding a new notification channel, refer to the following template to create a new initialization method

    /// <summary>
    ///     Initialize Webhook Notifier
    /// </summary>
    private void InitializeWebhookNotifier()
    {
        if (_notificationConfig?.WebhookEnabled == true)
            _notifierManager.RegisterNotifier(new WebhookNotifier(_notifyHttpClient, _notificationConfig));
    }

    /// <summary>
    ///     Initialize Windows UWP Notifier
    /// </summary>
    private void InitializeWindowsUwpNotifier()
    {
        if (_notificationConfig?.WindowsUwpNotificationEnabled == true)
        {
            _notifierManager.RegisterNotifier(new WindowsUwpNotifier(_tempFileService));
        }
    }

    /// <summary>
    ///     Initialize Feishu Notifier
    /// </summary>
    private void InitializeFeishuNotifier()
    {
        if (_notificationConfig?.FeishuNotificationEnabled == true)
            _notifierManager.RegisterNotifier(new FeishuNotifier(
                _notifyHttpClient,
                _notificationConfig.FeishuWebhookUrl,
                _notificationConfig.FeishuAppId,
                _notificationConfig.FeishuAppSecret
            ));
    }

    /// <summary>
    ///     Initialize the OneBot notifier
    /// </summary>
    private void InitializeOneBotNotifier()
    {
        if (_notificationConfig?.OneBotNotificationEnabled == true)
            _notifierManager.RegisterNotifier(new OneBotNotifier(
                _notifyHttpClient,
                _notificationConfig.OneBotEndpoint,
                _notificationConfig.OneBotUserId,
                _notificationConfig.OneBotGroupId,
                _notificationConfig.OneBotToken
            ));
    }

    /// <summary>
    ///     Initialize the enterprise WeChat notifier
    /// </summary>
    private void InitializeWorkWeixinNotifier()
    {
        if (_notificationConfig?.WorkweixinNotificationEnabled == true)
        {
            _notifierManager.RegisterNotifier(new WorkWeixinNotifier(
                _notifyHttpClient,
                _notificationConfig.WorkweixinWebhookUrl
            ));
        }
    }

    /// <summary>
    ///     Initialize WebSocket notifier
    /// </summary>
    private void InitializeWebSocketNotifier()
    {
        if (_notificationConfig?.WebSocketNotificationEnabled == true)
        {
            var jsonSerializerOptions = new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
            };

            _notifierManager.RegisterNotifier(new WebSocketNotifier(
                _notificationConfig.WebSocketEndpoint,
                jsonSerializerOptions,
                _webSocketCts ?? new CancellationTokenSource()
            ));
        }
    }

    /// <summary>
    ///     Initialize Bark notifier
    /// </summary>
    private void InitializeBarkNotifier()
    {
        if (_notificationConfig?.BarkNotificationEnabled == true)
        {
            _notifierManager.RegisterNotifier(new BarkNotifier(
                _httpClientFactory.CreateClient(HttpClientNames.Notification),
                _notificationConfig.BarkDeviceKeys,
                _notificationConfig.BarkApiEndpoint,
                _notificationConfig.BarkGroup,
                _notificationConfig.BarkSound,
                _notificationConfig.BarkIcon
            ));
        }
    }

    /// <summary>
    ///     Initialize email notifier
    /// </summary>
    private void InitializeEmailNotifier()
    {
        if (_notificationConfig?.EmailNotificationEnabled == true)
        {
            _notifierManager.RegisterNotifier(new EmailNotifier(
                _notificationConfig.SmtpServer,
                _notificationConfig.SmtpPort,
                _notificationConfig.SmtpUsername,
                _notificationConfig.SmtpPassword,
                _notificationConfig.FromEmail,
                _notificationConfig.FromName,
                _notificationConfig.ToEmail
            ));
        }
    }

    /// <summary>
    ///     Initialize DingTalk Notifier
    /// </summary>
    private void InitializeDingDingNotifier()
    {
        if (_notificationConfig?.DingDingwebhookNotificationEnabled == true &&
            !string.IsNullOrEmpty(_notificationConfig.DingdingWebhookUrl) &&
            !string.IsNullOrEmpty(_notificationConfig.DingDingSecret))
        {
            _notifierManager.RegisterNotifier(new DingDingWebhook(
                _notifyHttpClient,
                _notificationConfig.DingdingWebhookUrl,
                _notificationConfig.DingDingSecret
            ));
        }
    }

    /// <summary>
    ///     Initialize Telegram notifier
    /// </summary>
    private void InitializeTelegramNotifier()
    {
        if (_notificationConfig?.TelegramNotificationEnabled == true)
        {
            // When the Telegram independent proxy is enabled, the notifier builds its own client with a proxy, otherwise a shared client that follows the global network settings is used.
            _notifierManager.RegisterNotifier(new TelegramNotifier(
                _notificationConfig.TelegramProxyEnabled ? null : _notifyHttpClient,
                _notificationConfig.TelegramBotToken,
                _notificationConfig.TelegramChatId,
                _notificationConfig.TelegramApiBaseUrl,
                _notificationConfig.TelegramProxyUrl,
                _notificationConfig.TelegramProxyEnabled
            ));
        }
    }

    /// <summary>
    ///     Initialize information push notifier
    /// </summary>
    private void InitializeXxtuiNotifier()
    {
        if (_notificationConfig?.XxtuiNotificationEnabled != true) return;

        var channels = ParseXxtuiChannels(_notificationConfig.XxtuiChannels);

        _notifierManager.RegisterNotifier(new XxtuiNotifier(
            _httpClientFactory.CreateClient(HttpClientNames.Notification),
            _notificationConfig.XxtuiApiKey,
            _notificationConfig.XxtuiFrom,
            channels
        ));
    }

    /// <summary>
    ///     Initialize the Discord notifier.
    ///     Select one of the two configured Discord notification methods to register: Webhook method to use channel Webhook address,
    ///     Bot way to use robot Token + push target list. The two are mutually exclusive to prevent the same notification from being pushed twice.
    /// </summary>
    private void InitializeDiscordNotifier()
    {
        if (_notificationConfig?.DiscordWebhookNotificationEnabled != true) return;

        if (DiscordNotificationModes.IsBot(_notificationConfig.DiscordNotificationMode))
        {
            _notifierManager.RegisterNotifier(new DiscordBotNotifier(
                _notifyHttpClient,
                _notificationConfig.DiscordBotToken,
                _notificationConfig.DiscordBotTargets,
                _notificationConfig.DiscordBotMessageFormat,
                _notificationConfig.DiscordWebhookImageEncoder
            ));
            return;
        }

        _notifierManager.RegisterNotifier(new DiscordWebhookNotifier(
            _notifyHttpClient,
            _notificationConfig.DiscordWebhookUrl,
            _notificationConfig.DiscordWebhookUsername,
            _notificationConfig.DiscordWebhookAvatarUrl,
            _notificationConfig.DiscordWebhookImageEncoder
        ));
    }

    /// <summary>
    /// Initialize ServerChan notifier
    /// </summary>
    private void InitializeServerChanNotifier()
    {
        if (_notificationConfig?.ServerChanNotificationEnabled != true) return;

        _notifierManager.RegisterNotifier(new ServerChanNotifier(
            _notifyHttpClient,
            _notificationConfig.ServerChanSendKey
        ));
    }

    /// <summary>
    /// Initialize the MeoW notifier
    /// </summary>
    private void InitializeMeowNotifier()
    {
        if (_notificationConfig?.MeowNotificationEnabled != true) return;

        _notifierManager.RegisterNotifier(new MeowNotifier(
            _notifyHttpClient,
            _notificationConfig.MeowNickname,
            _notificationConfig.MeowTitle
        ));
    }

    /// <summary>
    /// Initialize the Gotify notifier.
    /// </summary>
    private void InitializeGotifyNotifier()
    {
        if (_notificationConfig?.GotifyNotificationEnabled != true) return;

        _notifierManager.RegisterNotifier(new GotifyNotifier(
            _notifyHttpClient,
            _notificationConfig.GotifyUrl,
            _notificationConfig.GotifyAppToken,
            _notificationConfig.GotifyNotifyLevel
        ));
    }

    /// <summary>
    ///     Initialize QQ notifier
    /// </summary>
    private void InitializeQqNotifier()
    {
        if (_notificationConfig?.QqNotificationEnabled != true) return;

        _notifierManager.RegisterNotifier(new QqNotifier(
            _notifyHttpClient,
            _notificationConfig.QqAppId,
            _notificationConfig.QqClientSecret,
            _notificationConfig.QqOpenId,
            _notificationConfig.QqGroupOpenId,
            _notificationConfig.QqMessageFormat
        ));
    }

    /// <summary>
    ///     Initialize WeChat Clawbot Notifier
    /// </summary>
    private void InitializeWechatClawbotNotifier()
    {
        if (_notificationConfig?.WechatClawbotNotificationEnabled != true) return;

        // WeChat session status (context_token / get_updates_buf) shares the same User/WechatClawbot file across processes.
        // Only the primary instance (Primary) starts the long polling session to prevent multiple instances such as desktop clones from concurrently advancing old cursors and causing tokens to overwrite each other.
        // The child instance still registers the notifier and retains the ability to send (read the latest context_token from shared storage).
        _notifierManager.RegisterNotifier(new WechatClawbotNotifier(
            _notifyHttpClient,
            _notificationConfig,
            IsPrimaryInstance()
        ));
    }

    /// <summary>
    ///     Whether it is the BetterGI primary instance (Primary). Desktop clones/WebView and other sub-instances do not maintain WeChat long polling sessions.
    /// </summary>
    private static bool IsPrimaryInstance()
    {
        try
        {
            var bootstrap = BetterGenshinImpact.Service.Instance.InstanceBootstrap.Current;
            return bootstrap == null || bootstrap.Context.IsRoot;
        }
        catch (System.Exception)
        {
            // Defaults to the main instance behavior when unable to determine, to avoid accidental disabling in single instance scenarios.
            return true;
        }
    }

    /// <summary>
    ///     Parse information push notification channel configuration
    /// </summary>
    private static XxtuiChannel[] ParseXxtuiChannels(string channelsStr)
    {
        if (string.IsNullOrEmpty(channelsStr)) return new[] { XxtuiChannel.WX_MP };

        var channelStrings = channelsStr.Split(',');
        var validChannels = new XxtuiChannel[channelStrings.Length];
        var validCount = 0;

        foreach (var channel in channelStrings)
            if (Enum.TryParse<XxtuiChannel>(channel.Trim(), out var parsedChannel))
                validChannels[validCount++] = parsedChannel;

        if (validCount < channelStrings.Length) Array.Resize(ref validChannels, validCount);

        return validChannels.Length > 0 ? validChannels : new[] { XxtuiChannel.WX_MP };
    }

    /// <summary>
    ///     Refresh all notifiers
    ///     After the configuration is changed, call this method to apply the new configuration.
    /// </summary>
    public void RefreshNotifiers()
    {
        // Suppress refresh during batch submission, and refresh once after submission is completed to avoid triggering multiple notifier rebuilds on a field-by-field basis.
        if (_suppressRefresh)
        {
            _refreshPending = true;
            return;
        }

        _notificationConfig = _config.NotificationConfig;
        _notifierManager.RemoveAllNotifiers();
        InitializeNotifiers();
    }

    /// <summary>
    ///     Whether it is in the batch submission suppressed refresh state
    /// </summary>
    private bool _suppressRefresh;

    /// <summary>
    ///     Whether there are any markers to be refreshed during suppression
    /// </summary>
    private bool _refreshPending;

    /// <summary>
    ///     Suppress field-by-field refresh when updating notification configurations in batches (such as WeChat Clawbot binding credentials).
    ///     After the submission is completed, it is refreshed uniformly to ensure that the notifier reads the complete configuration set.
    /// </summary>
    public IDisposable SuppressRefreshNotifiers()
    {
        _suppressRefresh = true;
        return new RefreshSuppression(this);
    }

    private sealed class RefreshSuppression(NotificationService service) : IDisposable
    {
        public void Dispose()
        {
            service._suppressRefresh = false;
            service._refreshPending = false;
            // Binding is an active user operation, and the notifier must be refreshed even if the credentials have not changed.
            // To ensure the session loads the latest context_token/get_updates_buf from independent storage.
            service.RefreshNotifiers();
        }
    }

    /// <summary>
    ///     Test a specified type of notifier
    /// </summary>
    public async Task<NotificationTestResult> TestNotifierAsync<T>() where T : INotifier
    {
        var testData = CreateTestNotificationData();
        try
        {
            // The test is sent through the manager entrance and included in the in-transit lease count to avoid releasing notifier resources during sending.
            var error = await _notifierManager.SendTestAsync<T>(testData);
            return error == null ? NotificationTestResult.Success() : NotificationTestResult.Error(error);
        }
        catch (NotifierException ex)
        {
            return NotificationTestResult.Error(ex.Message);
        }
        catch (Exception ex)
        {
            return NotificationTestResult.Error($"An unknown error occurred while testing notifications: {ex.Message}");
        }
        finally
        {
            testData.Screenshot?.Dispose();
            testData.Screenshot = null;
        }
    }

    /// <summary>
    ///     Create notification data for testing
    /// </summary>
    private BaseNotificationData CreateTestNotificationData()
    {
        var testData = new BaseNotificationData
        {
            Event = NotificationEvent.Test.Code,
            Result = NotificationEventResult.Success,
            Message = "This is a test notification message"
        };

        // The screenshot is only attached when the screenshot is started; the running environment is only read here once and is not cached.
        if (_gameRuntimeService.Current is { } runtime)
        {
            try
            {
                using var capture = runtime.CaptureToRectArea();
                testData.Screenshot = capture.CacheImage.Clone();
            }
            catch (Exception ex)
            {
                TaskControl.Logger.LogWarning(ex, "Failed to obtain test notification screenshot");
            }
        }

        return testData;
    }

    /// <summary>
    ///     Send notification to all notifiers (asynchronous method)
    /// </summary>
    public async Task NotifyAllNotifiersAsync(BaseNotificationData notificationData)
    {
        if (notificationData == null) throw new ArgumentNullException(nameof(notificationData));

        if (!ShouldSendNotification(notificationData.Event))
        {
            // When the subscription is closed, the screenshot passed in by the caller also needs to be released to avoid long-term leakage.
            notificationData.Screenshot?.Dispose();
            notificationData.Screenshot = null;
            return;
        }

        try
        {
            AddScreenshotIfNeeded(notificationData);
            await _notifierManager.SendNotificationToAllAsync(notificationData);
        }
        catch (Exception ex)
        {
            TaskControl.Logger.LogError(ex, "An error occurred while sending notification");
        }
        finally
        {
            // Regardless of whether the screenshot is passed in by the caller or added here, it will be released and the reference will be cleared after the sending is completed.
            notificationData.Screenshot?.Dispose();
            notificationData.Screenshot = null;
        }
    }

    /// <summary>
    ///     Determine whether this type of notification should be sent
    /// </summary>
    private bool ShouldSendNotification(string eventCode)
    {
        return NotificationEventSubscriptionHelper.ShouldSendNotification(
            _notificationConfig?.NotificationEventSubscribe,
            eventCode);
    }

    /// <summary>
    ///     Add screenshots to notifications if needed
    /// </summary>
    private void AddScreenshotIfNeeded(BaseNotificationData notificationData)
    {
        if (_notificationConfig?.IncludeScreenShot != true || notificationData.Screenshot != null)
        {
            return;
        }

        try
        {
            var mat = TaskControl.CaptureGameImageNoRetry(_gameRuntimeService.Current?.Capture);
            if (mat != null)
            {
                using var imageRegion = new ImageRegion(mat, 0, 0);
                notificationData.Screenshot = imageRegion.CacheImage.Clone();
            }
        }
        catch (Exception ex)
        {
            TaskControl.Logger.LogDebug(ex, "Supplementary notification screenshot failed");
        }
    }

    /// <summary>
    ///     Send notification to all notifiers (non-blocking method)
    /// </summary>
    public void NotifyAllNotifiers(BaseNotificationData notificationData)
    {
        if (notificationData == null) throw new ArgumentNullException(nameof(notificationData));

        Task.Run(async () =>
        {
            try
            {
                await NotifyAllNotifiersAsync(notificationData);
            }
            catch (Exception ex)
            {
                TaskControl.Logger.LogError(ex, "An error occurred while sending notification in the background");
            }
        });
    }
}
