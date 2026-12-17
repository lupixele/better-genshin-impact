using System.Collections.Generic;

namespace BetterGenshinImpact.Service.Tavern.Model;

/// <summary>
/// Icon main table front-end packaging
/// </summary>
public sealed class IconVo
{
    /// <summary>
    /// optimistic locking
    /// </summary>
    public long? Version { get; set; }

    /// <summary>
    /// ID
    /// </summary>
    public long? Id { get; set; }

    /// <summary>
    /// Creator
    /// </summary>
    public long? CreatorId { get; set; }

    /// <summary>
    /// Creation time (timestamp milliseconds)
    /// </summary>
    public string? CreateTime { get; set; }

    /// <summary>
    /// Updater
    /// </summary>
    public long? UpdaterId { get; set; }

    /// <summary>
    /// Update time (timestamp milliseconds)
    /// </summary>
    public string? UpdateTime { get; set; }

    /// <summary>
    /// icon label
    /// </summary>
    public string? Tag { get; set; }

    /// <summary>
    /// Icon type ID list
    /// </summary>
    public List<long>? TypeIdList { get; set; }

    /// <summary>
    /// icon url
    /// </summary>
    public string? Url { get; set; }

    /// <summary>
    /// icon variant url
    /// </summary>
    public Dictionary<string, string>? UrlVariants { get; set; }

    /// <summary>
    /// Icon description
    /// </summary>
    public string? Description { get; set; }
}