using System.Collections.Generic;
using System.Linq;
using BetterGenshinImpact.Service.AccountRecords.Model;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel.Controls;

/// <summary>Latest confirmed inventory details from a source. </summary>
public sealed record AccountRecordsSourceRecord(string Label, long Quantity, string RecordedAt, string SourceName, string Source, string? ExpirationDetails)
{
    /// <summary>The optional expiration information will only be displayed when there is actual batch content. If not provided, it will not occupy the details space. </summary>
    public bool HasExpirationDetails => !string.IsNullOrEmpty(ExpirationDetails);
}

/// <summary>A read-only snapshot of item data and recent source records, not a complete change history. </summary>
public sealed class AccountRecordsItemDetailsViewModel : ObservableObject
{
    /// <summary>Item name, category and icon. </summary>
    public AccountRecordsInventoryRow Item { get; }
    /// <summary> is consistent with inventory storage, and the current record is ranked first. </summary>
    public IReadOnlyList<AccountRecordsSourceRecord> Records { get; }
    /// <summary>Explanation when there is no valid record. </summary>
    public bool IsEmpty => Records.Count == 0;

    /// <summary>Always use the source name to display preferences, while retaining the actual identification for traceability. </summary>
    public AccountRecordsItemDetailsViewModel(AccountRecordsInventoryRow item, IReadOnlyDictionary<string, AccountRecordSource> sources, bool readable)
    {
        Item = item;
        Records = item.Recent.Select((record, index) => new AccountRecordsSourceRecord(
            index == 0 ? "Current inventory" : "Recent source records", record.Quantity,
            record.RecordedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"),
            readable && sources.TryGetValue(record.Source, out var source) && !string.IsNullOrWhiteSpace(source.DisplayName) ? source.DisplayName : record.Source,
            record.Source, record.Expirations is not { Count: > 0 } ? null : string.Join("\n", record.Expirations.Select(batch =>
                $"{batch.Quantity}: {batch.Time.ToLocalTime():yyyy-MM-dd HH:mm:ss zzz}")))).ToArray();
    }
}
