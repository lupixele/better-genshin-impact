using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using BetterGenshinImpact.Infrastructure.Cache;
using BetterGenshinImpact.Infrastructure.Network;
using BetterGenshinImpact.Service.Interface;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Service;

/// <summary>
/// Remote picture service: downloaded and put to disk via <see cref="IFileCache"/>, decoded with <see cref="ImageSourceDecoder"/> (WebP supported, the result has been frozen),
/// The decoded results are kept at most <see cref="MaxDecodedImages"/> according to recent use.
/// </summary>
public sealed class RemoteImageService : IRemoteImageService
{
    /// <summary>
    /// The upper limit for downloading a single image is consistent with the original limit for document images.
    /// </summary>
    internal const int MaxImageBytes = 20 * 1024 * 1024;

    /// <summary>
    /// Maximum number of decoded pictures retained in memory
    /// </summary>
    internal const int MaxDecodedImages = 512;

    /// <summary>
    /// File cache
    /// </summary>
    private readonly IFileCache _cache;

    /// <summary>
    /// Name the HttpClient factory and use the image client
    /// </summary>
    private readonly IHttpClientFactory _httpClientFactory;

    /// <summary>
    /// log
    /// </summary>
    private readonly ILogger<RemoteImageService> _logger;

    /// <summary>
    /// Protect <see cref="_recent"/> and <see cref="_index"/>
    /// </summary>
    private readonly object _lock = new();

    /// <summary>
    /// Decode the picture, the most recently used one is at the head of the linked list
    /// </summary>
    private readonly LinkedList<(string Key, ImageSource Image)> _recent = new();

    /// <summary>
    /// Index of key to linked list node
    /// </summary>
    private readonly Dictionary<string, LinkedListNode<(string Key, ImageSource Image)>> _index = new(StringComparer.Ordinal);

    /// <summary>
    /// Downloading and decoding in progress, the same address is only executed once
    /// </summary>
    private readonly ConcurrentDictionary<string, Lazy<Task<ImageSource?>>> _inflight = new(StringComparer.Ordinal);

    public RemoteImageService(IFileCache cache, IHttpClientFactory httpClientFactory, ILogger<RemoteImageService> logger)
    {
        _cache = cache;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    /// <inheritdoc />
    public bool TryGetCached(CachePartition partition, string url, out ImageSource? image)
    {
        lock (_lock)
        {
            if (_index.TryGetValue(GetKey(partition, url), out var node))
            {
                _recent.Remove(node);
                _recent.AddFirst(node);
                image = node.Value.Image;
                return true;
            }
        }

        image = null;
        return false;
    }

    /// <inheritdoc />
    public Task<ImageSource?> GetAsync(CachePartition partition, string url, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return Task.FromResult<ImageSource?>(null);
        }

        if (TryGetCached(partition, url, out var cached))
        {
            return Task.FromResult(cached);
        }

        // Start the thread pool to ensure that the removal of records at the end of loading occurs after joining, and failed pictures can be retried next time.
        var key = GetKey(partition, url);
        var load = _inflight.GetOrAdd(key, _ => new Lazy<Task<ImageSource?>>(
            () => Task.Run(() => LoadAsync(partition, url, key))));
        return load.Value.WaitAsync(ct);
    }

    /// <inheritdoc />
    public Task<byte[]?> GetBytesAsync(CachePartition partition, string url, CancellationToken ct = default)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            throw new ArgumentException($"The image address only supports http and https: {url}", nameof(url));
        }

        return _cache.GetOrAddBytesAsync(partition, uri.AbsoluteUri, token => DownloadAsync(uri, token), ct);
    }

    /// <summary>
    /// Download and decode; record logs and return null if failed, do not put it in the memory cache, and try again next time.
    /// </summary>
    private async Task<ImageSource?> LoadAsync(CachePartition partition, string url, string key)
    {
        try
        {
            var bytes = await GetBytesAsync(partition, url).ConfigureAwait(false);
            if (bytes is not { Length: > 0 })
            {
                return null;
            }

            var image = await ImageSourceDecoder.DecodeAsync(bytes).ConfigureAwait(false);
            Remember(key, image);
            return image;
        }
        catch (Exception e)
        {
            _logger.LogDebug(e, "Failed to load remote image: {Url}", url);
            return null;
        }
        finally
        {
            _inflight.TryRemove(key, out _);
        }
    }

    /// <summary>
    /// Use image client to download, abort when the size limit is exceeded.
    /// </summary>
    private async Task<byte[]?> DownloadAsync(Uri uri, CancellationToken ct)
    {
        var client = _httpClientFactory.CreateClient(HttpClientNames.Images);
        using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > MaxImageBytes)
        {
            throw new InvalidDataException($"Image size exceeds{MaxImageBytes / 1024 / 1024}MB limit.");
        }

        await using var input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var output = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            if (output.Length + read > MaxImageBytes)
            {
                throw new InvalidDataException($"Image size exceeds{MaxImageBytes / 1024 / 1024}MB limit.");
            }

            output.Write(buffer, 0, read);
        }

        return output.ToArray();
    }

    /// <summary>
    /// Put it into the decoding cache and remove the oldest unused pictures when the upper limit is exceeded.
    /// </summary>
    private void Remember(string key, ImageSource image)
    {
        lock (_lock)
        {
            if (_index.Remove(key, out var existing))
            {
                _recent.Remove(existing);
            }

            _index[key] = _recent.AddFirst((key, image));
            while (_recent.Count > MaxDecodedImages)
            {
                var last = _recent.Last!;
                _recent.RemoveLast();
                _index.Remove(last.Value.Key);
            }
        }
    }

    /// <summary>
    /// Decoding cached keys with in-flight requests
    /// </summary>
    private static string GetKey(CachePartition partition, string url) => partition.Id + "\n" + url;
}
