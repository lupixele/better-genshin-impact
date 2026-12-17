using System;
using System.Collections.Generic;

namespace BetterGenshinImpact.Core.Plugins.Store;

/// <summary>
/// A plugin store source: the address of the index store.json. Plug-ins in built-in sources are marked as official, and plug-ins in custom sources are marked as third-party. The trust level is not declared by the index itself.
/// </summary>
/// <param name="Id">Source identifier. Built-in sources are official_* and custom sources are custom_*. </param>
/// <param name="Name">Display name. </param>
/// <param name="IndexUrl">Index address. </param>
/// <param name="IsBuiltin">Whether it is the built-in official source. </param>
public sealed record PluginStoreSource(string Id, string Name, Uri IndexUrl, bool IsBuiltin)
{
    /// <summary>
    /// Official source (CNB), domestic access.
    /// </summary>
    public static PluginStoreSource OfficialCnb { get; } = new("official_cnb", "Official (CNB)",
        new Uri("https://cnb.cool/bettergi/bettergi-plugins/-/git/raw/store/store.json"), true);

    /// <summary>
    /// Official source (GitHub).
    /// </summary>
    public static PluginStoreSource OfficialGitHub { get; } = new("official_github", "Official (GitHub)",
        new Uri("https://raw.githubusercontent.com/babalae/bettergi-plugins/store/store.json"), true);

    /// <summary>
    /// Built-in sources, arranged in the order in the source selection box.
    /// </summary>
    public static IReadOnlyList<PluginStoreSource> Builtin { get; } = [OfficialCnb, OfficialGitHub];

    /// <summary>
    /// Is the source address available: https, or http://localhost、http://127.0.0.1。 for local debugging?
    /// </summary>
    public static bool IsAllowedUrl(Uri url)
        => url.IsAbsoluteUri
           && (url.Scheme == Uri.UriSchemeHttps
               || (url.Scheme == Uri.UriSchemeHttp && (url.IsLoopback || url.Host == "localhost")));
}

/// <summary>
/// Plug-in store error: the index cannot be read, the format is incorrect, or the installation package cannot be downloaded. Messages are displayed directly to the user.
/// </summary>
public sealed class PluginStoreException(string message, Exception? innerException = null) : Exception(message, innerException);
