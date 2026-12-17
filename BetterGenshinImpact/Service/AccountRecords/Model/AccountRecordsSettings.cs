using System.Collections.Generic;
using System;
using Newtonsoft.Json;

namespace BetterGenshinImpact.Service.AccountRecords.Model;

/// <summary>The source and save settings shared by the three account record modules. </summary>
public sealed class AccountRecordsSettings
{
    /// <summary>The image cache switch shared by all sub-tables. Turn it off without modifying or deleting the existing disk cache. </summary>
    /// <remarks>
    /// Agreement: When enabled, reading, display, and cache creation are allowed; when disabled, requests from peripheral programs to create or update caches are ignored, and data reporting is still processed normally.
    /// TODO: At present, only reading and display control are implemented. This switch needs to be connected to the unified cache write entrance in the future.
    /// The toggle switch itself does not delete files; active cleanup and write-time capacity elimination are respectively handled by the cache service.
    /// </remarks>
    public bool UseImageCache { get; set; } = true;
    /// <summary>When the item icon is missing, the line number is displayed instead of the block occupancy, which is turned off by default. </summary>
    public bool ShowMissingIconRowNumbers { get; set; }
    /// <summary>Whether to display the inventory expiration time column, it is hidden by default and will not be automatically opened because the data contains expiration information. </summary>
    public bool ShowExpirationColumn { get; set; }
    /// <summary>The number of recent sources for each material, including the current item, ranging from 1 to 10. </summary>
    public int RecentLimit { get; set; } = 5;
    /// <summary> Whether to automatically generate date snapshots. </summary>
    public bool SnapshotsEnabled { get; set; } = true;
    /// <summary>The number of dates for which snapshots are retained, ranging from 1 to 30. </summary>
    public int SnapshotLimit { get; set; } = 7;
    /// <summary>The events of each UID retain a soft upper limit, ranging from 1000 to 50000; unresolved events are not automatically cleared. </summary>
    public int EventLimit { get; set; } = 5000;
    /// <summary>Compatible with old settings; only deserialization, subsequent saves use EventLimit. </summary>
    [JsonProperty("ArchivedEventLimit")]
    private int LegacyArchivedEventLimit { set => EventLimit = Math.Clamp(value, 1000, 50000); }
    /// <summary>Prioritize displaying readable source names. </summary>
    public bool PreferReadableSource { get; set; } = true;
}

/// <summary>The source description shared across accounts does not save the temporary execution directory. </summary>
public sealed class AccountRecordSource
{
    /// <summary> is only used for migration of old source files and will no longer be written to the dictionary. </summary>
    [JsonIgnore]
    internal List<InventorySourceAttempt> LegacyAttempts { get; private set; } = [];
    /// <summary>Receive the old batch record, which will be hosted by the event store after the migration is completed. </summary>
    [JsonProperty("Attempts")]
    private List<InventorySourceAttempt> ImportedAttempts { set => LegacyAttempts = value; }
    /// <summary>Directory or built-in task ID, including warehouse prefix to distinguish directories with the same name. </summary>
    public string Reference { get; set; } = "";
    /// <summary>The human-readable name when reporting. </summary>
    public string DisplayName { get; set; } = "";
}

/// <summary>Supplementary dictionary entries, including initial values ​​and user-added content; model resources are not modified. </summary>
public sealed class InventoryItemOverride
{
    /// <summary>Supplementary classification; overwriting is not allowed when the original dictionary already has non-empty classifications. </summary>
    public string Category { get; set; } = "";
}

/// <summary>Read the required accounts, sources and settings snapshots at once. </summary>
public sealed class InventoryWorkspace
{
    /// <summary>The modification time of the total table file when reading is only used to determine whether to reuse the display snapshot. </summary>
    [JsonIgnore]
    public DateTime UpdatedAt { get; set; }
    /// <summary>Rule configuration errors are independently prompted and do not affect inventory reading and reporting. </summary>
    public string? WarningRuleError { get; set; }
    /// <summary>The public directory superimposes the name and category added by the user. </summary>
    public Dictionary<string, string> Definitions { get; set; } = [];
    /// <summary>Account inventory and exceptions. </summary>
    public InventoryDocument Inventory { get; set; } = new();
    /// <summary>Public source description. </summary>
    public Dictionary<string, AccountRecordSource> Sources { get; set; } = [];
    /// <summary>Storage and display settings. </summary>
    public AccountRecordsSettings Settings { get; set; } = new();
}
