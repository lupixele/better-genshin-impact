using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Infrastructure.Storage;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Core.Plugins.Store;

/// <summary>
/// Pull and parse the index of a store source. After success, save the original content to Data/Cache/PluginStore/&lt;Source ID&gt;.json;
/// When the pull fails, the most recent successful result is returned and marked as offline data. See Docs/design/plugin-store.md section 5.1.
/// </summary>
internal sealed class PluginStoreClient
{
    /// <summary>
    /// The maximum size of the index.
    /// </summary>
    internal const int MaxIndexBytes = 5 * 1024 * 1024;

    /// <summary>
    /// The client used to request indexing, following the "Network & Proxy" settings.
    /// </summary>
    private readonly HttpClient _http;

    /// <summary>
    /// Offline cache directory.
    /// </summary>
    private readonly string _cacheDirectory;

    /// <summary>
    /// log.
    /// </summary>
    private readonly ILogger _logger;

    /// <summary>
    /// Create client.
    /// </summary>
    /// <param name="http">The client used to request the index. </param>
    /// <param name="cacheDirectory">Offline cache directory, created when saving if it does not exist. </param>
    /// <param name="logger">Log. </param>
    public PluginStoreClient(HttpClient http, string cacheDirectory, ILogger logger)
    {
        _http = http;
        _cacheDirectory = cacheDirectory;
        _logger = logger;
    }

    /// <summary>
    /// Pulls the index; returns to offline cache on failure.
    /// </summary>
    /// <exception cref="PluginStoreException">The pull failed and is not cached. </exception>
    /// <exception cref="OperationCanceledException">Cancelled. </exception>
    public async Task<PluginStoreLoadResult> LoadAsync(PluginStoreSource source, CancellationToken ct)
    {
        try
        {
            var json = await ReadLimitedStringAsync(_http, source.IndexUrl, MaxIndexBytes, ct).ConfigureAwait(false);
            var index = PluginStoreIndexParser.Parse(json, source.IndexUrl, _logger);
            SaveCache(source, json);
            _logger.LogInformation("Read plugin store {Source}: {Count} plugins", source.IndexUrl, index.Plugins.Count);
            return new PluginStoreLoadResult(index, DateTimeOffset.Now, false, null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or PluginStoreException or IOException)
        {
            var error = e is PluginStoreException ? e.Message : $"Unable to connect to store source: {e.GetBaseException().Message}";
            _logger.LogWarning(e, "Failed to read plugin store {Source}", source.IndexUrl);
            if (TryLoadCache(source) is { } cached)
            {
                return cached with { Error = error };
            }

            throw new PluginStoreException(error, e);
        }
    }

    /// <summary>
    /// Read the offline cache; returns null if there is no cache or the cache cannot be parsed. Results are marked as offline data.
    /// </summary>
    public PluginStoreLoadResult? TryLoadCache(PluginStoreSource source)
    {
        var path = GetCachePath(source);
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var index = PluginStoreIndexParser.Parse(File.ReadAllText(path, Encoding.UTF8), source.IndexUrl, _logger);
            return new PluginStoreLoadResult(index, new DateTimeOffset(File.GetLastWriteTime(path)), true, null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or PluginStoreException)
        {
            _logger.LogDebug(e, "Plugin store cache {Path} Not available", path);
            return null;
        }
    }

    /// <summary>
    /// Delete an origin's offline cache.
    /// </summary>
    public void DeleteCache(PluginStoreSource source) => StorageFileOperations.DeletePath(GetCachePath(source));

    /// <summary>
    /// Read text and abort when the upper limit is exceeded.
    /// </summary>
    /// <exception cref="PluginStoreException">The content exceeds the upper limit. </exception>
    internal static async Task<string> ReadLimitedStringAsync(HttpClient http, Uri url, int maxBytes, CancellationToken ct)
    {
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > maxBytes)
        {
            throw new PluginStoreException($"Content exceeds{maxBytes / 1024 / 1024} MB：{url}");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > maxBytes)
            {
                throw new PluginStoreException($"Content exceeds{maxBytes / 1024 / 1024} MB：{url}");
            }

            buffer.Write(chunk, 0, read);
        }

        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    /// <summary>
    /// Save the original index text. Failure is only recorded in the log and does not affect the results of this time.
    /// </summary>
    private void SaveCache(PluginStoreSource source, string json)
    {
        var path = GetCachePath(source);
        try
        {
            Directory.CreateDirectory(_cacheDirectory);
            var temp = $"{path}.{Environment.ProcessId}.tmp";
            File.WriteAllText(temp, json, new UTF8Encoding(false));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug(e, "Saving plugin store cache {Path} failed", path);
        }
    }

    /// <summary>
    /// The source's cache file path. The source identifier only contains letters, numbers, and underscores, and other characters are replaced with underscores.
    /// </summary>
    private string GetCachePath(PluginStoreSource source)
    {
        var name = new StringBuilder(source.Id.Length);
        foreach (var c in source.Id)
        {
            name.Append(char.IsAsciiLetterOrDigit(c) || c == '_' ? c : '_');
        }

        return Path.Combine(_cacheDirectory, name + ".json");
    }
}

/// <summary>
/// Read the results of the index once.
/// </summary>
/// <param name="Index">Index. </param>
/// <param name="FetchedAt">The index acquisition time; offline data is the cache storage time. </param>
/// <param name="IsOffline">Whether it is an offline cache. </param>
/// <param name="Error">The reason why the pull failed; null if successful. </param>
public sealed record PluginStoreLoadResult(PluginStoreIndex Index, DateTimeOffset FetchedAt, bool IsOffline, string? Error);
