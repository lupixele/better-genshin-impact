namespace BetterGenshinImpact.Service.Notifier.Exception;

/// <summary>
/// WeChat Clawbot push session expired abnormally.
/// Trigger condition: sendmessage returns ret=-2 and errmsg contains "prepare failed",
/// It means that the user has not sent a private message to Clawbot in WeChat for more than 12 to 24 hours, and the server refuses to push it.
/// This is not the expiration of the client token, but the server push permission restriction of the WeChat ClawBot protocol.
/// Users need to privately message Clawbot any content on WeChat to reactivate the push channel.
/// </summary>
public sealed class WechatClawbotSessionExpiredException(string message) : NotifierException(message);
