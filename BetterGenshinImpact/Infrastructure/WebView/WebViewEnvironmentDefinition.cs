using System.Collections.Generic;
using System.IO;
using BetterGenshinImpact.Infrastructure.Storage;

namespace BetterGenshinImpact.Infrastructure.WebView;

/// <summary>
/// Definition of a normal WebView2 environment: a user data directory and its fixed configuration (see Design Document Section 8.2)
/// </summary>
/// <param name="Id">The environment identifier is also the name of the data directory. It only uses letters, numbers and dashes. It cannot be CloudGame</param>
/// <param name="DisplayName">Display name</param>
public sealed record WebViewEnvironmentDefinition(string Id, string DisplayName)
{
    /// <summary>
    /// Browser parameters. Must be a constant and cannot read user configuration: all process parameters in the same data directory must be consistent, otherwise the environment created later will fail to initialize.
    /// </summary>
    public string BrowserArguments { get; init; } = "";

    /// <summary>
    /// User data directory, determined by Id, is not allowed to be specified individually
    /// </summary>
    public string DataFolder => Path.Combine(AppPaths.WebView, Id);
}

/// <summary>
/// A defined normal environment, which is the only place to view and modify the normal environment configuration. To add a new environment, just add one item here and put it in <see cref="All"/>
/// </summary>
public static class WebViewEnvironments
{
    /// <summary>
    /// The default environment of the web page in the software: update log, script warehouse, map path editor, script mask
    /// </summary>
    public static readonly WebViewEnvironmentDefinition App = new("App", "Web pages within the software");

    /// <summary>
    /// Floating small window: independent browser process, video decoding or crash will not affect web pages in other software.
    /// Allows media playback without user gestures, shortcut key playback, and subsequent playback after cutting episodes will not be blocked by the automatic playback policy
    /// </summary>
    public static readonly WebViewEnvironmentDefinition Guide = new("Guide", "floating window")
    {
        BrowserArguments = "--autoplay-policy=no-user-gesture-required",
    };

    /// <summary>
    /// All normal environments, for environment entry verification, storage area registration and identification of directories that are no longer in use
    /// </summary>
    public static IReadOnlyList<WebViewEnvironmentDefinition> All { get; } = [App, Guide];
}
