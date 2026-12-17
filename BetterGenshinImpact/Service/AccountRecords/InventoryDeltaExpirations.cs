using System;
using System.Collections.Generic;
using System.Linq;
using BetterGenshinImpact.Service.AccountRecords.Model;

namespace BetterGenshinImpact.Service.AccountRecords;

/// <summary> Incremental expiration batch verification and calculation, confirming that the inventory is only updated by complete reporting or manual revision. </summary>
public sealed partial class InventoryStore
{
    /// <summary>Check each historical time point after inserting late increments, and it is prohibited to borrow from future warehousing to offset previous excess consumption. </summary>
    private static bool HasValidDeltaSequence(InventoryRecord baseline, InventoryEvent[] pending,
        InventoryDeltaReport incoming, DateTimeOffset recordedAt)
    {
        var quantity = (decimal)baseline.Quantity;
        // Uses the same stable time sorting as expiration reckoning; same-time records are sorted in the order they were received.
        foreach (var delta in pending.Select(item => (item.RecordedAt, Quantity: item.Quantity))
                     .Append((RecordedAt: recordedAt, Quantity: incoming.Delta)).OrderBy(item => item.RecordedAt))
        {
            quantity += delta.Quantity;
            if (quantity < 0 || quantity > long.MaxValue) return false;
        }
        return true;
    }
    /// <summary>The increment to be verified is replayed according to time. The earliest expired batch is used first for consumption, and the unspecified expired quantity is consumed last. </summary>
    public static List<InventoryExpiration>? EstimateExpirations(InventoryRecord record, IEnumerable<InventoryEvent> events)
    {
        var pending = events.Where(item => item.Kind == "Delta" && item.State == "Pending" && !item.Archived)
            .OrderBy(item => item.RecordedAt).ToArray();
        if (record.Expirations == null && !pending.Any(item => item.Expirations != null)) return null;
        var batches = record.Expirations?.Select(item => new InventoryExpiration { Quantity = item.Quantity, ExpiresAt = item.ExpiresAt }).ToList() ?? [];
        foreach (var delta in pending)
        {
            if (delta.Quantity > 0 && delta.Expirations != null)
                batches.AddRange(delta.Expirations.Select(item => new InventoryExpiration { Quantity = item.Quantity, ExpiresAt = item.ExpiresAt }));
            if (delta.Quantity >= 0) continue;
            // Use decimal to avoid long.MinValue negation overflow; the remainder comes from unspecified expiry inventory.
            var remaining = -(decimal)delta.Quantity;
            foreach (var batch in batches.OrderBy(item => item.Time))
            {
                var consumed = Math.Min(remaining, batch.Quantity);
                batch.Quantity -= (long)consumed;
                remaining -= consumed;
                if (remaining == 0) break;
            }
            batches.RemoveAll(item => item.Quantity == 0);
        }
        return batches.OrderBy(item => item.Time).ToList();
    }

    /// <summary>The number of new batches must be consistent with the increment; when it is reduced, it will be calculated by the system, and new expired batches will not be accepted. </summary>
    private static string? ValidateDeltaExpirations(InventoryDeltaReport report, InventoryRecord? baseline, InventoryEvent[] pending)
    {
        if (report.Delta <= 0)
            return report.Expirations is { Count: > 0 } ? "This change did not increase inventory, but came with new expiration batches. Please remove the new batch from the source and re-submit it; the reduced quantity will be calculated by the system based on the earliest expired batch." : null;
        var tracked = baseline?.Expirations is { Count: > 0 } || pending.Any(item => item.Expirations is { Count: > 0 });
        if (report.Expirations is not { Count: > 0 })
            return tracked ? "This item is recording the expiration batch, and this addition lacks expiration information. Please provide the source with the expiration time corresponding to the new quantity and re-submit it." : null;
        var error = ValidateExpirations(report.Expirations, report.Delta);
        if (error != null) return error;
        return report.Expirations.Sum(item => (decimal)item.Quantity) != report.Delta
            ? "The total quantity of new expired batches is inconsistent with the quantity added this time. Please check the source and resubmit." : null;
    }
}
