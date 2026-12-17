using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using BetterGenshinImpact.Core.Plugins.Hosting;
using BetterGenshinImpact.Core.Plugins.Store;
using BetterGenshinImpact.Infrastructure.Cache;
using BetterGenshinImpact.Service.Interface;
using BetterGenshinImpact.View.Controls.Markdown;
using BetterGenshinImpact.View.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using static BetterGenshinImpact.ViewModel.Pages.Plugins.PluginText;

namespace BetterGenshinImpact.ViewModel.Pages.Plugins;

/// <summary>
/// Plug-in details page, shared between store and installed: merge the information of store entries and installed entries.
/// The "Features" provided by BetterGI (the pluggable capability selection associated with the plug-in) are displayed separately from the "Plug-in Settings" provided by the plug-in itself, which are still opened in the pop-up window.
/// See Docs/design/plugin-store.md section 2.3.
/// </summary>
public sealed partial class PluginDetailViewModel : ObservableObject
{
    /// <summary>
    /// Maximum number of screenshots.
    /// </summary>
    private const int MaxScreenshots = 8;

    /// <summary>
    /// Plug-in store, read the documentation.
    /// </summary>
    private readonly PluginStoreService _store;

    /// <summary>
    /// Remote picture service, loading screenshots.
    /// </summary>
    private readonly IRemoteImageService _images;

    /// <summary>
    /// Get the function selection control according to the pluggable capability identifier (share the same instance with the plug-in page).
    /// </summary>
    private readonly Func<string, PluggableItemViewModel?> _getPluggable;

    /// <summary>
    /// Cancel loading when details are closed.
    /// </summary>
    private readonly CancellationTokenSource _cts = new();

    /// <summary>
    /// Installed plug-in, or null if not installed. Becomes null after uninstalling.
    /// </summary>
    [ObservableProperty]
    private InstalledPluginItemViewModel? _installed;

    /// <summary>
    /// The plugin in the current store feed, or null if not in the current feed.
    /// </summary>
    [ObservableProperty]
    private StorePluginItemViewModel? _storeItem;

    /// <summary>
    /// Description document (Markdown), null if it does not exist or has not yet been loaded.
    /// </summary>
    [ObservableProperty]
    private string? _readme;

    /// <summary>
    /// Whether the documentation is loading.
    /// </summary>
    [ObservableProperty]
    private bool _isReadmeLoading;

    /// <summary>
    /// Create a details page.
    /// </summary>
    /// <param name="installed">Installed plugin, can be null. </param>
    /// <param name="storeItem">The plugin in the current store feed, can be null. At least one of both. </param>
    /// <param name="store">Plug-in store. </param>
    /// <param name="images">Remote picture service. </param>
    /// <param name="getPluggable">Press the pluggable capability icon to get the function selection control. </param>
    internal PluginDetailViewModel(InstalledPluginItemViewModel? installed, StorePluginItemViewModel? storeItem,
        PluginStoreService store, IRemoteImageService images, Func<string, PluggableItemViewModel?> getPluggable)
    {
        _store = store;
        _images = images;
        _getPluggable = getPluggable;
        Id = installed?.Id ?? storeItem!.Id;
        _installed = installed;
        _storeItem = storeItem;
        if (installed is not null)
        {
            installed.PropertyChanged += OnInstalledPropertyChanged;
        }

        RebuildPluggables();
    }

    /// <summary>
    /// Plugin ID.
    /// </summary>
    public string Id { get; }

    /// <summary>
    /// Cover and icon: When installed, the local image will be used first.
    /// </summary>
    public PluginArtwork Artwork => Installed?.Artwork ?? StoreItem!.Artwork;

    /// <summary>
    /// name.
    /// </summary>
    public string Name => StoreItem?.Name ?? Installed?.Name ?? Id;

    /// <summary>
    /// A line below the name: Author · Official or Third Party · Category.
    /// </summary>
    public string MetaText
    {
        get
        {
            var parts = new List<string>();
            var authors = StoreItem?.Plugin.Authors ?? Installed?.Entry.Manifest.Authors ?? [];
            if (authors.Count > 0)
            {
                parts.Add(string.Join("、", authors));
            }

            if (StoreItem is not null)
            {
                parts.Add(StoreItem.TrustText);
                var categories = StoreItem.Plugin.Categories
                    .Select(id => _store.Index?.Categories.FirstOrDefault(c => c.Id == id)?.Name)
                    .OfType<string>()
                    .ToList();
                if (categories.Count > 0)
                {
                    parts.Add(string.Join("、", categories));
                }
            }
            else
            {
                parts.Add(T("Not in current store feed"));
            }

            return string.Join(" · ", parts);
        }
    }

    /// <summary>
    /// The installation status in the upper right corner, such as "Installed 1.0.0" or "Not Installed".
    /// </summary>
    public string InstalledText => Installed is { } installed ? F("Installed {0}", installed.Entry.Manifest.Version) : T("Not installed");

    /// <summary>
    /// Description: A text displayed when there is no description document.
    /// </summary>
    public string Summary
    {
        get
        {
            var manifestDescription = Installed?.Description;
            return !string.IsNullOrWhiteSpace(manifestDescription) ? manifestDescription! : StoreItem?.Summary ?? string.Empty;
        }
    }

    /// <summary>
    /// Is there any documentation?
    /// </summary>
    public bool HasReadme => !string.IsNullOrWhiteSpace(Readme);

    /// <summary>
    /// screenshot.
    /// </summary>
    public ObservableCollection<ImageSource> Screenshots { get; } = [];

    /// <summary>
    /// Are there any screenshots?
    /// </summary>
    public bool HasScreenshots => Screenshots.Count > 0;

    /// <summary>
    /// Change log, sorted by version from highest to lowest.
    /// </summary>
    public IReadOnlyList<PluginChangelogEntry> Changelogs => StoreItem?.Plugin.Versions
        .Where(v => !string.IsNullOrWhiteSpace(v.Changelog))
        .Select(v => new PluginChangelogEntry(v.Version, v.ReleasedAt, v.Changelog.Trim()))
        .ToList() ?? [];

    /// <summary>
    /// Is there a change log?
    /// </summary>
    public bool HasChangelogs => Changelogs.Count > 0;

    /// <summary>
    /// Information bar: logo, version, size, compatibility, provided functions, source.
    /// </summary>
    public IReadOnlyList<PluginDetailInfo> InfoRows
    {
        get
        {
            var rows = new List<PluginDetailInfo> { new(T("logo"), Id) };
            if (StoreItem is { } item)
            {
                var latest = item.InstallableVersion ?? item.Plugin.Versions.FirstOrDefault();
                if (latest is not null)
                {
                    rows.Add(new(T("latest version"), string.IsNullOrWhiteSpace(latest.ReleasedAt)
                        ? latest.Version
                        : F("{0}（{1}）", latest.Version, latest.ReleasedAt)));
                    if (latest.Packages.FirstOrDefault() is { Size: > 0 } package)
                    {
                        rows.Add(new(T("Size"), F("{0:F1} MB", package.Size / 1024d / 1024d)));
                    }

                    rows.Add(new(T("compatible"), item.IncompatibleReason ?? (string.IsNullOrEmpty(latest.MaxHostVersion)
                        ? F("BetterGI {0} and above", latest.SdkVersion)
                        : F("BetterGI {0} ～ {1}", latest.SdkVersion, latest.MaxHostVersion))));
                    rows.Add(new(T("Installation package"), string.Join(" → ", latest.Packages.Select(DescribePackage))));
                }
            }

            if (Installed is { } installed)
            {
                rows.Add(new(T("Installed version"), installed.Entry.Manifest.Version));
                rows.Add(new(T("Features provided"), installed.ImplementationsText));
            }

            rows.Add(new(T("source"), StoreItem?.Source.Name ?? T("Local installation")));
            return rows;
        }
    }

    /// <summary>
    /// Is there a home page?
    /// </summary>
    public bool HasHomepage => GetHomepage() is not null;

    /// <summary>
    /// Home page address for display.
    /// </summary>
    public string HomepageText => GetHomepage()?.Host ?? string.Empty;

    /// <summary>
    /// Whether to display "Function" and "Plug-in Settings": the plug-in is installed.
    /// </summary>
    public bool ShowManagement => Installed is not null;

    /// <summary>
    /// The plug-in provides pluggable capabilities for implementing select controls.
    /// </summary>
    public ObservableCollection<PluggableItemViewModel> Pluggables { get; } = [];

    /// <summary>
    /// Are there optional features?
    /// </summary>
    public bool HasPluggables => Pluggables.Count > 0;

    /// <summary>
    /// Instructions when there are no selectable functions.
    /// </summary>
    public string NoPluggablesText => Installed switch
    {
        { IsLanguageOnly: true } => T("This plug-in provides interface language or game language, please select it in Settings › General Settings."),
        { IsProblem: true } => T("The plug-in cannot be loaded. Once fixed, you can select the functions it provides here."),
        { Entry.State: PluginState.Enabled } => T("This plugin provides no optional functionality."),
        _ => T("Once the plugin is enabled, you can select the features it offers here."),
    };

    /// <summary>
    /// Load documentation and screenshots. Called when details are opened.
    /// </summary>
    public async Task LoadAsync()
    {
        var ct = _cts.Token;
        if (StoreItem?.Plugin is not { } plugin)
        {
            return;
        }

        // 1. Documentation
        if (!string.IsNullOrWhiteSpace(plugin.Readme))
        {
            IsReadmeLoading = true;
            try
            {
                var readme = await _store.GetReadmeAsync(plugin, ct);
                if (!ct.IsCancellationRequested)
                {
                    Readme = readme;
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            finally
            {
                IsReadmeLoading = false;
            }
        }

        // 2. Take screenshots, load them in order, and skip those that fail.
        foreach (var url in plugin.Screenshots.Take(MaxScreenshots))
        {
            if (ct.IsCancellationRequested)
            {
                return;
            }

            if (await _images.GetAsync(CachePartitions.PluginStore, url) is { } image && !ct.IsCancellationRequested)
            {
                Screenshots.Add(image);
                OnPropertyChanged(nameof(HasScreenshots));
            }
        }
    }

    /// <summary>
    /// Stop loading and tracking. Called when details are closed.
    /// </summary>
    public void Detach()
    {
        _cts.Cancel();
        _cts.Dispose();
        if (Installed is not null)
        {
            Installed.PropertyChanged -= OnInstalledPropertyChanged;
        }
    }

    /// <summary>
    /// Open the homepage in your browser.
    /// </summary>
    [RelayCommand]
    private void OpenHomepage()
    {
        if (GetHomepage() is not { } uri)
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception e)
        {
            _ = ThemedMessageBox.ErrorAsync(F("Unable to open home page: {0}", e.Message), T("plug-in"));
        }
    }

    /// <summary>
    /// Open the link in the documentation. The documentation comes from the store source, only http and https links are opened, and local files are not opened.
    /// </summary>
    [RelayCommand]
    private void OpenLink(MarkdownLinkRequest? request)
    {
        if (request?.Target is not { } uri || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception e)
        {
            _ = ThemedMessageBox.ErrorAsync(F("Unable to open link: {0}", e.Message), T("plug-in"));
        }
    }

    /// <summary>
    /// When the installed entries are changed (after installation or uninstallation), new entries are tracked and all displays are refreshed.
    /// </summary>
    partial void OnInstalledChanged(InstalledPluginItemViewModel? oldValue, InstalledPluginItemViewModel? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.PropertyChanged -= OnInstalledPropertyChanged;
        }

        if (newValue is not null)
        {
            newValue.PropertyChanged += OnInstalledPropertyChanged;
        }

        RebuildPluggables();
        OnPropertyChanged(string.Empty);
    }

    /// <summary>
    /// Refresh all displays when changing store entries (after refreshing, switching sources).
    /// </summary>
    partial void OnStoreItemChanged(StorePluginItemViewModel? value) => OnPropertyChanged(string.Empty);

    /// <summary>
    /// Notify <see cref="HasReadme"/> when the description document changes.
    /// </summary>
    partial void OnReadmeChanged(string? value) => OnPropertyChanged(nameof(HasReadme));

    /// <summary>
    /// Refresh the feature selection and information bar when the status of an installed plug-in changes (activated, deactivated, implementation change).
    /// </summary>
    private void OnInstalledPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(InstalledPluginItemViewModel.PluggableIds) or nameof(InstalledPluginItemViewModel.StatusText))
        {
            RebuildPluggables();
            OnPropertyChanged(nameof(NoPluggablesText));
            OnPropertyChanged(nameof(InfoRows));
            OnPropertyChanged(nameof(InstalledText));
        }
    }

    /// <summary>
    /// Rebuild the feature selection list by implementation provided by the plugin.
    /// </summary>
    private void RebuildPluggables()
    {
        var ids = Installed?.PluggableIds ?? [];
        if (Pluggables.Select(p => p.Descriptor.Id).SequenceEqual(ids))
        {
            return;
        }

        Pluggables.Clear();
        foreach (var id in ids)
        {
            if (_getPluggable(id) is { } pluggable)
            {
                pluggable.Refresh();
                Pluggables.Add(pluggable);
            }
        }

        OnPropertyChanged(nameof(HasPluggables));
    }

    /// <summary>
    /// Home page: first in the store, followed by the plugin list; only http, https are accepted.
    /// </summary>
    private Uri? GetHomepage()
    {
        foreach (var candidate in new[] { StoreItem?.Plugin.Homepage, Installed?.Entry.Manifest.Homepage })
        {
            if (Uri.TryCreate(candidate, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
            {
                return uri;
            }
        }

        return null;
    }

    /// <summary>
    /// A brief description of the source of the installation package, such as "cnb.cool" or "NuGet".
    /// </summary>
    private static string DescribePackage(StorePackageSource package)
        => package.Nuget is not null ? "NuGet"
            : Uri.TryCreate(package.Url, UriKind.Absolute, out var url) ? url.Host : string.Empty;
}

/// <summary>
/// A version changelog.
/// </summary>
/// <param name="Version">Version. </param>
/// <param name="Date">Release date, can be empty. </param>
/// <param name="Text">Updated content. </param>
public sealed record PluginChangelogEntry(string Version, string Date, string Text)
{
    /// <summary>
    /// Title, such as "1.2.0 · 2026-11-30".
    /// </summary>
    public string Title => string.IsNullOrWhiteSpace(Date) ? Version : $"{Version} · {Date}";
}

/// <summary>
/// A line in the information column.
/// </summary>
/// <param name="Label">Name. </param>
/// <param name="Value"> value. </param>
public sealed record PluginDetailInfo(string Label, string Value);
