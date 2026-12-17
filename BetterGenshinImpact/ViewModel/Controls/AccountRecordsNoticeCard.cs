using System;
using System.Collections.Generic;
using System.Linq;
using BetterGenshinImpact.Service.AccountRecords;
using BetterGenshinImpact.Service.AccountRecords.Model;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel.Controls;

/// <summary>A set of bottom prompts for an item; the operation uses a fixed set of events when displayed, and does not borrow the target of the highest priority light. </summary>
public sealed class AccountRecordsNoticeCard : ObservableObject
{
    /// <summary>The account number fixed when creating the card. </summary>
    public string Uid { get; init; } = "";
    /// <summary>Item name. </summary>
    public string Name { get; init; } = "";
    /// <summary>Merge status. </summary>
    public string State { get; init; } = "";
    /// <summary>The card status color remains the same as the inventory light. </summary>
    public string AccentColor => State switch { "Error" => "#EA4335", "Warning" => "#F28C28", "Pending" => "#FBBC05", "Completed" => "#34A853", _ => "#9AA0A6" };
    /// <summary>Non-error, non-reminder card event type. </summary>
    public string Kind { get; init; } = "";
    /// <summary>The event ID contained in this card. </summary>
    public string[] EventIds { get; init; } = [];
    /// <summary>The content version of each event when the card is displayed to prevent unknown content after confirming the background update. </summary>
    public IReadOnlyDictionary<string, string> EventVersions { get; init; } = new Dictionary<string, string>();
    /// <summary>Associates current inventory error; discard operation retains its concurrency check. </summary>
    public string? ErrorId { get; init; }
    /// <summary>Card title. </summary>
    public string Title { get; init; } = "";
    /// <summary>Remove overlapping and merging descriptions in the same group, and retain the readable text of different errors or reminders. </summary>
    public string Message { get; init; } = "";
    /// <summary>Summary of source, change amount, completed batch, etc. </summary>
    public string Details { get; init; } = "";
    /// <summary>The current inventory incorrectly uses the discard entry. </summary>
    public bool CanResolve => State == "Error" && ErrorId != null;
    /// <summary>Pending verification cannot be archived; completed cards still comply with the service layer archiving qualifications. </summary>
    public bool CanArchive { get; init; }
    /// <summary>The event ID in this account that matches the existing similar completion archiving rules. </summary>
    public string[] BatchArchiveIds { get; init; } = [];
    /// <summary>Batch entry is provided when at least two similar completion events are completed. </summary>
    public bool CanBatchArchive => CanArchive && State == "Completed" && BatchArchiveIds.Length >= 2;

    /// <summary>Inherit the status light priority; Error and Warning are merged separately, and other statuses are merged according to event types. </summary>
    public static AccountRecordsNoticeCard[] Build(InventoryWorkspace workspace, string name)
    {
        var data = workspace.Inventory;
        var events = data.Events.Where(item => item.Name == name && !item.Archived && !item.ItemDeleted).ToArray();
        data.Errors.TryGetValue(name, out var error);
        // Reuse the sorting selection of lights to avoid card sorting being inconsistent with the highest priority of the table.
        var ordered = events.OrderBy(InventoryEventPolicy.Priority).ThenByDescending(item => item.Id, StringComparer.Ordinal);
        return ordered.GroupBy(item => (item.State, Kind: item.State is "Error" or "Warning" ? "" : item.Kind))
            .Select(group =>
            {
                var items = group.ToArray();
                var first = items[0];
                var candidates = first.State == "Completed"
                    ? InventoryEventPolicy.GetCompletedArchiveCandidates(data, first.Kind).Select(item => item.Id).ToArray() : [];
                string SourceName(string source) => workspace.Settings.PreferReadableSource && workspace.Sources.TryGetValue(source, out var descriptor)
                    ? descriptor.DisplayName : source;
                var label = first.State switch
                {
                    "Error" => "mistake", "Warning" => "remind", "Completed" => "Completed",
                    "Pending" when first.Kind == "ExpirationCheck" => "Expired batches await verification",
                    "Pending" when first.Kind == "Delta" => "Increase or decrease to be verified", "Pending" => "To be verified", _ => "Other matters"
                };
                var details = "source:" + string.Join("、", items.Select(item => SourceName(item.Source)).Distinct());
                if (first.Kind == "Delta" && first.State is not ("Error" or "Warning"))
                    details += $";Cumulative changes:{items.Sum(item => (decimal)item.Quantity):+0;-0;±0}";
                if (first.State == "Completed" && first.Kind == "Delta")
                    details += $"; Contains {items.Select(item => item.VerificationId).Distinct().Count()} verification rounds, see event record for details";
                return new AccountRecordsNoticeCard
                {
                    Uid = data.Uid, Name = name, State = first.State, Kind = group.Key.Kind,
                    EventIds = items.Select(item => item.Id).ToArray(), ErrorId = first.State == "Error" ? error?.Id : null,
                    EventVersions = items.ToDictionary(item => item.Id, item => item.ContentVersion),
                    Title = $"{name} · {label} ({items.Length} items)",
                    Message = string.Join("\n", items.Select(item => AccountRecordsErrorMessages.ForDisplay(item.Message)).Distinct()),
                    Details = details,
                    CanArchive = first.State == "Warning" || first.State == "Error" && error == null ||
                        first.State == "Completed" && items.All(item => candidates.Contains(item.Id)),
                    BatchArchiveIds = candidates
                };
            }).ToArray();
    }
}
