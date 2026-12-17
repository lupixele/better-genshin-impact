using System;
using System.Globalization;
using Newtonsoft.Json;

namespace BetterGenshinImpact.Service.AccountRecords.Model;

/// <summary>A batch quantity with the same expiry time in an inventory record. </summary>
public sealed class InventoryExpiration
{
    /// <summary>The batch quantity must be a positive integer. </summary>
    public long Quantity { get; set; }
    /// <summary>Expiration time with time zone, normalized to UTC when written; not allowed by default. </summary>
    public string ExpiresAt { get; set; } = "";
    /// <summary>Expiration time for display and threshold calculation after verification by the storage layer. </summary>
    [JsonIgnore]
    public DateTimeOffset Time => DateTimeOffset.Parse(ExpiresAt, CultureInfo.InvariantCulture);
}
