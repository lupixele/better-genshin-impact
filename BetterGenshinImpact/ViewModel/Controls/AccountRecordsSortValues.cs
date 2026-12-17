using System;

namespace BetterGenshinImpact.ViewModel.Controls;

/// <summary>The display keys when the user last sorted; changes in row content will not overwrite these keys. </summary>
public sealed class AccountRecordsSortValues(AccountRecordsInventoryRow row)
{
    /// <summary>Pin the group. </summary>
    public bool Prior { get; private set; } = row.Prior;
    /// <summary>Explicitly setting it to the top only changes the grouping, and the other sorting keys still maintain the values ​​of the last header sorting. </summary>
    public void UpdatePrior(bool prior) => Prior = prior;
    /// <summary>Name sort key. </summary>
    public string ItemNameSortKey { get; } = row.ItemNameSortKey;
    /// <summary>Category sort key. </summary>
    public string Category { get; } = row.Category;
    /// <summary>Quantity sort key. </summary>
    public long? Quantity { get; } = row.Quantity;
    /// <summary>Record time sort key. </summary>
    public DateTimeOffset? RecordedAt { get; } = row.RecordedAt;
    /// <summary>Source sort key. </summary>
    public string SourceName { get; } = row.SourceName;
    /// <summary>Status sort key. </summary>
    public int StateRank { get; } = row.StateRank;
    /// <summary>There are status light groups. </summary>
    public bool HasStatusLight { get; } = row.HasStatusLight;
    /// <summary>There is expiry information grouping. </summary>
    public bool HasExpiration { get; } = row.HasExpiration;
    /// <summary>Earliest expiry time sort key. </summary>
    public DateTimeOffset? EarliestExpiration { get; } = row.EarliestExpiration;
}
