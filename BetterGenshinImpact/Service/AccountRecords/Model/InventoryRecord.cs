using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace BetterGenshinImpact.Service.AccountRecords.Model;

/// <summary>The last inventory record accepted by a source; the head of the team represents the current inventory. </summary>
public sealed class InventoryRecord
{
    /// <summary> Optional batch expiry information; quantities not provided are not presumed to be permanent. </summary>
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public List<InventoryExpiration>? Expirations { get; set; }
    /// <summary>Verify the source’s primary reporting identifier; manual editing is empty. </summary>
    public string AttemptId { get; set; } = "";
    /// <summary>Non-negative inventory quantity. </summary>
    public long Quantity { get; set; }
    /// <summary>The actual collection or confirmation time of inventory quantity is uniformly saved as UTC and is not refreshed during import. </summary>
    public DateTimeOffset RecordedAt { get; set; }
    /// <summary>Identification in public source dictionaries. </summary>
    public string Source { get; set; } = "";
}

/// <summary>An item for batch reporting; the time when the inventory quantity is actually collected or confirmed must be carried. </summary>
public sealed class InventoryReport
{
    /// <summary>The optional quantity and expiration time list will be saved with this record, and the expiration information of other records will not be used. </summary>
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public List<InventoryExpiration>? Expirations { get; set; }
    /// <summary>Standard item name. </summary>
    public string Name { get; set; } = "";
    /// <summary> Optional source classification, only used for checking with local classifications and does not cover local dictionaries. </summary>
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public string? Category { get; set; }
    /// <summary>The number of source submissions. </summary>
    public long Quantity { get; set; }
    /// <summary>Required actual collection or confirmation time, must include time zone; not sending, receiving or importing time, invalid values ​​are retained as exceptions. </summary>
    public string? RecordedAt { get; set; }
}

/// <summary>Only save unprocessed inventory exceptions and manage them separately from effective inventory. </summary>
public sealed class InventoryError
{
    /// <summary>The exception type that can be distinguished by the caller. </summary>
    public string Code { get; set; } = "Validation";
    /// <summary>Process credentials to prevent new exceptions generated later by old pop-up window processing. </summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    /// <summary>Exception reasons and manual revision tips. </summary>
    public string Message { get; set; } = "";
    /// <summary>Occurrence time. </summary>
    public DateTimeOffset OccurredAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>Report source. </summary>
    public string Source { get; set; } = "";
    /// <summary>Original submission for revision and traceability. </summary>
    public InventoryReport Incoming { get; set; } = new();
    /// <summary>The snapshot of the valid record when the conflict occurred. </summary>
    public InventoryRecord? Current { get; set; }
    /// <summary>History acceptance flag; new errors are fixed to false, and the server is no longer allowed to accept error records. </summary>
    public bool CanAccept { get; set; }
}

/// <summary>Write results in batches to let the reporting party know which items need to be processed by the user. </summary>
public sealed class InventoryReportResult
{
    /// <summary>Category reminders that do not block quantity processing, the caller should display them separately from the rejection results. </summary>
    public Dictionary<string, string> Warnings { get; set; } = new(StringComparer.Ordinal);
    /// <summary>The number of repeated inputs ignored this time will not be regarded as a new exception. </summary>
    public int DuplicateCount { get; set; }
    /// <summary>The number of unhandled errors still associated with duplicate inputs. </summary>
    public int DuplicateErrorCount { get; set; }
    /// <summary>Normally accepted item names. </summary>
    public List<string> Accepted { get; set; } = [];
    /// <summary>Rejected name and human-readable reason. </summary>
    public Dictionary<string, string> Rejected { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>Single account inventory file; the two logical tables are saved atomically together to avoid inventory and exceptions being out of sync. </summary>
public sealed class InventoryDocument
{
    /// <summary>Whether this read has been merged and archived; complete before saving to avoid incorrect calculation of the retained quantity. </summary>
    [JsonIgnore]
    internal bool EventArchiveLoaded { get; set; }
    /// <summary>Archive date that has been placed but has not yet completed cleaning, for retry after interruption; cleared after successful cleaning. </summary>
    public HashSet<string> PendingArchiveCleanupDates { get; set; } = new(StringComparer.Ordinal);

    /// <summary>The name of the item at the top of the current UID; it only affects local display and will not be reported with the source. </summary>
    public HashSet<string> Prior { get; set; } = new(StringComparer.Ordinal);
    /// <summary>The current triggering round of the threshold rule will be retained after being archived until the condition is clearly lifted. </summary>
    public Dictionary<string, InventoryThresholdState> ThresholdStates { get; set; } = new();
    /// <summary>Lighting events and archive history are atomically saved together with the inventory. </summary>
    public List<InventoryEvent> Events { get; set; } = [];
    /// <summary>The deduplication certificates retained after clearing the history are grouped by items; they are reset when items are deleted. </summary>
    public Dictionary<string, HashSet<string>> EventReceipts { get; set; } = new(StringComparer.Ordinal);
    /// <summary>File format version. </summary>
    public int SchemaVersion { get; set; } = 1;
    /// <summary>Account ID. </summary>
    public string Uid { get; set; } = "";
    /// <summary>Qualified name to the nearest source record queue. </summary>
    public Dictionary<string, List<InventoryRecord>> Items { get; set; } = new(StringComparer.Ordinal);
    /// <summary>The standard name or the name that failed validation to the current exception. </summary>
    public Dictionary<string, InventoryError> Errors { get; set; } = new(StringComparer.Ordinal);
    /// <summary>Local last modified time, used for snapshot day division, and does not replace item record time. </summary>
    public DateTimeOffset? ModifiedAt { get; set; }
}
