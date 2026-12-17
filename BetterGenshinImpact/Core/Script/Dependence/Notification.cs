using System;
using System.Collections.Generic;
using System.Linq;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.Service.Notification;
using BetterGenshinImpact.Service.Notification.Model.Enum;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Core.Script.Dependence;

public class Notification
{
  /// <summary>
  /// Configuration root, used to read JS notification switches
  /// </summary>
  private readonly AllConfig _config;

  /// <summary>
  /// Create a script to notify the host
  /// </summary>
  /// <param name="config">Configuration root (passed in by EngineExtend.InitHost) </param>
  public Notification(AllConfig config)
  {
      _config = config;
  }

    private readonly ILogger<Notification> _logger = App.GetLogger<Notification>();
    private readonly TimeSpan _timeWindow = TimeSpan.FromMinutes(1);
    private readonly int _maxNotifications = 5;
    private readonly Queue<DateTime> _callRecords = new();
    
    private static readonly string[] _forbiddenPatterns =
    [
        "<script>", "http://", "https://"
    ];
    
    private bool CheckNotificationPermission()
    {
        try
        {
            var currentProject = RunnerContext.Instance.CurrentScriptProject;
            return _config.NotificationConfig.JsNotificationEnabled &&
                   (currentProject?.AllowJsNotification ?? true);
        }
        catch
        {
            return false;
        }
    }

    private bool ValidateContent(string message)   // Messages longer than 500 characters are not allowed
    {
        if (message.Length > 500) return false;
    
        return !_forbiddenPatterns
            .Any(p => message.IndexOf(p, StringComparison.OrdinalIgnoreCase) >= 0);
    }
    
    private bool CheckRateLimit()   // Frequent messaging is not allowed
    {
        var now = DateTime.Now;
        while (_callRecords.TryPeek(out var time) && now - time > _timeWindow)
        {
            _callRecords.Dequeue();
        }

        if (_callRecords.Count >= _maxNotifications)
        {
            return false;
        }

        _callRecords.Enqueue(now);
        return true;
    }
    
    /// <summary>
    /// Send success notification
    /// </summary>
    /// <param name="message">Notification message</param>
    public void Send(string message)
    {
        if (!CheckNotificationPermission())
        {
            _logger.LogWarning("JS notification is turned off and the message is intercepted:" + message);
            return;
        }
        if (!CheckRateLimit())
        {
            _logger.LogWarning("The notification frequency exceeds the limit and the message is intercepted:" + message);
            return;
        }
        if (!ValidateContent(message))
        {
            _logger.LogWarning("The content of the notification is illegal and the message is intercepted:" + message);
            return;
        }
        Notify.Event(NotificationEvent.JsCustom).Send(message);
        _logger.LogInformation("Notification sent successfully:" + message);
    }

    /// <summary>
    /// Send error notification
    /// </summary>
    /// <param name="message">Notification message</param>
    public void Error(string message)
    {
        if (!CheckNotificationPermission())
        {
            _logger.LogWarning("JS notification is turned off and the message is intercepted:" + message);
            return;
        }
        if (!CheckRateLimit())
        {
            _logger.LogWarning("The notification frequency exceeds the limit and the message is intercepted:" + message);
            return;
        }

        if (!ValidateContent(message))
        {
            _logger.LogWarning("The content of the notification is illegal and the message is intercepted:" + message);
            return;
        }
        Notify.Event(NotificationEvent.JsError).Error(message);
        _logger.LogInformation("Error notification sent successfully:" + message);
    }
}