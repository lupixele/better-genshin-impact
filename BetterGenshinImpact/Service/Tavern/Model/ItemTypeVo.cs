using System.Collections.Generic;

namespace BetterGenshinImpact.Service.Tavern.Model;

public sealed class ItemTypeVo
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
    /// Created
    /// </summary>
    public string? CreateTime { get; set; }

    /// <summary>
    /// Updater
    /// </summary>
    public long? UpdaterId { get; set; }

    /// <summary>
    /// Update time
    /// </summary>
    public string? UpdateTime { get; set; }

    /// <summary>
    /// Item name
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// Region ID (must ensure it is the end region)
    /// </summary>
    public long? AreaId { get; set; }

    /// <summary>
    /// Default refresh time; unit: milliseconds
    /// </summary>
    public long? DefaultRefreshTime { get; set; }

    /// <summary>
    /// Default description template; description template used when submitting new item locations
    /// </summary>
    public string? DefaultContent { get; set; }

    /// <summary>
    /// Default quantity
    /// </summary>
    public int? DefaultCount { get; set; }

    /// <summary>
    /// Icon ID
    /// </summary>
    public long? IconId { get; set; }

    /// <summary>
    /// Icon style type
    /// </summary>
    public int? IconStyleType { get; set; }

    /// <summary>
    /// hidden flag
    /// </summary>
    public int? HiddenFlag { get; set; }

    /// <summary>
    /// Item sorting
    /// </summary>
    public int? SortIndex { get; set; }

    /// <summary>
    /// Special item mark; binary representation; low-order first bit: whether to display in the front desk
    /// </summary>
    public int? SpecialFlag { get; set; }

    /// <summary>
    /// List of item type IDs
    /// </summary>
    public List<long>? TypeIdList { get; set; }

    /// <summary>
    /// Total number of items under query conditions
    /// </summary>
    public int? Count { get; set; }

    /// <summary>
    /// Total number of items
    /// </summary>
    public Dictionary<int, int> CountSplit { get; set; } = new();
}
