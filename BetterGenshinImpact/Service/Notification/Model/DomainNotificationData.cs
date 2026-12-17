using BetterGenshinImpact.GameTask.AutoDomain;
using BetterGenshinImpact.Service.Notification.Model.Enum;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BetterGenshinImpact.Service.Notification.Model;

public class DomainNotificationData : BaseNotificationData
{
    public AutoDomainParam? Domain { get; set; }

    /// <summary>
    /// When the secret realm is created successfully, the reward will be copied as a snapshot and attached to the message; if there is no reward, the original message will be retained.
    /// </summary>
    public static DomainNotificationData CreateSuccess(NotificationEvent notificationEvent, string message,
        IReadOnlyDictionary<string, int>? rewards)
    {
        // Notifications are sent asynchronously, and reward data is copied to avoid subsequent rounds or tasks from modifying what is being sent.
        var snapshot = rewards is { Count: > 0 } ? new Dictionary<string, int>(rewards) : null;
        return new DomainNotificationData
        {
            Event = notificationEvent.Code,
            Result = NotificationEventResult.Success,
            Message = snapshot == null
                ? message
                : message + Environment.NewLine + string.Join(", ", snapshot.Select(r => $"{r.Key} x{r.Value}")),
            Data = snapshot
        };
    }
}
