using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace BetterGenshinImpact.Service.Guide;

/// <summary>
/// Identified links that can be opened in small windows
/// </summary>
/// <param name="Url">Normalized open address </param>
/// <param name="IsVideo">Is it the video page of a known video website</param>
/// <param name="IsBilibili">Whether it is a link to site B</param>
public sealed record GuideLink(string Url, bool IsVideo, bool IsBilibili);

/// <summary>
/// Link identification of floating small windows: identification and standardization of clipboard, address box, map point links, and video identification (see sections 7.3, 9.4, and 10.1 of the design document)
/// </summary>
public static partial class GuideLinkResolver
{
    /// <summary>
    /// The maximum text length allowed when recognizing the clipboard. If it exceeds the text length, it will not be recognized.
    /// </summary>
    public const int MaxTextLength = 1000;

    /// <summary>
    /// B station search address, used when the address box input is not a URL
    /// </summary>
    private const string BilibiliSearchUrl = "https://search.bilibili.com/all?keyword=";

    /// <summary>
    /// Tracking parameters removed during normalization (all lowercase comparisons)
    /// </summary>
    private static readonly HashSet<string> TrackingParameters = new(StringComparer.OrdinalIgnoreCase)
    {
        "spm_id_from", "vd_source", "from_spmid", "from", "seid", "share_source", "share_medium", "share_plat",
        "share_session_id", "share_tag", "share_from", "bbid", "ts", "unique_k", "buvid", "mid", "up_id",
        "is_story_h5", "plat_id", "timestamp", "launch_id", "session_id",
    };

    /// <summary>
    /// B station video page, drama page
    /// </summary>
    [GeneratedRegex(@"https?://(?:www\.|m\.)?bilibili\.com/(?:video/(?:BV[0-9A-Za-z]{10}|av\d+)|bangumi/play/(?:ep|ss)\d+)[^\s""'<>，。]*", RegexOptions.IgnoreCase)]
    private static partial Regex BilibiliVideoUrlRegex();

    /// <summary>
    /// Station B short link
    /// </summary>
    [GeneratedRegex(@"https?://(?:b23\.tv|bili2233\.cn)/[0-9A-Za-z]+", RegexOptions.IgnoreCase)]
    private static partial Regex BilibiliShortUrlRegex();

    /// <summary>
    /// Plain text BV number
    /// </summary>
    [GeneratedRegex(@"(?<![0-9A-Za-z])BV[0-9A-Za-z]{10}(?![0-9A-Za-z])")]
    private static partial Regex BvIdRegex();

    /// <summary>
    /// Any http, https URL
    /// </summary>
    [GeneratedRegex(@"https?://[^\s""'<>，。]+", RegexOptions.IgnoreCase)]
    private static partial Regex AnyUrlRegex();

    /// <summary>
    /// BV number in URL path
    /// </summary>
    [GeneratedRegex(@"/video/(BV[0-9A-Za-z]{10})", RegexOptions.IgnoreCase)]
    private static partial Regex PathBvRegex();

    /// <summary>
    /// av number in URL path
    /// </summary>
    [GeneratedRegex(@"/video/av(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex PathAvRegex();

    /// <summary>
    /// The ep and ss numbers of the drama in the URL path
    /// </summary>
    [GeneratedRegex(@"/bangumi/play/(ep|ss)(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex PathBangumiRegex();

    /// <summary>
    /// Identify the first link that can be opened from a piece of text.
    /// Bilibili videos, dramas, short links and plain text BV numbers are always recognized; when <paramref name="allowAnyUrl"/> is true, any http or https URL is also accepted.
    /// </summary>
    /// <param name="text">Text from clipboard or other source</param>
    /// <param name="allowAnyUrl">Accept any URL</param>
    /// <param name="link">Recognition result</param>
    /// <returns>returns true</returns> when recognition is successful
    public static bool TryResolve(string? text, bool allowAnyUrl, out GuideLink link)
    {
        link = null!;
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxTextLength)
        {
            return false;
        }

        var match = BilibiliVideoUrlRegex().Match(text);
        if (match.Success)
        {
            link = new GuideLink(Normalize(match.Value), true, true);
            return true;
        }

        match = BilibiliShortUrlRegex().Match(text);
        if (match.Success)
        {
            // The short link jumps from the web page to the real address. After opening, the video identification is reported from the page.
            link = new GuideLink(match.Value, true, true);
            return true;
        }

        match = BvIdRegex().Match(text);
        if (match.Success)
        {
            link = new GuideLink($"https://www.bilibili.com/video/{match.Value}/", true, true);
            return true;
        }

        if (!allowAnyUrl)
        {
            return false;
        }

        match = AnyUrlRegex().Match(text);
        if (match.Success && Uri.TryCreate(match.Value, UriKind.Absolute, out var uri))
        {
            link = new GuideLink(Normalize(uri.AbsoluteUri), IsVideoUrl(uri.AbsoluteUri), IsBilibiliHost(uri.Host));
            return true;
        }

        return false;
    }

    /// <summary>
    /// Inputting in the address box will open the address: the URL will be opened directly, like the domain name's https, the BV number will open the video, and other content will be searched according to B site
    /// </summary>
    /// <param name="input">User input</param>
    /// <returns>Open the address; return null</returns> when the input is empty
    public static string? FromAddressInput(string? input)
    {
        var text = input?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        // Bilibili sharing texts often contain titles and other text. As long as it contains a video link or BV number, it will be opened directly.
        if (TryResolve(text, allowAnyUrl: false, out var link))
        {
            return link.Url;
        }

        if (text.StartsWith("http", StringComparison.OrdinalIgnoreCase) && TryResolve(text, allowAnyUrl: true, out link))
        {
            return link.Url;
        }

        // URLs without spaces and containing dots are regarded as URLs with the protocol omitted.
        if (!text.Contains(' ') && text.Contains('.') && Uri.TryCreate("https://" + text, UriKind.Absolute, out var uri)
            && uri.Host.Contains('.'))
        {
            return Normalize(uri.AbsoluteUri);
        }

        return BilibiliSearchUrl + Uri.EscapeDataString(text);
    }

    /// <summary>
    /// Whether it is a video page of a known video website: Bilibili videos, dramas, short links, YouTube videos
    /// </summary>
    public static bool IsVideoUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
        {
            return false;
        }

        var host = uri.Host.ToLowerInvariant();
        if (IsBilibiliHost(host))
        {
            return PathBvRegex().IsMatch(uri.AbsolutePath) || PathAvRegex().IsMatch(uri.AbsolutePath)
                                                           || PathBangumiRegex().IsMatch(uri.AbsolutePath);
        }

        if (host is "b23.tv" or "bili2233.cn" or "youtu.be")
        {
            return uri.AbsolutePath.Length > 1;
        }

        return host.EndsWith("youtube.com", StringComparison.Ordinal)
               && (uri.AbsolutePath.StartsWith("/watch", StringComparison.OrdinalIgnoreCase)
                   || uri.AbsolutePath.StartsWith("/shorts/", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Standardized opening address: The mobile version of Bilibili is changed to the desktop version, and tracking parameters and fragments are removed; if it cannot be parsed, it will be returned as it is.
    /// </summary>
    public static string Normalize(string url)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            return url.Trim();
        }

        var builder = new UriBuilder(uri) { Fragment = string.Empty, Scheme = Uri.UriSchemeHttps, Port = -1 };
        if (builder.Host.Equals("m.bilibili.com", StringComparison.OrdinalIgnoreCase))
        {
            builder.Host = "www.bilibili.com";
        }

        var query = ParseQuery(uri.Query)
            .Where(pair => !TrackingParameters.Contains(pair.Key) && !pair.Key.StartsWith("utm_", StringComparison.OrdinalIgnoreCase))
            .ToList();
        builder.Query = string.Join('&', query.Select(pair => pair.Value is null ? pair.Key : $"{pair.Key}={pair.Value}"));
        return builder.Uri.AbsoluteUri;
    }

    /// <summary>
    /// Get the video identifier from the URL (see Design Document Section 10.1). Used when searching for video records before opening the web page; after the web page is loaded, the logo reported on the page shall prevail.
    /// </summary>
    /// <param name="url">Website</param>
    /// <returns>Video identification; returns null</returns> if it cannot be parsed
    public static string? GetVideoKey(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
        {
            return null;
        }

        if (IsBilibiliHost(uri.Host))
        {
            var page = 1;
            var p = ParseQuery(uri.Query).FirstOrDefault(pair => pair.Key == "p").Value;
            if (int.TryParse(p, out var parsed) && parsed > 0)
            {
                page = parsed;
            }

            var bv = PathBvRegex().Match(uri.AbsolutePath);
            if (bv.Success)
            {
                return $"bilibili:{bv.Groups[1].Value}:p{page}";
            }

            var av = PathAvRegex().Match(uri.AbsolutePath);
            if (av.Success)
            {
                return $"bilibili:av{av.Groups[1].Value}:p{page}";
            }

            var bangumi = PathBangumiRegex().Match(uri.AbsolutePath);
            if (bangumi.Success)
            {
                return $"bilibili:{bangumi.Groups[1].Value.ToLowerInvariant()}{bangumi.Groups[2].Value}";
            }
        }

        var normalized = Normalize(uri.AbsoluteUri);
        if (!Uri.TryCreate(normalized, UriKind.Absolute, out var clean))
        {
            return null;
        }

        // Other websites: remove the time positioning parameter, and use the remaining parameters as identifiers after sorting
        var rest = ParseQuery(clean.Query)
            .Where(pair => !pair.Key.Equals("t", StringComparison.OrdinalIgnoreCase))
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => pair.Value is null ? pair.Key : $"{pair.Key}={pair.Value}");
        var query = string.Join('&', rest);
        return $"url:{clean.Host.ToLowerInvariant()}{clean.AbsolutePath}{(query.Length > 0 ? "?" + query : string.Empty)}";
    }

    /// <summary>
    /// Is it the domain name of station B?
    /// </summary>
    public static bool IsBilibiliHost(string host) =>
        host.Equals("bilibili.com", StringComparison.OrdinalIgnoreCase)
        || host.EndsWith(".bilibili.com", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Split the query string, keep the original encoding, and do not decode parameter values
    /// </summary>
    private static IEnumerable<KeyValuePair<string, string?>> ParseQuery(string query)
    {
        foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var index = part.IndexOf('=');
            yield return index < 0
                ? new KeyValuePair<string, string?>(part, null)
                : new KeyValuePair<string, string?>(part[..index], part[(index + 1)..]);
        }
    }
}
