using System;
using System.Collections.Generic;
using System.IO;

namespace BetterGenshinImpact.Infrastructure.WebView;

/// <summary>
/// Profile in a normal environment, used to isolate cookies and web page storage in the same environment
/// </summary>
/// The environment that <param name="Environment"> belongs to must be in <see cref="WebViewEnvironments.All"/> in </param>
/// <param name="ProfileName">Profile name; Default represents the default Profile of the environment</param>
/// <param name="DisplayName">Name in storage space window </param>
public sealed record WebViewProfile(WebViewEnvironmentDefinition Environment, string ProfileName, string DisplayName)
{
    /// <summary>
    /// The name of the default Profile, WebView2 does not need to be specified additionally
    /// </summary>
    public const string DefaultProfileName = "Default";

    /// <summary>
    /// Description in the storage space window: What is stored here
    /// </summary>
    public string Description { get; init; } = "";

    /// <summary>
    /// Whether to clear all the data of the profile (including settings saved on the web page) during cleaning requires user confirmation; if it is false, only the cache will be cleared
    /// </summary>
    public bool ClearsAllData { get; init; }

    /// <summary>
    /// Whether it is the default Profile of the environment
    /// </summary>
    public bool IsDefault => string.Equals(ProfileName, DefaultProfileName, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Profile's data directory. The default Profile is EBWebView/Default, and the named Profile is EBWebView/WV2Profile_{小写名称}
    /// (Confirmed by actual testing using CoreWebView2Profile.ProfilePath)
    /// </summary>
    public string ProfileFolder => Path.Combine(Environment.DataFolder, "EBWebView",
        IsDefault ? DefaultProfileName : "WV2Profile_" + ProfileName.ToLowerInvariant());
}

/// <summary>
/// Defined Profile. New functions that require independent login or storage are added here and placed in <see cref="All"/>
/// </summary>
public static class WebViewProfiles
{
    /// <summary>
    /// Web pages within the software: update log, script warehouse, map path editor
    /// </summary>
    public static readonly WebViewProfile Default = new(WebViewEnvironments.App, WebViewProfile.DefaultProfileName, "Web pages within the software · Web page caching")
    {
        Description = "Cache update log, script warehouse, map editor and other web pages, retain web page login and settings",
    };

    /// <summary>
    /// Script HTML mask, isolated from other web pages
    /// </summary>
    public static readonly WebViewProfile HtmlMask = new(WebViewEnvironments.App, "HtmlMask", "Web page within the software · Script mask data")
    {
        Description = "Script HTML masks the page's cache and page data",
        ClearsAllData = true,
    };

    /// <summary>
    /// Floating small window webpage: only clear the cache when cleaning, and retain the login of websites such as Bilibili
    /// </summary>
    public static readonly WebViewProfile Guide = new(WebViewEnvironments.Guide, WebViewProfile.DefaultProfileName, "Floating small window · Web page caching")
    {
        Description = "Cache the webpage in the floating window and retain the login and webpage settings of websites such as Bilibili",
    };

    /// <summary>
    /// Script HTML settings page, isolated from other web pages; each script uses an independent host name, and web page storage is invisible to each other
    /// </summary>
    public static readonly WebViewProfile ScriptSettings = new(WebViewEnvironments.App, "ScriptSettings", "Web page within the software · Script setting page data")
    {
        Description = "Script HTML settings page cache and web page data, excluding script setting values",
        ClearsAllData = true,
    };

    /// <summary>
    /// All Profiles for storage area registration
    /// </summary>
    public static IReadOnlyList<WebViewProfile> All { get; } = [Default, HtmlMask, Guide, ScriptSettings];
}
