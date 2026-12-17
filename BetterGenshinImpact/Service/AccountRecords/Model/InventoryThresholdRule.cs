namespace BetterGenshinImpact.Service.AccountRecords.Model;

/// <summary>Inventory quantity or expiration days rule, the script will not be executed. </summary>
public sealed class InventoryThresholdRule
{
    /// <summary>Stable rule flag. After modifying the judgment conditions, it will be regarded as a new round of rules. </summary>
    public string Id { get; set; } = "";
    /// <summary> Whether to enable or not, the example rule is disabled by default. </summary>
    public bool Enabled { get; set; }
    /// <summary>Accurate Chinese standard item name. </summary>
    public string Name { get; set; } = "";
    /// <summary>QuantityBelow means insufficient inventory, ExpiresWithinDays means impending or expired. </summary>
    public string Kind { get; set; } = "QuantityBelow";
    /// <summary>Triggered when strictly less than this number or number of days, must be a positive number. </summary>
    public decimal Threshold { get; set; } = 1;
    /// <summary>This rule is an independent prompt; if it is empty, the default description will be generated according to this condition. </summary>
    public string Message { get; set; } = "";
}

/// <summary>Save condition duration by UID, without relying on archived records that may be purged. </summary>
public sealed class InventoryThresholdState
{
    /// The <summary> rule corresponds to the item. When the item is deleted, the round is cleared and it does not rely on the archive to still exist. </summary>
    public string Name { get; set; } = "";
    /// <summary>The serialized signature defined by the current condition. </summary>
    public string Signature { get; set; } = "";
    /// <summary>The reminder event ID of this round; when the condition continues to be true, it will not be re-created even if it is archived. </summary>
    public string EventId { get; set; } = "";
}
