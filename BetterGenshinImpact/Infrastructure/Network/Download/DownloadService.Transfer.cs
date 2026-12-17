using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Helpers;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Infrastructure.Network.Download;

/// <summary>
/// Transfer portion of the download service: reuse of downloaded files, range resuming, timeouts and retries, size and hash verification
/// </summary>
public sealed partial class DownloadService
{
    /// <summary>
    /// Maximum time to wait for response headers
    /// </summary>
    private static readonly TimeSpan HeaderTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long the data is not received during the reading process is regarded as stagnant
    /// </summary>
    private static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Progress report interval (milliseconds)
    /// </summary>
    private const long ProgressIntervalMilliseconds = 150;

    /// <summary>
    /// Speed ​​is calculated based on the most recent period of time (milliseconds)
    /// </summary>
    private const long SpeedWindowMilliseconds = 3000;

    /// <summary>
    /// Read and write buffer size
    /// </summary>
    private const int BufferSize = 81920;

    /// <summary>
    /// Download to filePath and verify, return filePath. If there is already a complete and verified file, it can be reused directly.
    /// </summary>
    private async Task<string> DownloadToFileAsync(DownloadTask task, string filePath, CancellationToken ct)
    {
        var request = task.Request;
        var partPath = filePath + ".part";

        // 1. Reuse the completed file only if it can be verified (known size or hash), otherwise it cannot be confirmed that the content has not changed
        var canVerify = request.ExpectedSize is not null || request.ExpectedHash is not null;
        if (File.Exists(filePath))
        {
            if (canVerify && await VerifyAsync(task, filePath, ct).ConfigureAwait(false))
            {
                return filePath;
            }

            File.Delete(filePath);
        }

        // 2. Check .part when the size is known: if it exceeds the limit, it means it is not the same file. It means that the last time it is just the difference is the verification.
        var partLength = File.Exists(partPath) ? new FileInfo(partPath).Length : 0;
        if (request.ExpectedSize is { } expectedSize && partLength >= expectedSize)
        {
            if (partLength == expectedSize && await VerifyAsync(task, partPath, ct).ConfigureAwait(false))
            {
                File.Move(partPath, filePath, true);
                return filePath;
            }

            File.Delete(partPath);
            partLength = 0;
        }

        // 3. If the size is known, check the disk space first and do not start downloading if it is insufficient.
        if (request.ExpectedSize is { } size)
        {
            EnsureFreeSpace(filePath, size - partLength);
        }

        // 4. Try the primary address and backup address in sequence, and retry retryable errors within each address; errors such as exceeding the upper limit of the size will be terminated directly.
        // The download location has been obtained, and it is also displayed as downloading during the connection instead of being queued.
        Report(task, new DownloadProgress(DownloadState.Downloading, partLength, request.ExpectedSize, 0));
        Uri[] urls = [request.Url, .. request.Mirrors];
        Exception? lastError = null;
        var completed = false;
        foreach (var url in urls)
        {
            (completed, lastError) = await TryUrlAsync(task, url, partPath, ct).ConfigureAwait(false);
            if (completed)
            {
                break;
            }
        }

        if (!completed)
        {
            throw new HttpRequestException(lastError?.Message ?? "Download failed", lastError);
        }

        // 5. Verify size and hash; failed .part cannot be resumed and will be deleted directly
        if (!await VerifyAsync(task, partPath, ct).ConfigureAwait(false))
        {
            File.Delete(partPath);
            throw new InvalidDataException("File verification failed, please download again");
        }

        File.Move(partPath, filePath, true);
        return filePath;
    }

    /// <summary>
    /// Download from an address: Network error and 5xx Press <see cref="RetryDelays"/> to retry, and resume downloading from the downloaded location each time; 4xx does not retry
    /// </summary>
    /// <returns>Whether the download is completed, and the last error when it failed</returns>
    private async Task<(bool Completed, Exception? Error)> TryUrlAsync(DownloadTask task, Uri url, string partPath,
        CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await TransferAsync(task, url, partPath, ct).ConfigureAwait(false);
                return (true, null);
            }
            catch (RejectedDownloadException e)
            {
                _logger.LogWarning("Download address rejected: {Name} ({Host}), {Reason}", task.Request.DisplayName, url.Host, e.Message);
                return (false, e);
            }
            catch (TransientDownloadException e)
            {
                if (attempt >= RetryDelays.Count)
                {
                    return (false, e);
                }

                _logger.LogInformation("Download interrupted, retry after {Delay} seconds ({Attempt}th time): {Name} ({Host}), {Reason}",
                    RetryDelays[attempt].TotalSeconds, attempt + 1, task.Request.DisplayName, url.Host, e.Message);
                // There is no speed while waiting for retry to prevent the interface from continuing to display the speed and remaining time before the interruption.
                Report(task, task.Progress with { BytesPerSecond = 0 });
                await Task.Delay(RetryDelays[attempt], ct).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Send a request and write the response to .part. When .part exists, use Range to continue the transmission: verify the starting point at 206, and write from the beginning at 200
    /// </summary>
    private async Task TransferAsync(DownloadTask task, Uri url, string partPath, CancellationToken ct)
    {
        var request = task.Request;
        var offset = File.Exists(partPath) ? new FileInfo(partPath).Length : 0;
        using var message = new HttpRequestMessage(HttpMethod.Get, url);
        if (offset > 0)
        {
            message.Headers.Range = new RangeHeaderValue(offset, null);
        }

        // The same timer first limits the wait for response headers and then resets to the stall timeout before each read.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(HeaderTimeout);
        HttpResponseMessage response;
        try
        {
            response = await _client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TransientDownloadException($"Server did not respond within {HeaderTimeout.TotalSeconds:0} seconds");
        }
        catch (HttpRequestException e)
        {
            throw new TransientDownloadException($"Unable to connect to server: {e.Message}", e);
        }

        using (response)
        {
            offset = CheckResponse(response, offset, partPath);
            var headers = response.Content.Headers;
            var total = headers.ContentRange?.Length ?? (headers.ContentLength + offset) ?? request.ExpectedSize;
            if (total > request.MaxBytes)
            {
                throw new InvalidDataException($"File size exceeds {ByteSizeFormatter.Format(request.MaxBytes)} limit");
            }

            if (total is { } knownTotal)
            {
                EnsureFreeSpace(partPath, knownTotal - offset);
            }

            Report(task, new DownloadProgress(DownloadState.Downloading, offset, total, 0));
            await CopyToPartAsync(task, response, partPath, offset, total, timeout, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Check the response status and return the actual writing starting point: 206 is the original starting point and 200 is 0
    /// </summary>
    private static long CheckResponse(HttpResponseMessage response, long offset, string partPath)
    {
        // .part is no longer smaller than the file on the server, which means it is not the same file. Delete it and download it from the beginning.
        if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable && offset > 0)
        {
            File.Delete(partPath);
            throw new TransientDownloadException("The resume location is invalid and will be downloaded from the beginning.");
        }

        if (!response.IsSuccessStatusCode)
        {
            var code = (int)response.StatusCode;
            var reason = $"The server returns {code} {response.ReasonPhrase}".TrimEnd();
            if (code >= 500 || code is 408 or 429)
            {
                throw new TransientDownloadException(reason);
            }

            throw new RejectedDownloadException(reason);
        }

        if (response.StatusCode != HttpStatusCode.PartialContent)
        {
            return 0;
        }

        if (response.Content.Headers.ContentRange?.From != offset)
        {
            File.Delete(partPath);
            throw new TransientDownloadException("The server returned the wrong resume location and will download from the beginning.");
        }

        return offset;
    }

    /// <summary>
    /// Append the response content (offset is greater than 0) or overwrite it into .part, and report the progress at intervals.
    /// </summary>
    private async Task CopyToPartAsync(DownloadTask task, HttpResponseMessage response, string partPath, long offset,
        long? total, CancellationTokenSource timeout, CancellationToken ct)
    {
        var maxBytes = task.Request.MaxBytes;
        var received = offset;
        var speed = new SpeedSampler(offset);
        var lastReport = Environment.TickCount64;
        var buffer = new byte[BufferSize];
        await using var input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var output = new FileStream(partPath, offset > 0 ? FileMode.Append : FileMode.Create,
            FileAccess.Write, FileShare.None, BufferSize, true);
        while (true)
        {
            int read;
            timeout.CancelAfter(StallTimeout);
            try
            {
                read = await input.ReadAsync(buffer, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new TransientDownloadException($"No data received for {StallTimeout.TotalSeconds:0} seconds, the connection may have been interrupted");
            }
            catch (Exception e) when (e is IOException or HttpRequestException)
            {
                throw new TransientDownloadException("Network connection interrupted", e);
            }

            if (read == 0)
            {
                break;
            }

            received += read;
            if (received > maxBytes)
            {
                throw new InvalidDataException($"File size exceeds {ByteSizeFormatter.Format(maxBytes)} limit");
            }

            await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            var now = Environment.TickCount64;
            if (now - lastReport >= ProgressIntervalMilliseconds)
            {
                lastReport = now;
                Report(task, new DownloadProgress(DownloadState.Downloading, received, total, speed.Add(now, received)));
            }
        }

        // When the server closes the connection normally but the content is incomplete, it will be processed as interrupted and the upload will be resumed from here next time.
        if (total is { } expected && received < expected)
        {
            throw new TransientDownloadException("Connection disconnected early");
        }
    }

    /// <summary>
    /// Verify file size and hash; items with no expected value are not verified
    /// </summary>
    private async Task<bool> VerifyAsync(DownloadTask task, string path, CancellationToken ct)
    {
        var request = task.Request;
        var length = new FileInfo(path).Length;
        Report(task, new DownloadProgress(DownloadState.Verifying, length, request.ExpectedSize ?? length, 0));
        if (request.ExpectedSize is { } size && length != size)
        {
            return false;
        }

        if (request.ExpectedHash is not { } hash)
        {
            return true;
        }

        var (algorithm, expected) = DecodeHash(hash);
        using var incremental = IncrementalHash.CreateHash(algorithm);
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, true);
        var buffer = new byte[BufferSize];
        int read;
        while ((read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            incremental.AppendData(buffer, 0, read);
        }

        return CryptographicOperations.FixedTimeEquals(incremental.GetHashAndReset(), expected);
    }

    /// <summary>
    /// Check the remaining space on the disk where the file is located
    /// </summary>
    /// <exception cref="IOException">Insufficient remaining space</exception>
    private static void EnsureFreeSpace(string path, long requiredBytes)
    {
        if (requiredBytes <= 0 || Path.GetPathRoot(Path.GetFullPath(path)) is not { Length: > 0 } root)
        {
            return;
        }

        long available;
        try
        {
            available = new DriveInfo(root).AvailableFreeSpace;
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException)
        {
            // If the network path cannot read the remaining space, it will not be checked, and an error will be reported if the writing fails.
            return;
        }

        if (available < requiredBytes)
        {
            throw new IOException($"Insufficient disk space, {ByteSizeFormatter.Format(requiredBytes)} needed," +
                                  $"Current remaining {ByteSizeFormatter.Format(available)}");
        }
    }

    /// <summary>
    /// Calculate download speed based on the last 3 seconds of data
    /// </summary>
    private sealed class SpeedSampler
    {
        /// <summary>
        /// Sampling point: time (milliseconds) and cumulative number of bytes
        /// </summary>
        private readonly Queue<(long Time, long Bytes)> _samples = new();

        /// <param name="initialBytes">The number of bytes existing at the beginning (the starting point of resume transfer) </param>
        public SpeedSampler(long initialBytes) => _samples.Enqueue((Environment.TickCount64, initialBytes));

        /// <summary>
        /// Adds a sample point and returns bytes per second
        /// </summary>
        public double Add(long time, long bytes)
        {
            _samples.Enqueue((time, bytes));
            while (_samples.Count > 2 && time - _samples.Peek().Time > SpeedWindowMilliseconds)
            {
                _samples.Dequeue();
            }

            var (firstTime, firstBytes) = _samples.Peek();
            return time > firstTime ? (bytes - firstBytes) * 1000d / (time - firstTime) : 0;
        }
    }

    /// <summary>
    /// Retryable errors: network outage, timeout, 5xx. Resume the download from the downloaded location next time
    /// </summary>
    private sealed class TransientDownloadException(string message, Exception? inner = null)
        : Exception(message, inner);

    /// <summary>
    /// The address was rejected by the server (4xx), do not try again, change to the next address
    /// </summary>
    private sealed class RejectedDownloadException(string message) : Exception(message);
}
