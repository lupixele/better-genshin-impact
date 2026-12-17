using System;
using System.Collections.ObjectModel;
using BetterGenshinImpact.Service.Notifier;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.Service.Notification;

/// <summary>
/// Notify Configuration Manager
/// </summary>
[Serializable]
public partial class NotificationConfig : ObservableObject
{
    /// <summary>
    /// Whether to allow js to send notifications
    /// </summary>
    [ObservableProperty] private bool _jsNotificationEnabled = false;

    /// <summary>
    /// When "none" is passed, no pop-up window will pop up when clicking push.
    /// </summary>
    [ObservableProperty] private string _barkAction = string.Empty;

    [ObservableProperty] private string _barkApiEndpoint = string.Empty;

    /// <summary>
    /// Automatically copy push content below iOS14.5, 1 is turned on
    /// </summary>
    [ObservableProperty] private string _barkAutoCopy = string.Empty;

    /// <summary>
    /// Push badge, can be any number
    /// </summary>
    [ObservableProperty] private int _barkBadge = 1;

    /// <summary>
    /// The notification ringtone plays repeatedly, 1 means it is turned on
    /// </summary>
    [ObservableProperty] private string _barkCall = string.Empty;

    [ObservableProperty] private string _barkCiphertext = string.Empty;

    /// <summary>
    /// Specify the copied content when copying and pushing
    /// </summary>
    [ObservableProperty] private string _barkCopy = string.Empty;

    [ObservableProperty] private string _barkDeviceKeys = string.Empty;

    /// <summary>
    /// Group the messages and the push will be displayed in the notification center by group
    /// </summary>
    [ObservableProperty] private string _barkGroup = "default";

    /// <summary>
    ///     Set custom icon URL for push
    /// </summary>
    [ObservableProperty] private string _barkIcon = string.Empty;

    /// <summary>
    /// Pass 1 to save the push, and pass others without saving the push.
    /// </summary>
    [ObservableProperty] private string _barkIsArchive = "1";

    /// <summary>
    ///     Push interruption level: critical (important warning), active (default value), timeSensitive (time-sensitive notification), passive (only added to the notification list)
    /// </summary>
    [ObservableProperty] private string _barkLevel = "active";

    /// <summary>
    ///     Bark mobile push notification configuration
    /// </summary>
    [ObservableProperty] private bool _barkNotificationEnabled;

    /// <summary>
    ///     Notification Sound
    /// </summary>
    [ObservableProperty] private string _barkSound = "minuet";

    // Bark notification additional parameter configuration

    /// <summary>
    ///     Push subtitle
    /// </summary>
    [ObservableProperty] private string _barkSubtitle = string.Empty;

    /// <summary>
    /// The URL that jumps when you click push
    /// </summary>
    [ObservableProperty] private string _barkUrl = string.Empty;

    /// <summary>
    /// Notification volume of important warnings, value range: 0-10
    /// </summary>
    [ObservableProperty] private int _barkVolume = 5;

    /// <summary>
    ///     DingTalk Webhook Key
    /// </summary>
    [ObservableProperty] private string _dingDingSecret = string.Empty;

    /// <summary>
    ///     dindin notification is enabled or not
    /// </summary>
    [ObservableProperty] private bool _dingDingwebhookNotificationEnabled;

    /// <summary>
    ///     DingTalk Webhook Address
    /// </summary>
    [ObservableProperty] private string _dingdingWebhookUrl = string.Empty;

    /// <summary>
    ///     A summary notification will be sent after the dragon is finished (stamina + commission reward, with stitched screenshots attached)
    /// </summary>
    [ObservableProperty] private bool _dragonEndSummaryEnabled = false;

    // Email notification configuration
    [ObservableProperty] private bool _emailNotificationEnabled;

    [ObservableProperty] private string _fromEmail = string.Empty;

    [ObservableProperty] private string _fromName = string.Empty;


    /// <summary>
    ///     Whether to include screenshots
    /// </summary>
    [ObservableProperty] private bool _includeScreenShot = true;


    [ObservableProperty] private string _notificationEventSubscribe = string.Empty;

    [ObservableProperty] private string _smtpPassword = string.Empty;

    [ObservableProperty] private int _smtpPort;

    [ObservableProperty] private string _smtpServer = string.Empty;

    [ObservableProperty] private string _smtpUsername = string.Empty;


    // Feishu notification
    /// <summary>
    ///     Whether Feishu notifications are enabled
    /// </summary>
    [ObservableProperty] private bool _feishuNotificationEnabled;


    /// <summary>
    ///     Feishu Webhook URL
    /// </summary>
    [ObservableProperty] private string _feishuWebhookUrl = string.Empty;

    [ObservableProperty] private string _feishuAppId = string.Empty;
    [ObservableProperty] private string _feishuAppSecret = string.Empty;


    // OneBot notification
    /// <summary>
    ///     Is OneBot notification enabled?
    /// </summary>
    [ObservableProperty] private bool _OneBotNotificationEnabled;


    /// <summary>
    ///     OneBot notification address
    /// </summary>
    [ObservableProperty] private string _OneBotEndpoint = string.Empty;

    [ObservableProperty] private string _OneBotUserId = string.Empty;
    [ObservableProperty] private string _OneBotGroupId = string.Empty;
    [ObservableProperty] private string _OneBotToken = string.Empty;

    /// <summary>
    ///     Telegram API base URL (optional, leave it blank to use the official API)
    /// </summary>
    [ObservableProperty] private string _telegramApiBaseUrl = string.Empty;

    /// <summary>
    ///     Telegram proxy address (optional, format: http://127.0.0.1:7890)
    /// </summary>
    [ObservableProperty] private string _telegramProxyUrl = "http://127.0.0.1:10809";

    /// <summary>
    ///     Whether to enable Telegram proxy
    /// </summary>
    [ObservableProperty] private bool _telegramProxyEnabled = false;

    /// <summary>
    ///     Telegram Robot Token
    /// </summary>
    [ObservableProperty] private string _telegramBotToken = string.Empty;

    /// <summary>
    ///     Telegram chat ID
    /// </summary>
    [ObservableProperty] private string _telegramChatId = string.Empty;

    // Telegram notifications
    /// <summary>
    ///     Whether Telegram notifications are enabled
    /// </summary>
    [ObservableProperty] private bool _telegramNotificationEnabled;

    [ObservableProperty] private string _toEmail = string.Empty;

    /// <summary>
    /// </summary>
    [ObservableProperty] private bool _webhookEnabled;

    /// <summary>
    /// </summary>
    [ObservableProperty] private string _webhookEndpoint = string.Empty;


    [ObservableProperty] private string _webhookSendTo = string.Empty; // Modify attribute name

    [ObservableProperty] private string _webSocketEndpoint = string.Empty;

    [ObservableProperty] private bool _webSocketNotificationEnabled;

    /// <summary>
    /// Whether windows uwp notifications are enabled
    /// </summary>
    [ObservableProperty] private bool _windowsUwpNotificationEnabled;


    // Enterprise WeChat notification
    /// <summary>
    ///     Whether enterprise WeChat notification is enabled
    /// </summary>
    [ObservableProperty] private bool _workweixinNotificationEnabled;


    /// <summary>
    ///     Enterprise WeChat notification notification address
    /// </summary>
    [ObservableProperty] private string _workweixinWebhookUrl = string.Empty;


    /// <summary>
    ///     xx message push notification API key
    /// </summary>
    [ObservableProperty] private string _xxtuiApiKey = string.Empty;

    /// <summary>
    ///     xx information push notification channel (WX_MP, WX_QY_ROBOT, DING_ROBOT, BARK)
    /// </summary>
    [ObservableProperty] private string _xxtuiChannels = "WX_MP";

    /// <summary>
    ///     xx information push notification source
    /// </summary>
    [ObservableProperty] private string _xxtuiFrom = "BetterGI";

    /// <summary>
    ///     Whether push notifications are enabled
    /// </summary>
    [ObservableProperty] private bool _xxtuiNotificationEnabled;

    /// <summary>
    ///     Whether Discord push notifications are enabled.
    ///     This is the master switch for Discord notifications, shared by Webhook and Bot;
    ///     Attribute names retain historical naming to avoid invalidation of old configuration files.
    /// </summary>
    [ObservableProperty] private bool _discordWebhookNotificationEnabled;

    /// <summary>
    ///     Discord notification method: Webhook (channel Webhook) or Bot (bot Token + channel ID)
    /// </summary>
    [ObservableProperty] private string _discordNotificationMode = DiscordNotificationModes.Webhook;

    /// <summary>
    ///     Discord Bot Token (Bot method)
    /// </summary>
    [ObservableProperty] private string _discordBotToken = string.Empty;

    /// <summary>
    ///     Discord bot push target list (Bot method).
    ///     Channels and private messages can be mixed and pushed item by item; failure of one item will not affect other items.
    /// </summary>
    [ObservableProperty] private ObservableCollection<DiscordBotTarget> _discordBotTargets = [];

    /// <summary>
    ///     Discord bot message format: Plain (plain text) or Embed (embedded card)
    /// </summary>
    [ObservableProperty] private string _discordBotMessageFormat = DiscordBotMessageFormats.Plain;

    /// <summary>
    ///     Discord Webhook address
    /// </summary>
    [ObservableProperty] private string _discordWebhookUrl = string.Empty;

    /// <summary>
    ///     Discord Webhook Username
    /// </summary>
    [ObservableProperty] private string _discordWebhookUsername = "BetterGI·Better Genshin Impact";

    /// <summary>
    ///     Discord Webhook avatar address
    ///     Default url from https://www.bettergi.com/
    /// </summary>
    [ObservableProperty] private string _discordWebhookAvatarUrl =
        "https://img.alicdn.com/imgextra/i2/2042484851/O1CN01LQfLIG1lhoEZwz1Gt_!!2042484851.png";

    ///     Discord Webhook Image Encoding
    /// </summary>
    [ObservableProperty] private string _discordWebhookImageEncoder = "Jpeg";
    
    /// <summary>
    ///     Whether ServerChan notification is enabled
    /// </summary>
    [ObservableProperty] private bool _serverChanNotificationEnabled;

    /// <summary>
    ///     ServerChan SendKey
    /// </summary>
    [ObservableProperty] private string _serverChanSendKey = string.Empty;

    /// <summary>
    ///     Whether MeoW notifications are enabled
    /// </summary>
    [ObservableProperty] private bool _meowNotificationEnabled;

    /// <summary>
    ///     MeoW user nickname
    /// </summary>
    [ObservableProperty] private string _meowNickname = string.Empty;

    /// <summary>
    ///     MeoW message header (optional, path parameter)
    /// </summary>
    [ObservableProperty] private string _meowTitle = string.Empty;

    /// <summary>
    ///     Whether Gotify notifications are enabled
    /// </summary>
    [ObservableProperty] private bool _gotifyNotificationEnabled;

    /// <summary>
    ///     Gotify service address
    /// </summary>
    [ObservableProperty] private string _gotifyUrl = string.Empty;

    /// <summary>
    ///     Gotify service APP Token
    /// </summary>
    [ObservableProperty] private string _gotifyAppToken = string.Empty;

    /// <summary>
    ///     Gotify notification priority
    /// </summary>
    [ObservableProperty] private int _gotifyNotifyLevel = 3;

    /// <summary>
    ///     Whether QQ notification is enabled
    /// </summary>
    [ObservableProperty] private bool _qqNotificationEnabled;

    /// <summary>
    ///     QQ Open Platform AppID
    /// </summary>
    [ObservableProperty] private string _qqAppId = string.Empty;

    /// <summary>
    ///     QQ Open Platform AppSecret
    /// </summary>
    [ObservableProperty] private string _qqClientSecret = string.Empty;

    /// <summary>
    ///     User’s C2C OpenID (single chat scenario)
    /// </summary>
    [ObservableProperty] private string _qqOpenId = string.Empty;

    /// <summary>
    ///     Group chat OpenID (group chat scenario)
    /// </summary>
    [ObservableProperty] private string _qqGroupOpenId = string.Empty;

    [ObservableProperty] private string _qqMessageFormat = "text";

    /// <summary>
    ///     Whether WeChat Clawbot notification is enabled
    /// </summary>
    [ObservableProperty] private bool _wechatClawbotNotificationEnabled;

    /// <summary>
    ///     The bot_token obtained by scanning the QR code to log in with WeChat Clawbot
    /// </summary>
    [ObservableProperty] private string _wechatClawbotBotToken = string.Empty;

    /// <summary>
    ///     WeChat Clawbot pushes the target user ID (automatically obtained after the user sends a message to the robot)
    /// </summary>
    [ObservableProperty] private string _wechatClawbotToUserId = string.Empty;

    /// <summary>
    ///     WeChat Clawbot API base address (login response baseurl; when empty, use the default https://ilinkai.weixin.qq.com）
    /// </summary>
    [ObservableProperty] private string _wechatClawbotBaseUrl = string.Empty;
}