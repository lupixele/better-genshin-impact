using BetterGenshinImpact.Service.AccountRecords;
using System;
using System.Threading.Tasks;
using System.Windows;
using BetterGenshinImpact.View.Windows;
using CommunityToolkit.Mvvm.Input;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using BetterGenshinImpact.Service.AccountRecords.Model;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel.Controls;

/// <summary>A collection of events within the retention range of the current account, including unarchived and archived records. </summary>
public partial class AccountRecordsEventsViewModel : ObservableObject
{
    /// <summary>Full snapshot; filtering only affects display and does not delete stored records. </summary>
    private List<InventoryEvent> _allEvents = [];
    /// <summary>Full account snapshot; list filtering cannot hide errors or pending events that affect archiving eligibility. </summary>
    private InventoryDocument _inventory;
    /// <summary>The default priority is to troubleshoot errors and view all events after closing. </summary>
    [ObservableProperty] private bool _errorsOnly = true;
    /// <summary>Case-insensitive keywords, blank means no limit. </summary>
    [ObservableProperty] private string _searchText = "";
    /// <summary>Re-filter when keywords change and try to keep the currently selected items. </summary>
    partial void OnSearchTextChanged(string value) => RefreshEvents(Selected?.Id);
    /// <summary> Match name, source, description, event identifier and original traceability content. </summary>
    private static bool MatchesSearch(InventoryEvent item, string keyword) => keyword.Length == 0 ||
        item.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
        item.Source.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
        item.Message.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
        AccountRecordsErrorMessages.ForDisplay(item.Message).Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
        item.Id.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
        item.AttemptId.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
        item.VerificationSource.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
        item.History.Any(line => line.Contains(keyword, StringComparison.OrdinalIgnoreCase));
    /// <summary>Try to keep the current positioning when switching filters. </summary>
    partial void OnErrorsOnlyChanged(bool value) => RefreshEvents(Selected?.Id);
    /// <summary>Rebuild the display collection by filtering and synchronize the batch operation entry. </summary>
    private void RefreshEvents(string? id)
    {
        var keyword = SearchText.Trim();
        // Replace the display collection at once to avoid triggering list refresh one by one each time you enter.
        Events = new(_allEvents.Where(item => (!ErrorsOnly || item.State == "Error") && MatchesSearch(item, keyword)).Reverse());
        OnPropertyChanged(nameof(Events));
        Selected = Events.FirstOrDefault(item => item.Id == id) ?? Events.FirstOrDefault();
        OnPropertyChanged(nameof(HasCompletedEvents));
    }
    /// <summary>Archive and reload operations of fixed accounts by the caller. </summary>
    private readonly Func<string, IReadOnlyCollection<string>, Task<InventoryDocument>> _archiveCompleted;
    /// <summary>The type is determined by the currently selected completion event, and only unblocked similar targets in the filtered list are included. </summary>
    private InventoryEvent[] CompletedCandidates()
    {
        if (Selected is not { State: "Completed", Archived: false } selected) return [];
        var visible = Events.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        var eligible = InventoryEventPolicy.GetCompletedArchiveCandidates(_inventory, selected.Kind);
        if (!eligible.Any(item => item.Id == selected.Id)) return [];
        return eligible.Where(item => visible.Contains(item.Id)).ToArray();
    }
    /// <summary>Entrance is provided when there are at least two legal targets within the current type and filtering range. </summary>
    public bool HasCompletedEvents => CompletedCandidates().Length >= 2;
    /// <summary>Reload the list after archiving, retaining the current event positioning. </summary>
    [RelayCommand]
    private async Task ArchiveCompletedEvents()
    {
        var candidates = CompletedCandidates();
        if (candidates.Length < 2 || Selected == null) return;
        var kind = Selected.Kind;
        try
        {
            var id = Selected?.Id;
            _inventory = await AccountRecordsInteractionGate.Instance.ExecuteManualAsync(() => _archiveCompleted(kind, candidates.Select(item => item.Id).ToArray()));
            _allEvents = _inventory.Events.ToList();
            RefreshEvents(id);
        }
        catch (Exception ex)
        {
            await ThemedMessageBox.ShowAsync(AccountRecordsErrorMessages.Describe(ex), "event record", MessageBoxButton.OK, ThemedMessageBox.MessageBoxIcon.Error);
        }
    }
    /// <summary>Displayed in reverse order of creation. </summary>
    public ObservableCollection<InventoryEvent> Events { get; private set; } = [];
    /// <summary>Select the event. </summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Details))] [NotifyPropertyChangedFor(nameof(HistoryDetails))]
    [NotifyPropertyChangedFor(nameof(HasCompletedEvents))] private InventoryEvent? _selected;
    /// <summary>Main description and valid fields, original evidence is displayed independently. </summary>
    public string Details
    {
        get
        {
            if (Selected is not { } item) return "Please select an event.";
            var status = item.State == "Aborted" ? "Terminated (replaced by manual inventory confirmation)" : item.State;
            var lines = new List<string>
            {
                $"Event ID: {item.Id}",
                $"Reported batch: {item.AttemptId}",
                AccountRecordsErrorMessages.ForDisplay(item.Message),
                $"state:{status}    {(item.Archived ? "Archived" : "Not archived")}",
                "",
                $"Item:{item.Name}",
                $"Start and end time: {item.TimeRange}",
                $"Source:{item.Source}"
            };
            if (!string.IsNullOrWhiteSpace(item.VerificationSource)) lines.Add($"Verified source: {item.VerificationSource}");
            lines.Add($"Recording time: {item.RecordedAt.ToLocalTime():yyyy-MM-dd HH:mm:ss}");
            lines.Add($"{(item.Kind == "Delta" ? "Increase or decrease quantity" : "Quantity reported")}：{item.Quantity}");
            if (item.Baseline is { } baseline) lines.Add($"Original stock:{baseline}");
            return string.Join("\n", lines);
        }
    }
    /// <summary>Retain the complete history without rewriting for traceability and reproduction. </summary>
    public string HistoryDetails => Selected == null ? "" : $"RepeatCount={Selected.RepeatCount}\nLastReceivedAt={Selected.LastReceivedAt:O}\n\n" + string.Join("\n\n", Selected.History);
    /// <summary>The snapshot is provided by the caller and can be filtered by initial keywords and located to the specified event. </summary>
    public AccountRecordsEventsViewModel(InventoryDocument inventory, string? id, Func<string, IReadOnlyCollection<string>, Task<InventoryDocument>> archiveCompleted, string? searchText = null)
    {
        _archiveCompleted = archiveCompleted;
        _inventory = inventory;
        _allEvents = inventory.Events.ToList();
        _searchText = searchText ?? "";
        // When jumping from a specific reminder, the target is displayed first to avoid default filtering and hiding Pending or Warning.
        if (id != null && _allEvents.Any(item => item.Id == id && item.State != "Error")) _errorsOnly = false;
        RefreshEvents(id);
    }
}
