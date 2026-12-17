using System.Collections.Generic;

namespace BetterGenshinImpact.GameTask.Common.Job;

/// <summary>
/// Result data from the backpack item counting task.
/// </summary>
public class InventoryCountData
{
    /// <summary>
    /// Mapping of found item names to quantities; not found items are not included, and -2 when an item is recognized but the quantity cannot be recognized.
    /// </summary>
    public Dictionary<string, int> Counts { get; set; } = [];
}
