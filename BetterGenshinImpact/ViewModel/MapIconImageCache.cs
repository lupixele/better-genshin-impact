using BetterGenshinImpact.Infrastructure.Cache;
using BetterGenshinImpact.Service;
using BetterGenshinImpact.Service.Interface;
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;

namespace BetterGenshinImpact.ViewModel;

/// <summary>
/// Static facade of map point icon. The canvas control relies on the <see cref="ImageUpdated"/> event redraw, so static entries are retained;
/// The network icon is handed over to <see cref="IRemoteImageService"/> (file cache + decoding cache with upper limit), and the local icon in the program is directly decoded.
/// </summary>
internal static class MapIconImageCache
{
    /// <summary>
    /// The remote image service is obtained from the container each time to avoid the type initialization being permanently empty earlier than when the container is created.
    /// </summary>
    private static IRemoteImageService? Remote => App.GetService<IRemoteImageService>();

    /// <summary>
    /// Local icons built into the program (pack resources, files in the program directory), the number is determined by the program resources
    /// </summary>
    private static readonly ConcurrentDictionary<string, ImageSource> _localImages = new(StringComparer.Ordinal);

    /// <summary>
    /// During ongoing loading, the same icon will only be loaded once and notified once.
    /// </summary>
    private static readonly ConcurrentDictionary<string, Task<ImageSource?>> _inflight = new(StringComparer.Ordinal);

    /// <summary>
    /// The icon is loaded. The parameter is the icon address, which is triggered in the background thread.
    /// </summary>
    public static event EventHandler<string>? ImageUpdated;

    /// <summary>
    /// Returns the icon synchronously when loaded, otherwise returns null
    /// </summary>
    public static ImageSource? TryGet(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        if (IsRemote(url))
        {
            return Remote is not null && Remote.TryGetCached(CachePartitions.MapIcons, url, out var image) ? image : null;
        }

        return _localImages.TryGetValue(url, out var local) ? local : null;
    }

    /// <summary>
    /// Load the icon and return null if it fails; ct only cancels this wait and does not interrupt the shared loading.
    /// </summary>
    public static Task<ImageSource?> GetAsync(string url, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return Task.FromResult<ImageSource?>(null);
        }

        var cached = TryGet(url);
        if (cached != null)
        {
            return Task.FromResult<ImageSource?>(cached);
        }

        // Start the thread pool to ensure that the removal of records at the end of loading occurs after joining, and failed icons can be retried next time.
        var task = _inflight.GetOrAdd(url, u => Task.Run(() => LoadAsync(u)));
        return task.WaitAsync(ct);
    }

    /// <summary>
    /// Load and notify the canvas to redraw
    /// </summary>
    private static async Task<ImageSource?> LoadAsync(string url)
    {
        try
        {
            ImageSource? image;
            if (IsRemote(url))
            {
                image = Remote is null ? null : await Remote.GetAsync(CachePartitions.MapIcons, url).ConfigureAwait(false);
            }
            else
            {
                var uri = ToAbsoluteOrRelativeUri(url);
                var bytes = await StaRunner.Instance.InvokeAsync(() => TryReadBytesFromUri(uri)).ConfigureAwait(false);
                image = bytes is { Length: > 0 } ? await ImageSourceDecoder.DecodeAsync(bytes).ConfigureAwait(false) : null;
                if (image != null)
                {
                    _localImages[url] = image;
                }
            }

            if (image != null)
            {
                ImageUpdated?.Invoke(null, url);
            }

            return image;
        }
        catch
        {
            return null;
        }
        finally
        {
            _inflight.TryRemove(url, out _);
        }
    }

    /// <summary>
    /// Whether it is a network icon
    /// </summary>
    private static bool IsRemote(string url) =>
        url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
        url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    private static byte[]? TryReadBytesFromUri(Uri uri)
    {
        try
        {
            if (uri.IsFile && File.Exists(uri.LocalPath))
            {
                return File.ReadAllBytes(uri.LocalPath);
            }

            if (Application.GetResourceStream(uri) is { } res)
            {
                using var s = res.Stream;
                using var ms = new MemoryStream();
                s.CopyTo(ms);
                return ms.ToArray();
            }

            if (Application.GetContentStream(uri) is { } content)
            {
                using var s = content.Stream;
                using var ms = new MemoryStream();
                s.CopyTo(ms);
                return ms.ToArray();
            }
        }
        catch
        {
        }

        return null;
    }

    private static Uri ToAbsoluteOrRelativeUri(string iconUrl)
    {
        if (iconUrl.StartsWith("pack://", StringComparison.OrdinalIgnoreCase))
        {
            return new Uri(iconUrl, UriKind.Absolute);
        }

        if (Uri.TryCreate(iconUrl, UriKind.Absolute, out var abs))
        {
            return abs;
        }

        var basePath = AppContext.BaseDirectory;
        var fullPath = Path.Combine(basePath, iconUrl);
        return new Uri(fullPath, UriKind.Absolute);
    }
}
