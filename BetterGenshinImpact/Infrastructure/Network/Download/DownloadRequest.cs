using System;
using System.Collections.Generic;

namespace BetterGenshinImpact.Infrastructure.Network.Download;

/// <summary>
/// Download request
/// </summary>
/// <param name="Url">Download address, only supports http and https</param>
/// <param name="DisplayName">Name shown in Download Center and error messages </param>
/// <param name="Category">Download classification, determines the subdirectory of the download directory and the grouping in the storage space window</param>
public sealed record DownloadRequest(Uri Url, string DisplayName, DownloadCategory Category)
{
    /// <summary>
    /// The completed target path must be located in the program directory. Remain in Data/Downloads when empty and return that path
    /// </summary>
    public string? DestinationPath { get; init; }

    /// <summary>
    /// Known file size, used for checksums to check disk space ahead of time
    /// </summary>
    public long? ExpectedSize { get; init; }

    /// <summary>
    /// Desired hash, supports SHA256, SHA512
    /// </summary>
    public DownloadHash? ExpectedHash { get; init; }

    /// <summary>
    /// Maximum number of bytes allowed, abort if exceeded
    /// </summary>
    public long MaxBytes { get; init; } = long.MaxValue;

    /// <summary>
    /// Alternate address, try in sequence after primary address fails
    /// </summary>
    public IReadOnlyList<Uri> Mirrors { get; init; } = [];

    /// <summary>
    /// Whether to display in the download center. Small files automatically downloaded in the background can be set to false
    /// </summary>
    public bool ShowInDownloadCenter { get; init; } = true;

    /// <summary>
    /// The location where the download was initiated, such as Hardware Acceleration Settings. After setting, it means that the download is completed and needs to be processed by the initiator (decompression, installation).
    /// The download center does not provide retry and open folders. If it fails, the user will be prompted to come back here and try again.
    /// </summary>
    public string? Origin { get; init; }
}

/// <summary>
/// Expected hash of downloaded file
/// </summary>
/// <param name="Algorithm">Algorithm name: SHA256 or SHA512</param>
/// <param name="Value">Hash value, hexadecimal or Base64</param>
public sealed record DownloadHash(string Algorithm, string Value);
