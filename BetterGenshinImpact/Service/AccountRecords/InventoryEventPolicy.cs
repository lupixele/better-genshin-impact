using System;
using System.Collections.Generic;
using System.Linq;
using BetterGenshinImpact.Service.AccountRecords.Model;

namespace BetterGenshinImpact.Service.AccountRecords;

/// <summary>Unify the current prompt priority of items and the batch archiving qualifications of completed events. </summary>
public static class InventoryEventPolicy
{
    /// The <summary>status light shares priority with the bottom card. </summary>
    internal static int Priority(InventoryEvent item) => item.State == "Error" ? 0 :
        item.Kind == "ExpirationCheck" && item.State == "Pending" ? 1 :
        item.State == "Warning" ? 2 : item.State == "Pending" ? 3 : item.State == "Completed" ? 4 : 5;

    /// <summary>Select the current prompt from unarchived events and display the latest events with the same priority. </summary>
    public static InventoryEvent? SelectActive(IEnumerable<InventoryEvent> events) => events.Where(item => !item.Archived)
        .OrderBy(Priority)
        .ThenByDescending(item => item.Id, StringComparer.Ordinal).FirstOrDefault();

    /// <summary>Only select items that are currently showing green lights of the same type and have no inventory errors; completion events that are obscured by other prompts are retained. </summary>
    public static InventoryEvent[] GetCompletedArchiveCandidates(InventoryDocument inventory, string kind)
    {
        if (string.IsNullOrWhiteSpace(kind)) return [];
        return inventory.Events.Where(item => !item.Archived).GroupBy(item => item.Name, StringComparer.Ordinal)
            .Where(group => !inventory.Errors.ContainsKey(group.Key) && SelectActive(group) is { State: "Completed" } active && active.Kind == kind)
            .SelectMany(group => group.Where(item => item.State == "Completed" && item.Kind == kind)).ToArray();
    }
}
