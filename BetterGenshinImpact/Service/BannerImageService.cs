using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Infrastructure.Network.Download;
using BetterGenshinImpact.Service.Interface;
using SixLabors.ImageSharp;
using System;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace BetterGenshinImpact.Service;

public sealed class BannerImageService : IBannerImageService
{
    private const int MaxDownloadBytes = 20 * 1024 * 1024;
    private const long MaxPixelCount = 40_000_000;
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromSeconds(30);

    // Download service: limit size, resume and retry; download in the background, not displayed in the download center
    private readonly IDownloadService _downloads;
    private readonly object _fileCommitLock = new();

    /// <param name="downloads">Download Service</param>
    public BannerImageService(IDownloadService downloads)
    {
        _downloads = downloads;
    }
    private long _latestOperationId;

    public string NetworkImagePath { get; } = Global.Absolute("User/Images/custom_banner_url.jpg");

    private string UrlConfigPath { get; } = Global.Absolute("User/Images/custom_banner_url.ini");

    public string? ReadConfiguredUrl()
    {
        if (!File.Exists(UrlConfigPath))
        {
            return null;
        }

        var url = File.ReadAllText(UrlConfigPath).Trim();
        return string.IsNullOrWhiteSpace(url) ? null : url;
    }

    public void SaveConfiguredUrl(string url)
    {
        var directory = Path.GetDirectoryName(UrlConfigPath)
                        ?? throw new InvalidOperationException("Unable to determine network background configuration directory.");
        Directory.CreateDirectory(directory);

        var tempPath = $"{UrlConfigPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tempPath, url, new UTF8Encoding(false));
            lock (_fileCommitLock)
            {
                File.Move(tempPath, UrlConfigPath, true);
            }
        }
        finally
        {
            TryDeleteFile(tempPath);
        }
    }

    public async Task<bool> DownloadAndSaveAsync(string url, CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException("请输入有效的 HTTP/HTTPS 图片地址。", nameof(url));
        }

        var operationId = Interlocked.Increment(ref _latestOperationId);
        var directory = Path.GetDirectoryName(NetworkImagePath)
                        ?? throw new InvalidOperationException("Unable to determine network background image directory.");
        Directory.CreateDirectory(directory);
        var tempPath = $"{NetworkImagePath}.{Guid.NewGuid():N}.tmp";

        using var timeoutCancellationTokenSource = new CancellationTokenSource(DownloadTimeout);
        using var linkedCancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            timeoutCancellationTokenSource.Token);
        var linkedCancellationToken = linkedCancellationTokenSource.Token;

        try
        {
            // Download the image to a temporary file and replace it with the official image after passing the verification
            var task = _downloads.Start(new DownloadRequest(uri, "Network background picture", DownloadCategories.BannerImage)
            {
                DestinationPath = tempPath,
                MaxBytes = MaxDownloadBytes,
                ShowInDownloadCenter = false,
            }, linkedCancellationToken);
            try
            {
                await task.Completion.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException && ex.InnerException is not null)
            {
                // The error message of the download service contains the download name. The interface has stated that it is a picture download and only the reason is retained.
                ExceptionDispatchInfo.Throw(ex.InnerException);
                throw;
            }

            if (new FileInfo(tempPath).Length == 0)
            {
                throw new InvalidDataException("The downloaded image content is empty.");
            }

            ValidateImage(tempPath);
            linkedCancellationToken.ThrowIfCancellationRequested();

            lock (_fileCommitLock)
            {
                if (operationId != Volatile.Read(ref _latestOperationId))
                {
                    return false;
                }

                linkedCancellationToken.ThrowIfCancellationRequested();
                // Save pictures locally
                File.Move(tempPath, NetworkImagePath, true);
            }

            return true;
        }
        catch (OperationCanceledException ex) when (
            timeoutCancellationTokenSource.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"Image download timed out ({DownloadTimeout.TotalSeconds:0} seconds).", ex);
        }
        finally
        {
            TryDeleteFile(tempPath);
        }
    }

    public void InvalidatePendingDownloads()
    {
        Interlocked.Increment(ref _latestOperationId);
    }

    public void ResetNetworkImage()
    {
        InvalidatePendingDownloads();
        lock (_fileCommitLock)
        {
            if (File.Exists(UrlConfigPath))
            {
                File.Delete(UrlConfigPath);
            }

            if (File.Exists(NetworkImagePath))
            {
                File.Delete(NetworkImagePath);
            }
        }
    }

    private static void ValidateImage(string path)
    {
        try
        {
            var imageInfo = Image.Identify(path)
                            ?? throw new InvalidDataException("The download content is not a valid image.");
            var pixelCount = checked((long)imageInfo.Width * imageInfo.Height);
            if (pixelCount > MaxPixelCount)
            {
                throw new InvalidDataException($"The number of image pixels exceeds the {MaxPixelCount:N0} limit.");
            }
        }
        catch (UnknownImageFormatException ex)
        {
            throw new InvalidDataException("The download is not in a supported image format.", ex);
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // Temporary file cleanup failures should not overwrite the original download exception.
        }
        catch (UnauthorizedAccessException)
        {
            // Temporary file cleanup failures should not overwrite the original download exception.
        }
    }
}
