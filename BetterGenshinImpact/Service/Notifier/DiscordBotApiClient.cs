using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Service.Notifier.Exception;

namespace BetterGenshinImpact.Service.Notifier;

/// <summary>
/// Discord server information
/// </summary>
public sealed record DiscordGuildInfo(string Id, string Name);

/// <summary>
/// Discord channel information
/// </summary>
public sealed record DiscordChannelInfo(string Id, string Name, int Type, string? ParentId, int Position);

/// <summary>
/// Discord server member information
/// </summary>
public sealed record DiscordMemberInfo(string Id, string DisplayName);

/// <summary>
/// Discord channel type constants
/// </summary>
public static class DiscordChannelTypes
{
    public const int GuildText = 0;
    public const int GuildVoice = 2;
    public const int GuildCategory = 4;
    public const int GuildAnnouncement = 5;
    public const int GuildStageVoice = 13;
    public const int GuildForum = 15;

    /// <summary>
    /// Whether this type of channel can send messages directly.
    /// Forum (15) needs to create posts first, voice (2) is not a message channel, and category (4) is just a group title.
    /// </summary>
    public static bool CanSendMessage(int type)
    {
        return type is GuildText or GuildAnnouncement;
    }
}

/// <summary>
/// Discord bot REST API client: used to list servers/channels/members, and parse private message channels.
/// ref: https://discord.com/developers/docs/reference
/// </summary>
public sealed class DiscordBotApiClient
{
    private const string ApiBase = "https://discord.com/api/v10";

    /// <summary>
    /// Maximum number of members pulled at a time (maximum allowed by Discord)
    /// </summary>
    private const int MemberPageSize = 1000;

    /// <summary>
    /// The maximum number of times a member can turn pages to prevent the interface from being blocked by a large server.
    /// </summary>
    private const int MaxMemberPages = 10;

    private readonly HttpClient _httpClient;
    private readonly string _botToken;

    /// <summary>
    /// Use the shared HttpClient and robot Token to create a client. The Token will remove leading and trailing spaces.
    /// </summary>
    public DiscordBotApiClient(HttpClient httpClient, string botToken)
    {
        _httpClient = httpClient;
        _botToken = botToken?.Trim() ?? string.Empty;
    }

    /// <summary>
    /// List the servers the bot is on.
    /// </summary>
    public async Task<List<DiscordGuildInfo>> GetGuildsAsync(CancellationToken ct = default)
    {
        using var root = await SendAsync(HttpMethod.Get, "/users/@me/guilds", null, ct);
        var result = new List<DiscordGuildInfo>();
        foreach (var item in root.RootElement.EnumerateArray())
        {
            result.Add(new DiscordGuildInfo(
                GetString(item, "id"),
                GetString(item, "name")));
        }

        return result;
    }

    /// <summary>
    /// List all channels of the specified server (including classification nodes for two-level grouping by the upper layer).
    /// </summary>
    public async Task<List<DiscordChannelInfo>> GetGuildChannelsAsync(string guildId, CancellationToken ct = default)
    {
        using var root = await SendAsync(HttpMethod.Get, $"/guilds/{guildId}/channels", null, ct);
        var result = new List<DiscordChannelInfo>();
        foreach (var item in root.RootElement.EnumerateArray())
        {
            result.Add(new DiscordChannelInfo(
                GetString(item, "id"),
                GetString(item, "name"),
                item.TryGetProperty("type", out var type) && type.TryGetInt32(out var typeValue) ? typeValue : 0,
                item.TryGetProperty("parent_id", out var parent) && parent.ValueKind == JsonValueKind.String
                    ? parent.GetString()
                    : null,
                item.TryGetProperty("position", out var position) && position.TryGetInt32(out var positionValue)
                    ? positionValue
                    : 0));
        }

        return result;
    }

    /// <summary>
    /// List members of the specified server, used to select private message recipients.
    /// The bot needs to enable the GUILD_MEMBERS privilege intent, otherwise Discord will return 403.
    /// </summary>
    public async Task<List<DiscordMemberInfo>> GetGuildMembersAsync(string guildId, CancellationToken ct = default)
    {
        var result = new List<DiscordMemberInfo>();
        var after = string.Empty;

        for (var page = 0; page < MaxMemberPages; page++)
        {
            var path = $"/guilds/{guildId}/members?limit={MemberPageSize}";
            if (!string.IsNullOrEmpty(after))
            {
                path += $"&after={after}";
            }

            using var root = await SendAsync(HttpMethod.Get, path, null, ct, MemberAccessHint);
            var count = 0;
            foreach (var item in root.RootElement.EnumerateArray())
            {
                count++;
                var user = item.TryGetProperty("user", out var userElement) ? userElement : default;
                var id = GetString(user, "id");
                if (string.IsNullOrEmpty(id))
                {
                    continue;
                }

                after = id;
                result.Add(new DiscordMemberInfo(id, BuildMemberDisplayName(item, user)));
            }

            // If it is less than one page, it means it has been taken out.
            if (count < MemberPageSize)
            {
                break;
            }
        }

        return result;
    }

    /// <summary>
    /// Get (or create) a private message channel with the specified user and return the channel ID.
    /// Discord will only have one private message channel for the same user, so results can be cached long-term.
    /// </summary>
    public async Task<string> CreateDirectMessageChannelAsync(string userId, CancellationToken ct = default)
    {
        var body = JsonSerializer.Serialize(new { recipient_id = userId });
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var root = await SendAsync(
            HttpMethod.Post,
            "/users/@me/channels",
            content,
            ct,
            "Unable to establish a private message with this user, please confirm that the other party and the robot are on the same server");
        return GetString(root.RootElement, "id");
    }

    private const string MemberAccessHint =
        "Unable to read the member list: Please enable SERVER MEMBERS INTENT in Discord Developer Backend → Bot → Privileged Gateway Intents, or use 'Manually enter user ID' instead";

    /// <summary>
    /// Sends a request and parses the JSON response, throwing an exception with a Discord error message on failure.
    /// </summary>
    private async Task<JsonDocument> SendAsync(
        HttpMethod method,
        string path,
        HttpContent? content,
        CancellationToken ct,
        string? failureHint = null)
    {
        if (string.IsNullOrWhiteSpace(_botToken))
        {
            throw new NotifierException("Discord bot Token not set");
        }

        using var request = new HttpRequestMessage(method, ApiBase + path) { Content = content };
        request.Headers.TryAddWithoutValidation("Authorization", $"Bot {_botToken}");
        using var response = await _httpClient.SendAsync(request, ct);

        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            var detail = ExtractErrorMessage(body) ?? response.ReasonPhrase ?? "unknown error";
            var hint = failureHint == null ? string.Empty : $"。{failureHint}";
            throw new NotifierException($"Discord API request failed ({(int)response.StatusCode}): {detail}{hint}");
        }

        try
        {
            return JsonDocument.Parse(body);
        }
        catch (JsonException ex)
        {
            throw new NotifierException($"Discord returned content that could not be parsed: {ex.Message}");
        }
    }

    /// <summary>
    /// Take the readable message field from the Discord error response body for reuse by the notifier.
    /// </summary>
    public static string? ExtractErrorMessage(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.TryGetProperty("message", out var message) ? message.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Read string properties in a JSON object. An empty string is returned when the element is not an object, the attribute does not exist, or the type does not match.
    /// </summary>
    private static string GetString(JsonElement element, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return string.Empty;
        }

        return element.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;
    }

    /// <summary>
    /// Member display name priority: server nickname → global display name → user name.
    /// </summary>
    private static string BuildMemberDisplayName(JsonElement member, JsonElement user)
    {
        var nick = GetString(member, "nick");
        if (!string.IsNullOrWhiteSpace(nick))
        {
            return nick;
        }

        var globalName = GetString(user, "global_name");
        if (!string.IsNullOrWhiteSpace(globalName))
        {
            return globalName;
        }

        var username = GetString(user, "username");
        return string.IsNullOrWhiteSpace(username) ? "unknown user" : username;
    }
}
