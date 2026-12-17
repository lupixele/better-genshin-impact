using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using BetterGenshinImpact.Infrastructure.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Web.WebView2.Core;

namespace BetterGenshinImpact.Infrastructure.WebView;

/// <summary>
/// Implementation of WebView2 environment entry: Verify common environment definition, create each environment only once for each process, and record the creation parameters;
/// At the same time, the Profile of the normal environment and the environment directory that are no longer used are registered as storage areas. The region of the Yuanyuanshin instance is registered by the Service layer
/// </summary>
public sealed partial class WebViewEnvironmentProvider : IWebViewEnvironmentProvider, IStorageAreaProvider
{
    /// <summary>
    /// The Yuanyuanshin instance data root directory name cannot be used as the ID of a normal environment.
    /// </summary>
    private const string CloudGameFolderName = "CloudGame";

    /// <summary>
    /// Disable Chromium's occlusion and background throttling, otherwise it will affect automation:
    /// The first two items allow the window to be rendered as usual when it is occluded (otherwise WGC will always get the old frame);
    /// The last two items allow the page to not lower its priority or limit the timer in the background (the tapKey/click of the SDK uses setTimeout to control the duration of the tap).
    /// The user data directory of each instance is independent, and these parameters will not conflict with the WebView2 environment of functions such as HtmlMask
    /// </summary>
    private const string CloudGameBrowserArguments =
        "--disable-features=CalculateNativeWinOcclusion " +
        "--disable-backgrounding-occluded-windows " +
        "--disable-renderer-backgrounding " +
        "--disable-background-timer-throttling";

    /// <summary>
    /// The Yuanyuanshin instance name of the current process; null if it is not a web version instance process
    /// </summary>
    private readonly string? _cloudGameInstanceName;

    /// <summary>
    /// log
    /// </summary>
    private readonly ILogger<WebViewEnvironmentProvider> _logger;

    /// <summary>
    /// Common environments that have been created or are being created, by environment ID
    /// </summary>
    private readonly ConcurrentDictionary<string, Lazy<Task<CoreWebView2Environment>>> _environments =
        new(StringComparer.OrdinalIgnoreCase);

    /// <param name="cloudGameInstanceName">The Yuanyuanshin instance name of the current process. If it is not a web version instance process, it is null</param>
    /// <param name="logger">Log</param>
    /// <exception cref="InvalidOperationException">The environment or profile definition is illegal</exception>
    public WebViewEnvironmentProvider(string? cloudGameInstanceName, ILogger<WebViewEnvironmentProvider> logger)
    {
        _cloudGameInstanceName = cloudGameInstanceName;
        _logger = logger;
        ValidateDefinitions();
    }

    /// <inheritdoc />
    public Task<CoreWebView2Environment> GetAsync(WebViewEnvironmentDefinition environment)
    {
        if (!WebViewEnvironments.All.Contains(environment))
        {
            throw new InvalidOperationException($"WebView2 environment '{environment.Id}' is not defined in WebViewEnvironments.All");
        }

        var lazy = _environments.GetOrAdd(environment.Id, _ => new Lazy<Task<CoreWebView2Environment>>(
            () => CreateAsync(environment.Id, environment.DataFolder, environment.BrowserArguments)));
        var task = lazy.Value;

        // Creation failure (for example, the runtime has not been installed) is not cached. You can try again by opening the page again after installation.
        _ = task.ContinueWith(_ => _environments.TryRemove(KeyValuePair.Create(environment.Id, lazy)),
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
        return task;
    }

    /// <inheritdoc />
    public Task<CoreWebView2Environment> CreateCloudGameAsync(string instanceName)
    {
        // Sub-instances do not operate other instances: only the web version instance process with the same name can open the data directory of the instance.
        if (_cloudGameInstanceName is null
            || !string.Equals(_cloudGameInstanceName.Trim(), instanceName.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Only the process of Yuanyuanshen instance '{instanceName}' can create its web environment");
        }

        return CreateAsync($"{CloudGameFolderName}/{instanceName.Trim()}",
            WebViewDataFolders.GetCloudGameFolder(instanceName), CloudGameBrowserArguments);
    }

    /// <inheritdoc />
    public void ReportProcessFailed(string source, CoreWebView2ProcessFailedEventArgs e)
    {
        _logger.LogWarning("Web page process exited abnormally: {Source}, type {Kind}, reason {Reason}, exit code {ExitCode}, process {Description}",
            source, e.ProcessFailedKind, e.Reason, e.ExitCode, e.ProcessDescription);
    }

    /// <summary>
    /// Create an environment and record the environment ID, data directory, browser parameters and runtime version, which can be directly compared when troubleshooting problems
    /// </summary>
    private async Task<CoreWebView2Environment> CreateAsync(string id, string dataFolder, string browserArguments)
    {
        Directory.CreateDirectory(dataFolder);
        var options = new CoreWebView2EnvironmentOptions(browserArguments);
        var environment = await CoreWebView2Environment.CreateAsync(null, dataFolder, options);
        _logger.LogInformation("Created WebView2 environment {Id}: data directory {DataFolder}, browser parameters {Arguments}, runtime {Version}",
            id, dataFolder, string.IsNullOrEmpty(browserArguments) ? "(none)" : browserArguments, environment.BrowserVersionString);
        return environment;
    }

    /// <summary>
    /// Verification definition: The environment ID is unique, contains only letters, numbers and dashes, and is not CloudGame; each Profile belongs to a defined environment and has a unique name
    /// </summary>
    private static void ValidateDefinitions()
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var environment in WebViewEnvironments.All)
        {
            if (!EnvironmentIdRegex().IsMatch(environment.Id)
                || environment.Id.Equals(CloudGameFolderName, StringComparison.OrdinalIgnoreCase)
                || !ids.Add(environment.Id))
            {
                throw new InvalidOperationException($"WebView2 environment ID is invalid or duplicate: {environment.Id}");
            }
        }

        var profiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var profile in WebViewProfiles.All)
        {
            if (!WebViewEnvironments.All.Contains(profile.Environment)
                || !EnvironmentIdRegex().IsMatch(profile.ProfileName)
                || !profiles.Add($"{profile.Environment.Id}/{profile.ProfileName}"))
            {
                throw new InvalidOperationException(
                    $"WebView2 Profile is illegal, duplicate or the environment it belongs to is undefined:{profile.Environment.Id}/{profile.ProfileName}");
            }
        }
    }

    /// <summary>
    /// The format of environment ID and profile name
    /// </summary>
    [GeneratedRegex("^[A-Za-z0-9-]+$")]
    private static partial Regex EnvironmentIdRegex();

    /// <inheritdoc />
    public IEnumerable<StorageArea> GetAreas()
    {
        var areas = new List<StorageArea>();
        foreach (var profile in WebViewProfiles.All)
        {
            // The web page process occupies these files for a long time and postpones their deletion until the next startup and before any WebView is created.
            areas.Add(profile.ClearsAllData
                ? new StorageArea($"webview:{profile.Environment.Id}:{profile.ProfileName}", profile.DisplayName,
                    StorageGroup.WebData, [profile.ProfileFolder])
                {
                    Description = profile.Description,
                    CleanupEffect = "The settings saved in the web page will be cleared and will be cleaned up the next time you start it.",
                    Timing = StorageCleanupTiming.NextStartup,
                    RequiresConfirmation = true,
                    IncludedInQuickCleanup = false,
                }
                : new StorageArea($"webview:{profile.Environment.Id}:{profile.ProfileName}", profile.DisplayName,
                    StorageGroup.WebData, WebViewDataFolders.GetCacheFolders(profile.ProfileFolder))
                {
                    Description = profile.Description,
                    CleanupEffect = "Clean up on next startup",
                    Timing = StorageCleanupTiming.NextStartup,
                });
        }

        var unused = ListUnusedEnvironmentFolders();
        if (unused.Count > 0)
        {
            areas.Add(new StorageArea("webview:unused", "Web data that is no longer used", StorageGroup.WebData, unused)
            {
                Description = "Directory of web pages left behind by old functions",
                CleanupEffect = "Does not affect existing functionality",
            });
        }

        return areas;
    }

    /// <summary>
    /// Entries under Data/WebView2 that are neither in the definition nor CloudGame are regarded as legacy data of the deleted environment.
    /// </summary>
    private static IReadOnlyList<string> ListUnusedEnvironmentFolders()
    {
        var known = WebViewEnvironments.All.Select(environment => environment.Id)
            .Append(CloudGameFolderName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        try
        {
            return Directory.Exists(AppPaths.WebView)
                ? Directory.GetFileSystemEntries(AppPaths.WebView).Where(path => !known.Contains(Path.GetFileName(path))).ToList()
                : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
