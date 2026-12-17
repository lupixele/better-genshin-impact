using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using BetterGenshinImpact.Infrastructure.Cache;

namespace BetterGenshinImpact.Service.Interface;

/// <summary>
/// Remote images: downloaded files are cached, frozen after decoding, and placed into a memory cache with an upper limit (see section 5.4 of the design document)
/// </summary>
public interface IRemoteImageService
{
    /// <summary>
    /// Returns synchronously when the memory is hit, for immediate display when the list is scrolled and the canvas is redrawn.
    /// </summary>
    bool TryGetCached(CachePartition partition, string url, out ImageSource? image);

    /// <summary>
    /// Get the decoded image, and return null if failed. Concurrent requests to the same address will only be downloaded and decoded once.
    /// </summary>
    Task<ImageSource?> GetAsync(CachePartition partition, string url, CancellationToken ct = default);

    /// <summary>
    /// Obtain the original data of the image (after file caching) for use by controls such as GIF that need to decode by themselves. An exception is thrown when the download fails, so that the interface can explain the reason.
    /// </summary>
    Task<byte[]?> GetBytesAsync(CachePartition partition, string url, CancellationToken ct = default);
}
