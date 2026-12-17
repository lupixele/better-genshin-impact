using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BetterGenshinImpact.Service.AccountRecords;
using BetterGenshinImpact.Service.AccountRecords.Model;

namespace BetterGenshinImpact.ViewModel.Controls;

/// <summary>Converts inventory snapshots to display rows without reading or writing storage or management interface selection status. </summary>
internal sealed class AccountRecordsInventoryRowFactory(InventoryCatalog catalog, InventoryIconCache icons)
{
    /// <summary> Prepare row snapshots in the background to avoid event grouping occupying the UI thread. </summary>
    public Task<AccountRecordsInventoryRow[]> BuildAsync(InventoryWorkspace workspace) => Task.Run(() =>
    {
        // Only one event is scanned per round, and the grouping of the current material is directly accessed during construction.
        var eventsByName = workspace.Inventory.Events.Where(item => !item.Archived).ToLookup(item => item.Name, StringComparer.Ordinal);
        var rows = workspace.Inventory.Items.Keys.Union(workspace.Inventory.Errors.Keys, StringComparer.Ordinal)
        .Union(eventsByName.Select(group => group.Key), StringComparer.Ordinal).Select(name =>
        {
            workspace.Inventory.Items.TryGetValue(name, out var recent);
            workspace.Inventory.Errors.TryGetValue(name, out var error);
            var current = recent?.FirstOrDefault();
            var reference = current?.Source ?? error?.Source ?? "";
            workspace.Sources.TryGetValue(reference, out var source);
            workspace.Definitions.TryGetValue(name, out var category);
            var events = eventsByName[name].ToArray();
            var active = InventoryEventPolicy.SelectActive(events);
            var pending = events.Where(item => item.Kind == "Delta" && item.State == "Pending").ToArray();
            var changes = active?.Kind == "Delta" ? events.Where(item => item.Kind == "Delta" && item.State == active.State &&
                (active.State != "Completed" || item.VerificationId == active.VerificationId)).ToArray() : [];
            // History files may explicitly save empty sources; they are treated as missing sources when displayed, so that a single event does not block the entire table.
            string Display(string? key) => key != null && workspace.Sources.TryGetValue(key, out var descriptor) && workspace.Settings.PreferReadableSource ? descriptor.DisplayName : key ?? "";
            var origins = changes.Select(item => Display(item.Source)).Distinct().ToArray();
            var firstOrigin = origins.FirstOrDefault() ?? Display(active?.Source ?? reference);
            if (firstOrigin.Length > 24) firstOrigin = firstOrigin[..24] + "…";
            var details = changes.Length > 0 ? $"Source of change:{firstOrigin}{(origins.Length > 1 ? $",common{origins.Length}at" : "")}, cumulative changes:{changes.Sum(item => (decimal)item.Quantity):+0;-0;±0}" : $"Verified source: {firstOrigin}";
            if (active is { State: "Completed", Kind: "Delta" }) details += $", cumulative calculation and confirmation of inventory:{(active.VerifiedCorrect == true ? "consistent" : active.VerifiedCorrect == false ? "inconsistent" : "No comparison results recorded")}, verify source:{Display(active.VerificationSource)}";
            if (active?.Kind == "CategoryWarning")
                details = $"Reporting source: {Display(active.Source)}, classification uses local values";
            if (active?.Kind == "ExpirationCheck")
                details = "Expired inventory needs to be checked; please re-submit the expired batch or manually revise the quantity.";
            if (active?.Kind == "ThresholdWarning")
                details = "Meet the custom rules; after archiving, no reminder will be given until the current round of conditions is lifted.";
            return new AccountRecordsInventoryRow
            {
                LastScanAttemptId = recent?.FirstOrDefault(record => !string.IsNullOrEmpty(record.AttemptId))?.AttemptId
                    ?? events.LastOrDefault(item => !string.IsNullOrEmpty(item.AttemptId))?.AttemptId,
                Event = active, PendingDelta = pending.Length > 0 ? pending.Sum(item => (decimal)item.Quantity) : null, StatusDetails = details,
                ErrorCount = events.Count(item => item.State == "Error"),
                Name = name, ItemNameSortKey = catalog.GetItemNameSortKey(name), Prior = workspace.Inventory.Prior.Contains(name),
                Category = string.IsNullOrEmpty(category) ? "Uncategorized" : category,
                Quantity = current?.Quantity, RecordedAt = current?.RecordedAt,
                // When there is no total inventory, known expired batches in the increment are still displayed; empty records are only used for batch replay and are not used as confirmation quantities.
                Expirations = InventoryStore.EstimateExpirations(current ?? new InventoryRecord(), pending),
                ExpirationsEstimated = pending.Length > 0,
                SourceReference = reference,
                SourceName = workspace.Settings.PreferReadableSource && !string.IsNullOrWhiteSpace(source?.DisplayName) ? source.DisplayName : reference,
                IconLoader = workspace.Settings.UseImageCache ? () => icons.Load(name) : null, Error = error, Recent = recent ?? []
            };
        }).ToArray();
        // Batch portals use the same eligibility rules as the server; future types such as demand are not mixed with verification green lights.
        var counts = rows.Where(row => row.Event?.State == "Completed").Select(row => row.Event!.Kind).Distinct()
            .ToDictionary(kind => kind, kind => InventoryEventPolicy.GetCompletedArchiveCandidates(workspace.Inventory, kind).Length);
        foreach (var row in rows)
            row.CanBatchArchive = row.StateRank == 3 && row.Event != null && counts.GetValueOrDefault(row.Event.Kind) >= 2;
        return rows;
    });


}
