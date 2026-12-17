using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Infrastructure.Network.Download;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Core.Plugins.Store;

/// <summary>
/// Download the installation package of the store plug-in: try in the order of packages in the version entry. If one source fails (parsing failure, network error, verification inconsistency), replace it with the next one.
/// Each source verifies the size and hash. See Docs/design/plugin-store.md section 5.3.
/// </summary>
internal sealed class PluginPackageDownloader
{
    /// <summary>
    /// The maximum size of a single installation package is consistent with the maximum decompression limit of the installer.
    /// </summary>
    private const long MaxPackageBytes = 1L << 30;

    /// <summary>
    /// Download Services.
    /// </summary>
    private readonly IDownloadService _downloads;

    /// <summary>
    /// Geocoding of NuGet sources.
    /// </summary>
    private readonly NuGetPackageResolver _nuget;

    /// <summary>
    /// log.
    /// </summary>
    private readonly ILogger _logger;

    /// <summary>
    /// Create a downloader.
    /// </summary>
    public PluginPackageDownloader(IDownloadService downloads, NuGetPackageResolver nuget, ILogger logger)
    {
        _downloads = downloads;
        _nuget = nuget;
        _logger = logger;
    }

    /// <summary>
    /// Download the installation package.
    /// </summary>
    /// <param name="plugin">Store plugin. </param>
    /// <param name="version">The version to install. </param>
    /// <param name="progress">Download progress, reported in the background thread, can be empty. </param>
    /// <param name="ct">Cancel download. </param>
    /// <returns>Downloaded files and actual sources used. </returns>
    /// <exception cref="PluginStoreException">All sources failed, the reason for each source is listed in the message. </exception>
    /// <exception cref="OperationCanceledException">Cancelled. </exception>
    public async Task<PluginDownloadResult> DownloadAsync(StorePlugin plugin, StorePluginVersion version,
        IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        var errors = new List<string>();
        foreach (var source in version.Packages)
        {
            ct.ThrowIfCancellationRequested();
            var label = Describe(source);
            try
            {
                // 1. Get the download address: NuGet source is first parsed by the service index
                Uri url;
                IReadOnlyList<Uri> mirrors;
                if (source.Nuget is { } nuget)
                {
                    url = await _nuget.ResolveAsync(nuget.Source!, nuget.Id, version.Version, ct).ConfigureAwait(false);
                    mirrors = [];
                }
                else
                {
                    url = new Uri(source.Url!);
                    mirrors = source.Mirrors.Select(m => new Uri(m)).ToList();
                }

                // 2. Download and verify; transfer progress to the caller
                var request = new DownloadRequest(url, $"{plugin.Name} {version.Version}", DownloadCategories.Plugins)
                {
                    ExpectedSize = source.Size,
                    ExpectedHash = string.IsNullOrWhiteSpace(source.Sha256)
                        ? new DownloadHash("SHA512", source.Sha512!.Trim())
                        : new DownloadHash("SHA256", source.Sha256.Trim()),
                    Mirrors = mirrors,
                    MaxBytes = MaxPackageBytes,
                    Origin = "plugin store",
                };
                var task = _downloads.Start(request, ct);
                EventHandler<DownloadProgress> onProgress = (_, p) => progress?.Report(p);
                task.ProgressChanged += onProgress;
                try
                {
                    var path = await task.Completion.ConfigureAwait(false);
                    return new PluginDownloadResult(path, source);
                }
                finally
                {
                    task.ProgressChanged -= onProgress;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception e)
            {
                // 3. Change to the next source
                _logger.LogWarning(e, "Downloading plugin {Id} {Version} from {Source} failed", label, plugin.Id, version.Version);
                errors.Add($"{label}：{e.GetBaseException().Message}");
            }
        }

        throw new PluginStoreException($"All installation package sources failed to download: \n{string.Join('\n', errors)}");
    }

    /// <summary>
    /// A short description of the source, used for log and error messages.
    /// </summary>
    private static string Describe(StorePackageSource source)
        => source.Nuget is { } nuget
            ? $"NuGet {nuget.Id}（{(Uri.TryCreate(nuget.Source, UriKind.Absolute, out var s) ? s.Host : nuget.Source)}）"
            : Uri.TryCreate(source.Url, UriKind.Absolute, out var url) ? url.Host : source.Url ?? string.Empty;
}

/// <summary>
/// Download the results.
/// </summary>
/// <param name="FilePath">Downloaded installation package. Removed by the caller after installation. </param>
/// <param name="Source">Actual source of use. </param>
public sealed record PluginDownloadResult(string FilePath, StorePackageSource Source);
