using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using BetterGenshinImpact.Core.Plugins.Hosting;
using BetterGenshinImpact.Core.Plugins.Store;
using BetterGenshinImpact.Infrastructure.Network.Download;
using BetterGenshinImpact.Service.Interface;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using static BetterGenshinImpact.ViewModel.Pages.Plugins.PluginText;

namespace BetterGenshinImpact.ViewModel.Pages.Plugins;

/// <summary>
/// The status in the store card.
/// </summary>
public enum StorePluginState
{
    /// <summary>
    /// Not installed, can be installed.
    /// </summary>
    Install,

    /// <summary>
    /// An older version is installed and can be updated.
    /// </summary>
    Update,

    /// <summary>
    /// The latest installable version has been installed, or the new version is waiting to be restarted to take effect.
    /// </summary>
    Installed,

    /// <summary>
    /// There is no current compatible version of BetterGI.
    /// </summary>
    Incompatible,
}

/// <summary>
/// A plug-in in the store: information displayed by the card, installable versions, installations and updates (including download progress and cancellation).
/// Updates to the same plug-in in the "Installed" card and details page are also executed through it, and the progress is displayed everywhere simultaneously.
/// </summary>
public sealed partial class StorePluginItemViewModel : ObservableObject
{
    /// <summary>
    /// Plug-in host, used to determine whether it is installed.
    /// </summary>
    private readonly PluginManager _manager;

    /// <summary>
    /// Installation process.
    /// </summary>
    private readonly PluginInstallFlow _installFlow;

    /// <summary>
    /// Remote picture service.
    /// </summary>
    private readonly IRemoteImageService _images;

    /// <summary>
    /// Whether it can be installed (only the master instance can).
    /// </summary>
    private readonly bool _canManagePackages;

    /// <summary>
    /// Cancel a download in progress.
    /// </summary>
    private CancellationTokenSource? _cts;

    /// <summary>
    /// Card status.
    /// </summary>
    [ObservableProperty]
    private StorePluginState _state;

    /// <summary>
    /// Whether downloading or installing is in progress.
    /// </summary>
    [ObservableProperty]
    private bool _isBusy;

    /// <summary>
    /// Download progress (0~100), 0 when the total size is unknown.
    /// </summary>
    [ObservableProperty]
    private double _progress;

    /// <summary>
    /// Download progress text, such as "42%" and "Verifying".
    /// </summary>
    [ObservableProperty]
    private string _progressText = string.Empty;

    /// <summary>
    /// Create store cards.
    /// </summary>
    /// <param name="plugin">Store plugin. </param>
    /// <param name="source">The store source where the plug-in is located. </param>
    /// <param name="manager">Plug-in host. </param>
    /// <param name="installFlow">Installation process. </param>
    /// <param name="images">Remote picture service. </param>
    internal StorePluginItemViewModel(StorePlugin plugin, PluginStoreSource source, PluginManager manager,
        PluginInstallFlow installFlow, IRemoteImageService images)
    {
        _manager = manager;
        _installFlow = installFlow;
        _images = images;
        _canManagePackages = manager.CanManagePackages;
        Plugin = plugin;
        Source = source;
        Artwork = new PluginArtwork(plugin.Id, plugin.Name);
        Update(plugin, source);
    }

    /// <summary>
    /// Store plugin.
    /// </summary>
    public StorePlugin Plugin { get; private set; }

    /// <summary>
    /// The store source where the plugin is located.
    /// </summary>
    public PluginStoreSource Source { get; private set; }

    /// <summary>
    /// Installable version: The first version compatible with the current version of BetterGI.
    /// </summary>
    public StorePluginVersion? InstallableVersion { get; private set; }

    /// <summary>
    /// The reason why there is no compatible version.
    /// </summary>
    public string? IncompatibleReason { get; private set; }

    /// <summary>
    /// Cover and icon.
    /// </summary>
    public PluginArtwork Artwork { get; }

    /// <summary>
    /// Plugin ID.
    /// </summary>
    public string Id => Plugin.Id;

    /// <summary>
    /// name.
    /// </summary>
    public string Name => Plugin.Name;

    /// <summary>
    /// One sentence explanation.
    /// </summary>
    public string Summary => Plugin.Summary;

    /// <summary>
    /// Author and version, such as "BetterGI · 1.2.0".
    /// </summary>
    public string SubtitleText
    {
        get
        {
            var version = InstallableVersion?.Version ?? Plugin.Versions.FirstOrDefault()?.Version ?? string.Empty;
            return Plugin.Authors.Count == 0 ? version : $"{string.Join("、", Plugin.Authors)} · {version}";
        }
    }

    /// <summary>
    /// Source tag: built-in sources are "official" and custom sources are "third-party".
    /// </summary>
    public string TrustText => Source.IsBuiltin ? T("official") : T("third party");

    /// <summary>
    /// The corner mark in the upper right corner of the cover: installed, updatable; empty if not available.
    /// </summary>
    public string CornerText => State switch
    {
        StorePluginState.Update => T("Updatable"),
        StorePluginState.Installed => T("Installed"),
        _ => string.Empty,
    };

    /// <summary>
    /// Whether to display the corner mark.
    /// </summary>
    public bool HasCorner => State is StorePluginState.Update or StorePluginState.Installed;

    /// <summary>
    /// Main button text: "Install" or "Update to x.y.z".
    /// </summary>
    public string ActionText => State == StorePluginState.Update
        ? F("Updated to {0}", InstallableVersion?.Version)
        : T("Install");

    /// <summary>
    /// Whether to show the main button: installable or updateable, not in progress, and the master instance.
    /// </summary>
    public bool CanInstall => _canManagePackages && !IsBusy && State is StorePluginState.Install or StorePluginState.Update;

    /// <summary>
    /// Whether to display the text "Installed".
    /// </summary>
    public bool IsInstalled => !IsBusy && State == StorePluginState.Installed;

    /// <summary>
    /// Whether to display the reason for incompatibility.
    /// </summary>
    public bool IsIncompatible => !IsBusy && State == StorePluginState.Incompatible;

    /// <summary>
    /// A plug-in with the same identity that has been installed locally, or null if there is no plug-in.
    /// </summary>
    public PluginEntry? InstalledEntry => _manager.Find(Plugin.Id) is { State: not PluginState.Uninstalled } entry ? entry : null;

    /// <summary>
    /// Change to the same plugin in the refreshed index and recalculate status and images.
    /// </summary>
    internal void Update(StorePlugin plugin, PluginStoreSource source)
    {
        Plugin = plugin;
        Source = source;
        (InstallableVersion, IncompatibleReason) = PluginStoreService.GetInstallable(plugin);
        OnPropertyChanged(string.Empty);
        Refresh();
        _ = Artwork.LoadAsync(_images, null, null, null, plugin.Cover, plugin.Icon);
    }

    /// <summary>
    /// Recalculate status by installed plugins. Called after plug-in installation, uninstallation, and update.
    /// </summary>
    public void Refresh()
    {
        var installed = InstalledEntry;
        if (installed is not null)
        {
            var installedVersion = installed.PendingVersion ?? installed.Manifest.Version;
            State = InstallableVersion is { } latest && PluginStoreService.IsNewer(latest.Version, installedVersion)
                ? StorePluginState.Update
                : StorePluginState.Installed;
        }
        else
        {
            State = InstallableVersion is null ? StorePluginState.Incompatible : StorePluginState.Install;
        }
    }

    /// <summary>
    /// Install or update to an installable version.
    /// </summary>
    [RelayCommand]
    private async Task InstallAsync()
    {
        if (!CanInstall || InstallableVersion is not { } version)
        {
            return;
        }

        IsBusy = true;
        Progress = 0;
        ProgressText = T("Ready to download");
        _cts = new CancellationTokenSource();
        try
        {
            // The progress is reported in the background thread, and the interface thread is updated when switching back.
            var progress = new Progress<DownloadProgress>(OnProgress);
            await _installFlow.InstallFromStoreAsync(Plugin, version, Source, progress, _cts.Token);
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            IsBusy = false;
            Refresh();
        }
    }

    /// <summary>
    /// Cancel a download in progress. The downloaded part is retained and will be continued next time.
    /// </summary>
    [RelayCommand]
    private void Cancel() => _cts?.Cancel();

    /// <summary>
    /// Show download progress.
    /// </summary>
    private void OnProgress(DownloadProgress progress)
    {
        Progress = progress.Percentage ?? 0;
        ProgressText = progress.State switch
        {
            DownloadState.Queued => T("Queuing"),
            DownloadState.Verifying => T("Verifying"),
            DownloadState.Completed => T("Installing"),
            _ => progress.Percentage is { } percentage ? $"{percentage:F0}%" : T("Downloading"),
        };
    }

    /// <summary>
    /// Notifies dependent properties when the state changes.
    /// </summary>
    partial void OnStateChanged(StorePluginState value) => NotifyActionState();

    /// <summary>
    /// Notifies dependent properties when a state change occurs.
    /// </summary>
    partial void OnIsBusyChanged(bool value) => NotifyActionState();

    /// <summary>
    /// Properties related to notification buttons and badges.
    /// </summary>
    private void NotifyActionState()
    {
        OnPropertyChanged(nameof(CornerText));
        OnPropertyChanged(nameof(HasCorner));
        OnPropertyChanged(nameof(ActionText));
        OnPropertyChanged(nameof(CanInstall));
        OnPropertyChanged(nameof(IsInstalled));
        OnPropertyChanged(nameof(IsIncompatible));
        OnPropertyChanged(nameof(SubtitleText));
    }
}
