using BetterGenshinImpact.Service.Interface;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace BetterGenshinImpact.Service;

/// <summary>
/// Temporarily suppresses notification banners for the current Windows user while a standalone task is running, and restores the original settings when the task ends.
/// </summary>
public sealed class WindowsNotificationSuppressionService
{
    /// <summary>
    /// Windows registry path to current user notification settings.
    /// </summary>
    private const string NotificationSettingsRegistryPath =
        @"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings";

    /// <summary>
    /// The name of the setting value used by Windows to control global notification banners; 0 means Do Not Disturb is turned on.
    /// </summary>
    private const string ToastsEnabledValueName = "NOC_GLOBAL_SETTING_TOASTS_ENABLED";

    /// <summary>
    /// Global notification banner enablement value.
    /// </summary>
    private const int ToastsEnabled = 1;

    /// <summary>
    /// Global notification banner disable value.
    /// </summary>
    private const int ToastsDisabled = 0;

    /// <summary>
    /// A special window handle that broadcasts messages to all top-level windows.
    /// </summary>
    private static readonly nint BroadcastWindow = new(0xFFFF);

    /// <summary>
    /// Notifications app rereads Windows messages set by the user.
    /// </summary>
    private const uint WindowsSettingChangedMessage = 0x001A;

    /// <summary>
    /// Current application configuration service.
    /// </summary>
    private readonly IConfigService _configService;

    /// <summary>
    /// Windows notification suppression log.
    /// </summary>
    private readonly ILogger<WindowsNotificationSuppressionService> _logger;

    /// <summary>
    /// Create a Windows notification suppression service.
    /// </summary>
    /// <param name="configService">Current application configuration service. </param>
    /// <param name="logger">Windows notification suppression log. </param>
    public WindowsNotificationSuppressionService(
        IConfigService configService,
        ILogger<WindowsNotificationSuppressionService> logger)
    {
        _configService = configService;
        _logger = logger;
    }

    /// <summary>
    /// Do your best to turn on Windows Do Not Disturb as currently configured; return to scope for recovery when successfully modifying settings.
    /// </summary>
    /// <returns>The recovery scope that needs to be released when the task ends; <see langword="null"/> when no recovery is needed or the opening fails. </returns>
    public IDisposable? TrySuppressForSoloTask()
    {
        if (!_configService.Get().OtherConfig.SuppressWindowsNotificationsDuringSoloTask)
        {
            return null;
        }

        try
        {
            using var settingsKey = Registry.CurrentUser.CreateSubKey(
                NotificationSettingsRegistryPath,
                writable: true);
            if (settingsKey is null)
            {
                _logger.LogWarning("Unable to open Windows notification settings, standalone tasks will continue to run");
                return null;
            }

            var hadOriginalValue = settingsKey.GetValueNames().Contains(
                ToastsEnabledValueName,
                StringComparer.OrdinalIgnoreCase);
            var originalValue = hadOriginalValue
                ? settingsKey.GetValue(ToastsEnabledValueName, ToastsEnabled)
                : null;
            var originalKind = hadOriginalValue
                ? settingsKey.GetValueKind(ToastsEnabledValueName)
                : RegistryValueKind.None;

            if (originalValue is int currentValue && currentValue == ToastsDisabled)
            {
                // The user has originally turned off the notification, does not take ownership of the setting this round, and should not turn it back on when it ends.
                return null;
            }

            settingsKey.SetValue(ToastsEnabledValueName, ToastsDisabled, RegistryValueKind.DWord);
            settingsKey.Flush();
            BroadcastNotificationSettingsChanged();
            _logger.LogInformation("Windows Do Not Disturb is turned on while the independent task is running");
            return new NotificationSuppressionScope(
                hadOriginalValue,
                originalValue,
                originalKind,
                _logger);
        }
        catch (Exception exception)
        {
            // Notification suppression is an accessibility feature, and permissions or system compatibility issues cannot prevent independent task execution.
            _logger.LogWarning(exception, "Turning on Windows Do Not Disturb fails, independent tasks will continue to run");
            return null;
        }
    }

    /// <summary>
    /// Broadcast notification setting changes so that the notification platform and running apps can read the new values ​​as quickly as possible.
    /// </summary>
    private static void BroadcastNotificationSettingsChanged()
    {
        _ = SendNotifyMessage(
            BroadcastWindow,
            WindowsSettingChangedMessage,
            nint.Zero,
            NotificationSettingsRegistryPath);
    }

    /// <summary>
    /// Send messages to the specified window asynchronously to prevent an unresponsive window from blocking independent task startup or cleanup.
    /// </summary>
    /// <param name="windowHandle">Target window handle. </param>
    /// <param name="message">Windows message identifier. </param>
    /// <param name="wParam">The integer parameter of the message. </param>
    /// <param name="lParam">The string parameter of the message. </param>
    /// <returns>Whether the message is successfully placed into the message queue of the target thread. </returns>
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SendNotifyMessage(
        nint windowHandle,
        uint message,
        nint wParam,
        string lParam);

    /// <summary>
    /// Restores only Windows notification settings that were modified by the current independent task and have not been changed by the user again.
    /// </summary>
    private sealed class NotificationSuppressionScope : IDisposable
    {
        /// <summary>
        /// Whether there is a notification setting value before the task starts.
        /// </summary>
        private readonly bool _hadOriginalValue;

        /// <summary>
        /// Notification setting value before the task starts.
        /// </summary>
        private readonly object? _originalValue;

        /// <summary>
        /// Notification setting value type before task starts.
        /// </summary>
        private readonly RegistryValueKind _originalKind;

        /// <summary>
        /// Windows notification suppression log.
        /// </summary>
        private readonly ILogger _logger;

        /// <summary>
        /// Prevent task cleanup and process exit from repeatedly restoring settings at the same time.
        /// </summary>
        private int _disposeState;

        /// <summary>
        /// Create a Windows notification settings recovery scope.
        /// </summary>
        /// <param name="hadOriginalValue">Whether there is a notification setting value before the task starts. </param>
        /// <param name="originalValue">Notification setting value before the task starts. </param>
        /// <param name="originalKind">Notification setting value type before starting the task. </param>
        /// <param name="logger">Windows notification suppression log. </param>
        public NotificationSuppressionScope(
            bool hadOriginalValue,
            object? originalValue,
            RegistryValueKind originalKind,
            ILogger logger)
        {
            _hadOriginalValue = hadOriginalValue;
            _originalValue = originalValue;
            _originalKind = originalKind;
            _logger = logger;
            AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
        }

        /// <summary>
        /// Restore the state before the task started while the notification settings still retain the values ​​written in this round.
        /// </summary>
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposeState, 1) != 0)
            {
                return;
            }

            AppDomain.CurrentDomain.ProcessExit -= OnProcessExit;
            try
            {
                using var settingsKey = Registry.CurrentUser.OpenSubKey(
                    NotificationSettingsRegistryPath,
                    writable: true);
                if (settingsKey is null)
                {
                    _logger.LogWarning("Unable to reopen Windows notification settings to restore the state before the standalone task started");
                    return;
                }

                var currentValue = settingsKey.GetValue(ToastsEnabledValueName, ToastsEnabled);
                if (currentValue is not int currentIntValue || currentIntValue != ToastsDisabled)
                {
                    // Notification settings have been modified by the user or other program during the task, retaining their new selections.
                    _logger.LogInformation("Windows notification settings have changed during task, auto-recovery skipped");
                    return;
                }

                if (_hadOriginalValue && _originalValue is not null)
                {
                    settingsKey.SetValue(ToastsEnabledValueName, _originalValue, _originalKind);
                }
                else
                {
                    settingsKey.DeleteValue(ToastsEnabledValueName, throwOnMissingValue: false);
                }

                settingsKey.Flush();
                BroadcastNotificationSettingsChanged();
                _logger.LogInformation("Standalone task ended, Windows notification settings restored");
            }
            catch (Exception exception)
            {
                // Recovery failures should not disrupt the TaskRunner's key release, mask cleanup, and task lock release.
                _logger.LogWarning(exception, "Restoring Windows notification settings failed");
            }
        }

        /// <summary>
        /// Do your best to restore notification settings when the app exits normally or calls <see cref="Environment.Exit(int)"/>.
        /// </summary>
        /// <param name="sender">Process exit event source. </param>
        /// <param name="eventArgs">Process exit event parameters. </param>
        private void OnProcessExit(object? sender, EventArgs eventArgs)
        {
            Dispose();
        }
    }
}
