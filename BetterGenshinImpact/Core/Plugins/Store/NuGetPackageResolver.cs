using System;
using System.Collections.Concurrent;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace BetterGenshinImpact.Core.Plugins.Store;

/// <summary>
/// Resolve the NuGet source in the store index to the nupkg download address: read the PackageBaseAddress/3.0.0 resource of the service index,
/// Press {地址}/{包标识小写}/{版本小写}/{包标识小写}.{版本小写}.nupkg to spell out the address. All v3 sources are supported, no search service is required.
/// The same service index was successfully requested only once during this run. See Docs/design/plugin-store.md section 3.1.
/// </summary>
internal sealed class NuGetPackageResolver
{
    /// <summary>
    /// The maximum size of the service index.
    /// </summary>
    private const int MaxServiceIndexBytes = 1024 * 1024;

    /// <summary>
    /// The type of resource required.
    /// </summary>
    private const string PackageBaseAddressType = "PackageBaseAddress/3.0.0";

    /// <summary>
    /// The client used to request the service index.
    /// </summary>
    private readonly HttpClient _http;

    /// <summary>
    /// Cache of service index address to package download base address; failed requests are not cached.
    /// </summary>
    private readonly ConcurrentDictionary<string, Lazy<Task<Uri>>> _baseAddresses = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Create a parser.
    /// </summary>
    /// <param name="http">The client used to request the service index. </param>
    public NuGetPackageResolver(HttpClient http) => _http = http;

    /// <summary>
    /// Parse nupkg download address.
    /// </summary>
    /// <param name="serviceIndex">NuGet v3 service index address. </param>
    /// <param name="packageId">Package identifier. </param>
    /// <param name="version">Pack version. </param>
    /// <param name="ct">Cancel. </param>
    /// <exception cref="PluginStoreException">The service index cannot be read, or there is no PackageBaseAddress resource. </exception>
    public async Task<Uri> ResolveAsync(string serviceIndex, string packageId, string version, CancellationToken ct)
    {
        var baseAddress = await GetBaseAddressAsync(serviceIndex, ct).ConfigureAwait(false);
        return BuildPackageUrl(baseAddress, packageId, version);
    }

    /// <summary>
    /// Spell out the nupkg address by PackageBaseAddress: the package ID and version are in lowercase, and the version removes the build metadata.
    /// </summary>
    internal static Uri BuildPackageUrl(Uri baseAddress, string packageId, string version)
    {
        var id = Uri.EscapeDataString(packageId.Trim().ToLowerInvariant());
        var plus = version.IndexOf('+');
        var normalized = Uri.EscapeDataString((plus >= 0 ? version[..plus] : version).Trim().ToLowerInvariant());
        var root = baseAddress.AbsoluteUri.EndsWith('/') ? baseAddress : new Uri(baseAddress.AbsoluteUri + "/");
        return new Uri(root, $"{id}/{normalized}/{id}.{normalized}.nupkg");
    }

    /// <summary>
    /// Get the package download base address, and concurrent requests for the same service index will only be sent once; if it fails, the record will be removed and the request will be made again next time.
    /// </summary>
    private async Task<Uri> GetBaseAddressAsync(string serviceIndex, CancellationToken ct)
    {
        var lazy = _baseAddresses.GetOrAdd(serviceIndex,
            key => new Lazy<Task<Uri>>(() => LoadBaseAddressAsync(key)));
        try
        {
            return await lazy.Value.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (Exception) when (lazy.Value.IsFaulted)
        {
            _baseAddresses.TryRemove(new(serviceIndex, lazy));
            throw;
        }
    }

    /// <summary>
    /// Request the service index and retrieve the PackageBaseAddress/3.0.0 resource address. It is not canceled with a single call, and the results are reused for subsequent calls.
    /// </summary>
    private async Task<Uri> LoadBaseAddressAsync(string serviceIndex)
    {
        string json;
        try
        {
            using var response = await _http.GetAsync(serviceIndex, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > MaxServiceIndexBytes)
            {
                throw new PluginStoreException($"NuGet service index too large: {serviceIndex}");
            }

            json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            throw new PluginStoreException($"Unable to read NuGet service index {serviceIndex}: {e.Message}", e);
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.TryGetProperty("resources", out var resources) && resources.ValueKind == JsonValueKind.Array)
            {
                foreach (var resource in resources.EnumerateArray())
                {
                    if (resource.ValueKind == JsonValueKind.Object
                        && resource.TryGetProperty("@type", out var type)
                        && type.ValueKind == JsonValueKind.String
                        && type.GetString() == PackageBaseAddressType
                        && resource.TryGetProperty("@id", out var id)
                        && Uri.TryCreate(id.GetString(), UriKind.Absolute, out var address)
                        && (address.Scheme == Uri.UriSchemeHttps || address.Scheme == Uri.UriSchemeHttp))
                    {
                        return address;
                    }
                }
            }
        }
        catch (JsonException e)
        {
            throw new PluginStoreException($"NuGet service index format error {serviceIndex}: {e.Message}", e);
        }

        throw new PluginStoreException($"NuGet source {serviceIndex} does not support downloading by package ID (missing {PackageBaseAddressType}).");
    }
}
