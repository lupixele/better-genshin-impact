using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Plugins.Hosting;
using BetterGenshinImpact.Infrastructure.Cache;
using BetterGenshinImpact.Infrastructure.Network;
using BetterGenshinImpact.Infrastructure.Network.Download;
using BetterGenshinImpact.Infrastructure.Storage;
using BetterGenshinImpact.Service.I18n;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using Semver;

namespace BetterGenshinImpact.Core.Plugins.Store;

/// <summary>
/// Plug-in store: store source (built-in and customized), current source index, installable version and updateable judgment, installation package download.
/// See Sections 4 and 5 of Docs/design/plugin-store.md for the design.
/// </summary>
/// <remarks>
/// Host internal type, no compatibility is promised, plug-ins should not be used. Except for the marked methods, they are only called in the interface thread, and property changes are notified in the interface thread.
/// </remarks>
public sealed partial class PluginStoreService : ObservableObject
{
    /// <summary>
    /// The shortest interval for automatic refresh: If the time before entering the page is less than the last successful pull, no more requests will be made.
    /// </summary>
    private static readonly TimeSpan AutoRefreshInterval = TimeSpan.FromHours(1);

    /// <summary>
    /// Specifies the maximum size of the document.
    /// </summary>
    private const int MaxReadmeBytes = 1024 * 1024;

    /// <summary>
    /// Plug-in configuration: custom sources vs. selected sources.
    /// </summary>
    private readonly PluginConfig _config;

    /// <summary>
    /// Index pulling and offline caching.
    /// </summary>
    private readonly PluginStoreClient _client;

    /// <summary>
    /// Download the installation package.
    /// </summary>
    private readonly PluginPackageDownloader _downloader;

    /// <summary>
    /// File cache, used for documentation.
    /// </summary>
    private readonly IFileCache _fileCache;

    /// <summary>
    /// The client used to request documentation.
    /// </summary>
    private readonly HttpClient _http;

    /// <summary>
    /// log.
    /// </summary>
    private readonly ILogger<PluginStoreService> _logger;

    /// <summary>
    /// Refresh in progress and the source to which it belongs.
    /// </summary>
    private (PluginStoreSource Source, Task Task)? _refresh;

    /// <summary>
    /// current source.
    /// </summary>
    [ObservableProperty]
    private PluginStoreSource _currentSource;

    /// <summary>
    /// The index of the current source; null if it has not been loaded or failed to load and is not cached.
    /// </summary>
    [ObservableProperty]
    private PluginStoreIndex? _index;

    /// <summary>
    /// Whether the index is being pulled.
    /// </summary>
    [ObservableProperty]
    private bool _isLoading;

    /// <summary>
    /// Whether the currently displayed index is offline cached.
    /// </summary>
    [ObservableProperty]
    private bool _isOffline;

    /// <summary>
    /// The reason why the most recent pull failed; null on success.
    /// </summary>
    [ObservableProperty]
    private string? _error;

    /// <summary>
    /// The acquisition time of the current index.
    /// </summary>
    [ObservableProperty]
    private DateTimeOffset? _lastUpdated;

    /// <summary>
    /// Create a plug-in store service.
    /// </summary>
    public PluginStoreService(AllConfig config, IHttpClientFactory httpClientFactory, IDownloadService downloads,
        IFileCache fileCache, ILogger<PluginStoreService> logger)
    {
        _config = config.PluginConfig;
        _fileCache = fileCache;
        _logger = logger;
        _http = httpClientFactory.CreateClient(HttpClientNames.Default);
        _client = new PluginStoreClient(_http, Path.Combine(AppPaths.Cache, "PluginStore"), logger);
        _downloader = new PluginPackageDownloader(downloads, new NuGetPackageResolver(_http), logger);

        // Built-in sources come first, and custom sources come last in the order they are added; custom sources with invalid addresses are skipped.
        Sources = new ObservableCollection<PluginStoreSource>(PluginStoreSource.Builtin);
        foreach (var custom in _config.CustomStoreSources)
        {
            if (Uri.TryCreate(custom.Url, UriKind.Absolute, out var url) && PluginStoreSource.IsAllowedUrl(url))
            {
                Sources.Add(new PluginStoreSource(custom.Id, custom.Name, url, false));
            }
        }

        _currentSource = Sources.FirstOrDefault(s => s.Id == _config.SelectedStoreSourceId) ?? GetDefaultSource();
    }

    /// <summary>
    /// All store sources: built-in sources first, custom sources last.
    /// </summary>
    public ObservableCollection<PluginStoreSource> Sources { get; }

    /// <summary>
    /// Whether the current source is a third-party (custom) source.
    /// </summary>
    public bool IsThirdParty => !CurrentSource.IsBuiltin;

    /// <summary>
    /// The index of the current source changes (switching source, refresh completed). Triggered on the interface thread.
    /// </summary>
    public event EventHandler? IndexChanged;

    /// <summary>
    /// Switch the store source and start pulling its index.
    /// </summary>
    public void SelectSource(PluginStoreSource source)
    {
        if (source == CurrentSource || !Sources.Contains(source))
        {
            return;
        }

        CurrentSource = source;
        _config.SelectedStoreSourceId = source.Id;
        Apply(null);
        Error = null;
        _ = RefreshAsync(force: true);
    }

    /// <summary>
    /// Pull the index of the current source. The same source can only be pulled once at the same time; if it is not forced, it will be skipped if it is less than 1 hour since the last successful pull.
    /// If there is no index, the offline cache will be displayed first. No exception is thrown on failure, and the reason is recorded in <see cref="Error"/>.
    /// </summary>
    public Task RefreshAsync(bool force)
    {
        var source = CurrentSource;
        if (_refresh is { } running && running.Source == source && !running.Task.IsCompleted)
        {
            return running.Task;
        }

        if (!force && Index is not null && !IsOffline && DateTimeOffset.Now - LastUpdated < AutoRefreshInterval)
        {
            return Task.CompletedTask;
        }

        var task = RefreshCoreAsync(source);
        _refresh = (source, task);
        return task;
    }

    /// <summary>
    /// Add a custom source: first pull the index verification format, save and switch to it after success.
    /// </summary>
    /// <param name="name">Display name; when empty uses the name in the index or the hostname of the address. </param>
    /// <param name="url">Index address. </param>
    /// <param name="ct">Cancel. </param>
    /// <exception cref="PluginStoreException">The address is illegal, already exists, or the index cannot be read. </exception>
    public async Task<PluginStoreSource> AddCustomSourceAsync(string name, string url, CancellationToken ct = default)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var indexUrl) || !PluginStoreSource.IsAllowedUrl(indexUrl))
        {
            throw new PluginStoreException("The store source address must be an https address.");
        }

        if (Sources.Any(s => s.IndexUrl == indexUrl))
        {
            throw new PluginStoreException("This store source has already been added.");
        }

        // The new source does not have offline cache, and an exception will be thrown directly if the pull fails.
        var id = "custom_" + Guid.NewGuid().ToString("N")[..8];
        var probe = new PluginStoreSource(id, name, indexUrl, false);
        var result = await _client.LoadAsync(probe, ct);
        var displayName = !string.IsNullOrWhiteSpace(name) ? name.Trim()
            : !string.IsNullOrWhiteSpace(result.Index.Name) ? result.Index.Name.Trim()
            : indexUrl.Host;
        var source = probe with { Name = displayName };
        _config.CustomStoreSources.Add(new PluginStoreSourceConfig { Id = id, Name = displayName, Url = indexUrl.AbsoluteUri });
        Sources.Add(source);
        _logger.LogInformation("Added plugin store source {Name}: {Url}", displayName, indexUrl);
        return source;
    }

    /// <summary>
    /// Removes a custom source; switches to the default source if currently in use. Built-in sources cannot be deleted.
    /// </summary>
    public void RemoveCustomSource(PluginStoreSource source)
    {
        if (source.IsBuiltin || !Sources.Remove(source))
        {
            return;
        }

        foreach (var config in _config.CustomStoreSources.Where(c => c.Id == source.Id).ToList())
        {
            _config.CustomStoreSources.Remove(config);
        }

        _client.DeleteCache(source);
        if (source == CurrentSource)
        {
            SelectSource(GetDefaultSource());
        }
    }

    /// <summary>
    /// Find plugins by ID in the current index.
    /// </summary>
    public StorePlugin? Find(string pluginId) => Index?.Plugins.FirstOrDefault(p => p.Id == pluginId);

    /// <summary>
    /// Select an installable version: the first (highest) version compatible with the current BetterGI.
    /// If there is no compatible version, the reason why the highest version is incompatible is returned.
    /// </summary>
    public static (StorePluginVersion? Version, string? IncompatibleReason) GetInstallable(StorePlugin plugin)
    {
        string? reason = null;
        foreach (var version in plugin.Versions)
        {
            var error = PluginCompatibility.CheckHostVersion(version.SdkVersion, version.MaxHostVersion, Global.Version);
            if (error is null)
            {
                return (version, null);
            }

            reason ??= error;
        }

        return (null, reason ?? "No installable version");
    }

    /// <summary>
    /// Updates of installed plugins in the current source: Return it if the installable version is higher than the installed version (and the version waiting to be replaced by a reboot).
    /// </summary>
    /// <param name="installed">List of installed plugins. </param>
    /// <param name="pendingVersion"> Wait for the replacement version to be launched next time, or null if there is none. </param>
    public StorePluginVersion? GetUpdate(PluginManifest installed, string? pendingVersion)
    {
        if (Find(installed.Id) is not { } plugin || GetInstallable(plugin).Version is not { } latest)
        {
            return null;
        }

        return IsNewer(latest.Version, installed.Version) && (pendingVersion is null || IsNewer(latest.Version, pendingVersion))
            ? latest
            : null;
    }

    /// <summary>
    /// Download the installation package and try the next source in sequence if it fails. Can be called from any thread.
    /// </summary>
    /// <exception cref="PluginStoreException">All sources failed. </exception>
    /// <exception cref="OperationCanceledException">Cancelled. </exception>
    public Task<PluginDownloadResult> DownloadAsync(StorePlugin plugin, StorePluginVersion version,
        IProgress<DownloadProgress>? progress, CancellationToken ct)
        => _downloader.DownloadAsync(plugin, version, progress, ct);

    /// <summary>
    /// Delete the downloaded installation package; only log if failed. Can be called from any thread.
    /// </summary>
    public void DeleteDownloadedPackage(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug(e, "Failed to delete plug-in installation package {Path}", path);
        }
    }

    /// <summary>
    /// Read the description document (Markdown) and cache the file. Returns null on failure. Can be called from any thread.
    /// </summary>
    public async Task<string?> GetReadmeAsync(StorePlugin plugin, CancellationToken ct = default)
    {
        if (!Uri.TryCreate(plugin.Readme, UriKind.Absolute, out var url))
        {
            return null;
        }

        try
        {
            var bytes = await _fileCache.GetOrAddBytesAsync(CachePartitions.PluginStore, url.AbsoluteUri,
                async token => Encoding.UTF8.GetBytes(
                    await PluginStoreClient.ReadLimitedStringAsync(_http, url, MaxReadmeBytes, token).ConfigureAwait(false)),
                ct).ConfigureAwait(false);
            return bytes is null ? null : Encoding.UTF8.GetString(bytes);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _logger.LogWarning(e, "Failed to read documentation for plugin {Id}", plugin.Id);
            return null;
        }
    }

    /// <summary>
    /// Whether version a is greater than version b; returns false if either cannot be parsed.
    /// </summary>
    internal static bool IsNewer(string a, string b)
        => SemVersion.TryParse(a, SemVersionStyles.Strict, out var x)
           && SemVersion.TryParse(b, SemVersionStyles.Strict, out var y)
           && x.ComparePrecedenceTo(y) > 0;

    /// <summary>
    /// Pull index: If there is no index, the offline cache will be displayed first, and then the latest content will be requested. If the source is switched during this period, the results will be discarded.
    /// </summary>
    private async Task RefreshCoreAsync(PluginStoreSource source)
    {
        IsLoading = true;
        try
        {
            if (Index is null && await Task.Run(() => _client.TryLoadCache(source)) is { } cached && source == CurrentSource)
            {
                Apply(cached);
            }

            var result = await _client.LoadAsync(source, CancellationToken.None);
            if (source != CurrentSource)
            {
                return;
            }

            Apply(result);
            Error = result.Error;
        }
        catch (PluginStoreException e)
        {
            if (source == CurrentSource)
            {
                Error = e.Message;
            }
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Refreshing the plugin store {Source} failed", source.IndexUrl);
            if (source == CurrentSource)
            {
                Error = e.Message;
            }
        }
        finally
        {
            if (source == CurrentSource)
            {
                IsLoading = false;
            }
        }
    }

    /// <summary>
    /// Display the result of a read; null means clear.
    /// </summary>
    private void Apply(PluginStoreLoadResult? result)
    {
        Index = result?.Index;
        IsOffline = result?.IsOffline ?? false;
        LastUpdated = result?.FetchedAt;
        IndexChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Default source: When the interface language is Chinese, the domestic CNB source is used, otherwise the GitHub source is used.
    /// </summary>
    private static PluginStoreSource GetDefaultSource()
        => I18nService.Instance.CurrentLanguage.StartsWith("zh", StringComparison.OrdinalIgnoreCase)
            ? PluginStoreSource.OfficialCnb
            : PluginStoreSource.OfficialGitHub;

    /// <summary>
    /// Notifies the properties that depend on it after switching the source.
    /// </summary>
    partial void OnCurrentSourceChanged(PluginStoreSource value) => OnPropertyChanged(nameof(IsThirdParty));
}
