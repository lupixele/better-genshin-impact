using System;
using System.Collections.Generic;

namespace BetterGenshinImpact.Service.Guide;

/// <summary>
/// One collection
/// </summary>
public sealed class GuideFavorite
{
    /// <summary>
    /// Collection ID (GUID)
    /// </summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>
    /// Video logo, see Design Document Section 10.1
    /// </summary>
    public string VideoKey { get; set; } = string.Empty;

    /// <summary>
    /// Title, user can rename
    /// </summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>
    /// URL to open
    /// </summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>
    /// Collection time
    /// </summary>
    public DateTimeOffset AddedAt { get; set; } = DateTimeOffset.Now;

    /// <summary>
    /// The time when it was last opened from favorites
    /// </summary>
    public DateTimeOffset? LastOpenedAt { get; set; }
}

/// <summary>
/// A viewing record
/// </summary>
public sealed class GuideWatchRecord
{
    /// <summary>
    /// Video logo, see Design Document Section 10.1
    /// </summary>
    public string VideoKey { get; set; } = string.Empty;

    /// <summary>
    /// title
    /// </summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>
    /// URL to open
    /// </summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>
    /// Viewing position (seconds)
    /// </summary>
    public double Position { get; set; }

    /// <summary>
    /// Duration (seconds), unknown is 0
    /// </summary>
    public double Duration { get; set; }

    /// <summary>
    /// Double speed, excluding temporary acceleration
    /// </summary>
    public double PlaybackRate { get; set; } = 1;

    /// <summary>
    /// Have you finished reading
    /// </summary>
    public bool Finished { get; set; }

    /// <summary>
    /// Update time
    /// </summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;

    /// <summary>
    /// Make a copy for interface display or cross-thread delivery
    /// </summary>
    public GuideWatchRecord Clone() => (GuideWatchRecord)MemberwiseClone();
}

/// <summary>
/// Contents of favorites.json
/// </summary>
internal sealed class GuideFavoritesFile
{
    /// <summary>
    /// File format version
    /// </summary>
    public int Version { get; set; } = 1;

    /// <summary>
    /// favorite list
    /// </summary>
    public List<GuideFavorite> Items { get; set; } = [];
}

/// <summary>
/// Contents of history.json
/// </summary>
internal sealed class GuideHistoryFile
{
    /// <summary>
    /// File format version
    /// </summary>
    public int Version { get; set; } = 1;

    /// <summary>
    /// The last page opened, used to restore the opening of the small window
    /// </summary>
    public string? LastUrl { get; set; }

    /// <summary>
    /// Watch history, most recent first
    /// </summary>
    public List<GuideWatchRecord> Items { get; set; } = [];
}
