using System;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.Service.Notifier;

/// <summary>
/// Discord bot push target type.
/// </summary>
public static class DiscordBotTargetTypes
{
    /// <summary>
    /// push to channel
    /// </summary>
    public const string Channel = "Channel";

    /// <summary>
    /// Push private messages to users
    /// </summary>
    public const string DirectMessage = "DirectMessage";

    /// <summary>
    /// Determine whether the target type is a private message. The configuration may be from an older version or modified manually, so case is ignored.
    /// </summary>
    public static bool IsDirectMessage(string? type)
    {
        return string.Equals(type, DirectMessage, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// Discord bot push target: a channel or a private message recipient.
/// Will be serialized into config.json as a configuration item, so the properties remain simple and readable.
/// </summary>
public partial class DiscordBotTarget : ObservableObject
{
    /// <summary>
    /// Target type, see <see cref="DiscordBotTargetTypes"/> for the value
    /// </summary>
    [ObservableProperty] private string _type = DiscordBotTargetTypes.Channel;

    /// <summary>
    /// Channel ID (channel target) or user ID (direct message target)
    /// </summary>
    [ObservableProperty] private string _id = string.Empty;

    /// <summary>
    /// Display name, such as "server name / #channel name" or "server name / @user".
    /// It is only used for interface display and is not used when pushing.
    /// </summary>
    [ObservableProperty] private string _displayName = string.Empty;

    /// <summary>
    /// No-argument constructor used for configuration deserialization.
    /// </summary>
    public DiscordBotTarget()
    {
    }

    /// <summary>
    /// Create targets by target type, ID and display name.
    /// </summary>
    public DiscordBotTarget(string type, string id, string displayName)
    {
        _type = type;
        _id = id;
        _displayName = displayName;
    }

    /// <summary>
    /// Make a copy for selection and editing on the copy using the dialog box, and the original configuration will not be polluted when canceling.
    /// </summary>
    public DiscordBotTarget Clone()
    {
        return new DiscordBotTarget(Type, Id, DisplayName);
    }
}
