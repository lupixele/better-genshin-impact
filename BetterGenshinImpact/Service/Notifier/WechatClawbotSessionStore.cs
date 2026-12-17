using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Service.Notifier;

/// <summary>
/// Independent persistent storage of WeChat Clawbot session state.
///
/// Storage location: User/WechatClawbot/{SHA256(bot_token前16位hex)}.json
/// File format:{"contextToken":"...", "getUpdatesBuf":"..."}
///
/// Thread-safe (SemaphoreSlim), but single-process exclusive within the process.
/// Do not write NotificationConfig to avoid triggering AllConfig's PropertyChanged → Save() / RefreshNotifiers() side effects.
/// Master instance writes (persists latest cursor/token in polling loop),
/// Child instances are read-only (desktop clones, etc. retain the ability to send and read the latest token from the file written by the main instance).
/// </summary>
public static class WechatClawbotSessionStore
{
    private static readonly ILogger Logger = App.GetLogger<LoggerHolder>();
    private sealed class LoggerHolder { }

    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private sealed record SessionState(string? ContextToken, string? GetUpdatesBuf);

    private static string DirectoryPath => Global.Absolute(Path.Combine("User", "WechatClawbot"));

    /// <summary>
    /// Generate stable filenames by bot token (hashed with SHA256 to avoid special characters in the token).
    /// </summary>
    private static string FilePathFor(string botToken)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(botToken))).ToLowerInvariant();
        return Path.Combine(DirectoryPath, $"{hash}.json");
    }

    /// <summary>
    /// Read session state (from JSON file). Returns an empty string if the file does not exist.
    /// Called when the main instance polling starts + when the child instance sends.
    /// </summary>
    public static async Task<(string ContextToken, string GetUpdatesBuf)> LoadAsync(string botToken)
    {
        if (string.IsNullOrWhiteSpace(botToken))
            return (string.Empty, string.Empty);

        await Gate.WaitAsync();
        try
        {
            var path = FilePathFor(botToken);
            if (!File.Exists(path))
                return (string.Empty, string.Empty);

            var json = await File.ReadAllTextAsync(path);
            var state = JsonSerializer.Deserialize<SessionState>(json, JsonOptions);
            return (state?.ContextToken ?? string.Empty, state?.GetUpdatesBuf ?? string.Empty);
        }
        catch (System.Exception ex)
        {
            Logger.LogWarning("Failed to read WeChat Clawbot session status: {Ex}", ex.Message);
            return (string.Empty, string.Empty);
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>
    /// Save context_token and get_updates_buf to JSON file.
    /// Called only in the main instance's polling loop (on token change or cursor advance).
    /// An exception is thrown when persistence fails, allowing the caller (binding path) to perceive the placement status and decide whether to continue.
    /// </summary>
    public static async Task SaveAsync(string botToken, string? contextToken, string? getUpdatesBuf)
    {
        if (string.IsNullOrWhiteSpace(botToken))
            return;

        await Gate.WaitAsync();
        try
        {
            Directory.CreateDirectory(DirectoryPath);
            var path = FilePathFor(botToken);
            var state = new SessionState(contextToken, getUpdatesBuf);
            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(state, JsonOptions));
        }
        finally
        {
            Gate.Release();
        }
    }
}
