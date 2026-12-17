using System;
using BetterGenshinImpact.Service.AccountRecords.Model;

namespace BetterGenshinImpact.Service.AccountRecords;

/// <summary>Read compatible with old event structures; text parsing remains only at this boundary. </summary>
internal static class InventoryEventCompatibility
{
    /// <summary> Complete the association from the old explicit Id field without modifying the existing structured identifier or original history. </summary>
    internal static void RestoreErrorId(InventoryEvent item)
    {
        if (!string.IsNullOrEmpty(item.ErrorId) || item.Kind != "Report") return;
        foreach (var line in item.History)
        {
            if (!line.StartsWith("Id=", StringComparison.Ordinal)) continue;
            var end = line.IndexOf('；', 3);
            item.ErrorId = end < 0 ? line[3..] : line[3..end];
            return;
        }
    }
}
