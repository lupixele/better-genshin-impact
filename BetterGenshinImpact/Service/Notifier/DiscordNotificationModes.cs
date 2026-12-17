using System;

namespace BetterGenshinImpact.Service.Notifier;

/// <summary>
/// Discord notification method.
/// Webhook method uses channel Webhook address push (<see cref="DiscordWebhookNotifier"/>),
/// Bot method uses robot Token + channel ID to push (<see cref="DiscordBotNotifier"/>).
/// </summary>
public static class DiscordNotificationModes
{
    /// <summary>
    /// Channel Webhook Method
    /// </summary>
    public const string Webhook = "Webhook";

    /// <summary>
    /// Bot (Bot API) method
    /// </summary>
    public const string Bot = "Bot";

    /// <summary>
    /// Determine whether the configuration value is robot mode.
    /// The configuration value may come from an old version of the configuration file or be manually modified by the user, so comparisons are made ignoring case.
    /// Fall back to Webhook mode when unrecognized.
    /// </summary>
    public static bool IsBot(string? mode)
    {
        return string.Equals(mode, Bot, StringComparison.OrdinalIgnoreCase);
    }
}
