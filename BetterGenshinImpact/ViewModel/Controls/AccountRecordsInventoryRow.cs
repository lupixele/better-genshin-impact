using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using System.Threading.Tasks;
using BetterGenshinImpact.Service.AccountRecords.Model;
using BetterGenshinImpact.Service.AccountRecords;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel.Controls;

/// <summary>A row in the inventory list, generated from a persistent snapshot and not directly bound to writable business data. </summary>
public sealed partial class AccountRecordsInventoryRow : ObservableObject
{
    /// <summary>Fixed sort key for current row; not persisted to inventory file. </summary>
    private AccountRecordsSortValues? _sortValues;
    /// <summary>Take a snapshot when adding the table for the first time, and then only update it when the user actively sorts. </summary>
    public AccountRecordsSortValues SortValues => _sortValues ??= new(this);
    /// <summary>Read the latest content when the user actively sorts; the caller refreshes the view uniformly. </summary>
    public void CaptureSortValues() => _sortValues = new(this);
    /// <summary>Apply new display data, retaining row identity, selected state, images, and established sort keys. </summary>
    public void ApplySnapshot(AccountRecordsInventoryRow next, bool refreshIcon = false)
    {
        // The sort key must be fixed before modifying the content to prevent rows that have not yet participated in the comparison from changing position during refresh.
        _ = SortValues;
        var resetIcon = refreshIcon || (IconLoader == null) != (next.IconLoader == null);
        Prior = next.Prior;
        LastScanAttemptId = next.LastScanAttemptId;
        Event = next.Event;
        ErrorCount = next.ErrorCount;
        CanBatchArchive = next.CanBatchArchive;
        PendingDelta = next.PendingDelta;
        StatusDetails = next.StatusDetails;
        Name = next.Name;
        ItemNameSortKey = next.ItemNameSortKey;
        Category = next.Category;
        Quantity = next.Quantity;
        RecordedAt = next.RecordedAt;
        Expirations = next.Expirations;
        ExpirationsEstimated = next.ExpirationsEstimated;
        _earliestExpiration = null;
        SourceReference = next.SourceReference;
        SourceName = next.SourceName;
        Error = next.Error;
        Recent = next.Recent;
        IconLoader = next.IconLoader;
        if (resetIcon)
        {
            _iconVersion++;
            _icon = null;
            _iconRequested = false;
        }
        // Display bindings are updated uniformly, and sorting bindings still read fixed snapshots.
        OnPropertyChanged(string.Empty);
    }
    /// <summary>Whether the current account puts this item on top; always takes precedence over the column selected by the user. </summary>
    public bool Prior { get; set; }
    /// <summary>The line number in the currently visible partition; the top logo is drawn by the view and is not affected by whether the icon exists. </summary>
    [ObservableProperty] private string _displayRowNumber = "";
    /// <summary>The right-click menu displays the operation name according to the current pinned status. </summary>
    public string PriorActionText => Prior ? "Unpin" : "pin to top";
    /// <summary>Show a separator line only between the visible top area and the normal area. </summary>
    [ObservableProperty] private bool _showPriorSeparator;
    /// <summary>Highest priority unarchived event. </summary>
    public InventoryEvent? Event { get; set; }
    /// <summary>The number of unarchived error events for this material; repeated receptions are not counted as new errors. </summary>
    public int ErrorCount { get; set; }
    /// <summary>The current bottom prompt is showing the bank’s events. </summary>
    [ObservableProperty] private bool _isNoticeActive;
    /// <summary>The latest batch of traceable reports, including failed reports. </summary>
    public string? LastScanAttemptId { get; set; }
    /// <summary>Status priority: red, orange, yellow, green, gray, no light. </summary>
    public int StateRank => HasError ? 0 : Event?.State switch { "Error" => 0, "Warning" => 1, "Pending" => 2, "Completed" => 3, "Planned" => 4, _ => 5 };
    /// <summary> Whether to display the status light. </summary>
    public bool HasStatusLight => StateRank < 5;
    /// <summary>The current item has an unblocked green light, and there are at least two similar legal archiving targets in the account. </summary>
    [ObservableProperty] private bool _canBatchArchive;
    /// <summary>The cumulative increment to be verified; empty means there are no changes to be verified. </summary>
    public decimal? PendingDelta { get; set; }
    /// <summary> is attached to the right side of the confirmed inventory and does not participate in the main quantity centering. </summary>
    public string DeltaText => PendingDelta is { } value ? $"（{(value > 0 ? "+" : value == 0 ? "±" : "")}{value}）" : "";
    /// <summary>When there is no confirmed inventory but there is a change, only the increase or decrease will be displayed in the center, and the unknown inventory will not be regarded as zero. </summary>
    public string QuantityText => Quantity?.ToString() ?? (PendingDelta.HasValue ? DeltaText : "unknown");
    /// <summary>When there is already confirmed inventory, the increase or decrease will be added to the right of the main quantity. </summary>
    public string AdditionalDeltaText => Quantity.HasValue ? DeltaText : "";
    /// <summary>Two lines of prompt source and change summary. </summary>
    public string StatusDetails { get; set; } = "";
    /// <summary>Hovering also displays a two-line summary. </summary>
    public string StatusText => AccountRecordsErrorMessages.ForDisplay(Event?.Message ?? Error?.Message ?? "") + "\n" + StatusDetails;
    /// <summary>Standard name or name to be revised. </summary>
    public string Name { get; set; } = "";
    /// <summary>Name-sorted text generated from the item dictionary, not used for display or storage of associations. </summary>
    public string ItemNameSortKey { get; set; } = "";
    /// <summary>Display categories. </summary>
    public string Category { get; set; } = "";
    /// <summary>Current valid quantity, unknown remains empty. </summary>
    public long? Quantity { get; set; }
    /// <summary>Confirm the expired batch quantity in the inventory, and do not mix it with the increase to be verified or the actual deduction of inventory. </summary>
    public decimal ExpiredQuantity
    {
        get
        {
            var now = DateTimeOffset.UtcNow;
            return Quantity == null ? 0 : Recent.FirstOrDefault()?.Expirations
                ?.Where(item => item.Time <= now).Sum(item => (decimal)item.Quantity) ?? 0;
        }
    }
    /// <summary>Expiration reminder next to the quantity, leave it blank if there are no expired batches. </summary>
    public string ExpiredQuantityText => ExpiredQuantity > 0 ? $"Expired {ExpiredQuantity:0}" : "";
    /// <summary> indicates that the expiration mark has not changed to confirm the inventory. </summary>
    public string ExpiredQuantityDetails => ExpiredQuantity > 0 ? $"There are {ExpiredQuantity:0} expired pending verification; not yet deducted from current inventory." : "";
    /// <summary>The UTC time used for time sorting. </summary>
    public DateTimeOffset? RecordedAt { get; set; }
    /// <summary>Display the time according to the current system time zone. </summary>
    public string TimeText => RecordedAt?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") ?? "Not recorded";
    /// <summary>Whether the expiration batch contains incremental imputations that have not yet been verified. </summary>
    public bool ExpirationsEstimated { get; set; }
    /// <summary>Current batch expiration information; when there are increments to be verified, the calculation results are displayed. </summary>
    public IReadOnlyList<InventoryExpiration>? Expirations { get; set; }
    /// <summary> Sort by the earliest expiry time of the currently displayed batch, without using the remaining days string. </summary>
    public DateTimeOffset? EarliestExpiration => _earliestExpiration ??= Expirations is { Count: > 0 } ? Expirations.Min(item => item.Time) : null;
    /// <summary>The expiration sort key of the row snapshot to avoid repeatedly parsing all timestamps during sort comparison. </summary>
    private DateTimeOffset? _earliestExpiration;
    /// <summary>When sorting expiration, materials with expiration information are always ranked before materials without information. </summary>
    public bool HasExpiration => Expirations is { Count: > 0 };
    /// <summary>The table shows the remaining days, and the quantity is marked for multiple batches at the same time. </summary>
    public string ExpirationText => Expirations is not { Count: > 0 } ? ExpirationsEstimated && Expirations != null ? "No remaining batches (extrapolated)" : "—" : string.Join("；", Expirations.Select(item =>
        $"{item.Quantity}: {Remaining(item.Time)}")) + (ExpirationsEstimated ? "(extrapolation)" : "");
    /// <summary>Hover to display the quantity and remaining days of each batch line by line. </summary>
    public string ExpirationDetails => Expirations is not { Count: > 0 } ? ExpirationsEstimated && Expirations != null ? "The known expired batches are estimated to have been consumed, pending complete inventory verification." : "No expired information provided" : string.Join("\n", Expirations.Select(item =>
        $"{item.Quantity}: {Remaining(item.Time)}")) + (ExpirationsEstimated ? "\n includes the increment to be verified, and consumption is calculated based on the earliest expiration priority." : "");
    /// <summary>Displays the complete number of days based on the actual duration, and will prompt independently if it is less than one day. </summary>
    private static string Remaining(DateTimeOffset time)
    {
        var remaining = time - DateTimeOffset.UtcNow;
        return remaining <= TimeSpan.Zero ? "Expired" : remaining.TotalDays < 1 ? "Less than 1 day" : $"{Math.Floor(remaining.TotalDays)} days";
    }
    /// <summary>Refresh time and event display, without rebuilding rows or triggering image reloading. </summary>
    public void RefreshTimeAndStatus()
    {
        OnPropertyChanged(nameof(ExpiredQuantity));
        OnPropertyChanged(nameof(ExpiredQuantityText));
        OnPropertyChanged(nameof(ExpiredQuantityDetails));
        OnPropertyChanged(nameof(ExpirationText));
        OnPropertyChanged(nameof(ExpirationDetails));
        OnPropertyChanged(nameof(Event));
        OnPropertyChanged(nameof(StateRank));
        OnPropertyChanged(nameof(HasStatusLight));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(StatusDetails));
    }
    /// <summary>Readable name or original directory. </summary>
    public string SourceName { get; set; } = "";
    /// <summary>Full source citation. </summary>
    public string SourceReference { get; set; } = "";
    /// <summary>Only called when the cell is visible or the detail is bound to the icon; empty when image caching is turned off. </summary>
    public Func<ImageSource?>? IconLoader { get; set; }
    /// <summary>The image loaded for the first time in this row will be released along with the model; it is not guaranteed to be released immediately after scrolling out of the viewport. </summary>
    private ImageSource? _icon;
    /// <summary>Only try to load the same row once. If it fails, try again by refreshing the list and creating a new row. </summary>
    private bool _iconRequested;
    /// <summary>Ignore the results of old loads initiated before cleaning or replacing images. </summary>
    private int _iconVersion;
    /// <summary> Load in the background when used for the first time, reading the list data without decoding the picture. </summary>
    public ImageSource? Icon
    {
        get
        {
            if (!_iconRequested)
            {
                _iconRequested = true;
                if (IconLoader != null) _ = LoadIconAsync();
            }
            return _icon;
        }
    }

    /// <summary>Failed to load and keep the placeholder; notify the image is ready in the UI context initiated by the binding. </summary>
    private async Task LoadIconAsync()
    {
        var version = _iconVersion;
        var loader = IconLoader;
        ImageSource? image;
        try { image = loader == null ? null : await Task.Run(loader); }
        catch (Exception) { image = null; }
        if (version != _iconVersion) return;
        _icon = image;
        OnPropertyChanged(nameof(Icon));
    }
    /// <summary>The currently pending exception. </summary>
    public InventoryError? Error { get; set; }
    /// <summary>Only errors will display a red light and will not be mixed into demand status. </summary>
    public bool HasError => Error != null;
    /// <summary>The hover description contains prompts for next steps. </summary>
    public string ErrorText => Error == null ? "" : $"{AccountRecordsErrorMessages.ForDisplay(Error.Message)}\n单击查看异常详情。如需核实数量，请查看游戏后，右键选择“修改数量 / 修订字典”填写当前实际库存总数；保存后将归档该物品已有异常，并终止尚未完成的库存核实。";
    /// <summary>Bounded recent source record. </summary>
    public IReadOnlyList<InventoryRecord> Recent { get; set; } = [];
}
