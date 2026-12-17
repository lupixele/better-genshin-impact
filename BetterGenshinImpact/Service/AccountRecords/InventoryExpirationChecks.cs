using System;
using System.Linq;
using BetterGenshinImpact.Service.AccountRecords.Model;

namespace BetterGenshinImpact.Service.AccountRecords;

/// <summary>The built-in verification reminder for expired inventory does not rely on user threshold rules and does not automatically deduct inventory. </summary>
public sealed partial class InventoryStore
{
    /// <summary> Each item will retain at most one event to be checked; missing expiration information will not be considered resolved. </summary>
    private static bool RefreshExpirationChecks(InventoryDocument data)
    {
        var changed = false;
        var now = DateTimeOffset.UtcNow;
        foreach (var pair in data.Items)
        {
            var record = pair.Value.FirstOrDefault();
            if (record == null) continue;
            if (record.Quantity > 0 && record.Expirations == null) continue;
            var pending = data.Events.FirstOrDefault(item => item.Name == pair.Key && item.Kind == "ExpirationCheck" && !item.Archived);
            var expired = record.Quantity > 0 && record.Expirations?.Any(batch => batch.Time <= now) == true;
            if (expired && pending == null)
            {
                AddEvent(data, pair.Key, record.Source, "ExpirationCheck", "Pending", record.Quantity, now,
                    "There are expired batches in the record and the inventory has not been automatically deducted yet. Please re-collect and report the expiration information, or manually fill in the current actual inventory total after checking the game.");
                changed = true;
            }
            else if (!expired && pending != null)
            {
                Transition(pending, "Completed", "Inventory has been updated and checks for expired batches have been completed.", true);
                changed = true;
            }
        }
        return changed;
    }
}
