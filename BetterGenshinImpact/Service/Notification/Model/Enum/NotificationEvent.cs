using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace BetterGenshinImpact.Service.Notification.Model.Enum;

public class NotificationEvent(string code, string msg)
{
    private static readonly Lazy<IReadOnlyList<NotificationEvent>> AllEvents = new(() =>
        typeof(NotificationEvent)
            .GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(field => field.FieldType == typeof(NotificationEvent))
            .OrderBy(field => field.MetadataToken)
            .Select(field => field.GetValue(null))
            .OfType<NotificationEvent>()
            .GroupBy(notificationEvent => notificationEvent.Code, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToArray());

    public static readonly NotificationEvent Test = new("notify.test", "Test notification");
    public static readonly NotificationEvent DomainReward = new("domain.reward", "Automatic secret realm rewards");
    public static readonly NotificationEvent DomainStart = new("domain.start", "Automatic secret realm activation");
    public static readonly NotificationEvent DomainEnd = new("domain.end", "Automatic secret realm ends");
    public static readonly NotificationEvent DomainRetry = new("domain.retry", "Automatic secret realm retry");
    public static readonly NotificationEvent LeyLineStart = new("leyline.start", "Automatic leyline flower activation");
    public static readonly NotificationEvent LeyLineEnd = new("leyline.end", "Automatic Leyline Flower End");
    public static readonly NotificationEvent LeyLineInfo = new("leyline.info", "Automatic Leyline Flower Details");
    public static readonly NotificationEvent TaskCancel = new("task.cancel", "Task start");
    public static readonly NotificationEvent TaskError = new("task.error", "Task error");
    public static readonly NotificationEvent GroupStart = new("group.start", "Configuration group startup");
    public static readonly NotificationEvent GroupEnd = new("group.end", "End of configuration group");
    public static readonly NotificationEvent DragonStart = new("dragon.start", "One-stop start");
    public static readonly NotificationEvent DragonEnd = new("dragon.end", "One-stop end");
    public static readonly NotificationEvent TcgStart = new("tcg.start", "The call of the seven saints starts");
    public static readonly NotificationEvent TcgEnd = new("tcg.end", "The call of the seven saints ends");
    public static readonly NotificationEvent AlbumStart = new("album.start", "Automatic audio game album startup");
    public static readonly NotificationEvent AlbumEnd = new("album.end", "Automatic audio game album ends");
    public static readonly NotificationEvent AlbumError = new("album.error", "Automatic audio game album error");
    public static readonly NotificationEvent DailyReward = new("daily.reward", "Check daily reward claim status");
    public static readonly NotificationEvent JsCustom = new("js.custom", "JS custom events");
    public static readonly NotificationEvent JsError = new("js.error", "JS runtime error");
    public static readonly NotificationEvent AutoEatStart = new("autoeat.start", "Automatic medication start");
    public static readonly NotificationEvent AutoEatEnd = new("autoeat.end", "Automatically taking medicine ends");
    public static readonly NotificationEvent AutoEatInfo = new("autoeat.info", "Automatic medication information");

    public static IReadOnlyList<NotificationEvent> GetAll()
    {
        return AllEvents.Value;
    }

    public string Code { get; private set; } = code;
    public string Msg { get; private set; } = msg;
}
