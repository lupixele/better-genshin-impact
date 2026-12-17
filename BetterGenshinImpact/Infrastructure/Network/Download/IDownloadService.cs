using System.Threading;

namespace BetterGenshinImpact.Infrastructure.Network.Download;

/// <summary>
/// Download service: resumable download, retry, verification, concurrency limit and disk location.
/// Used when the file is larger than about 1 MB, or when progress, resume, and verification are required; small files such as icons are directly requested by the cache layer
/// </summary>
public interface IDownloadService
{
    /// <summary>
    /// Start downloading and get back to the task immediately. ct Cancel download on cancel
    /// </summary>
    /// <exception cref="System.ArgumentException">The address is not http/https, or the target path is not in the program directory</exception>
    DownloadTask Start(DownloadRequest request, CancellationToken ct = default);

    /// <summary>
    /// Category download directory. Completed files and unfinished .parts are both here
    /// </summary>
    string GetDirectory(DownloadCategory category);
}
