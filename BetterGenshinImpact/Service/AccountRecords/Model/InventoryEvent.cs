using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;

namespace BetterGenshinImpact.Service.AccountRecords.Model;

/// <summary>Traceable inventory events; archive retention evidence, and old archives will be cleared only when the retention limit is exceeded. </summary>
public sealed class InventoryEvent
{
    /// <summary>Whether the archive changes need to be saved in this transaction; clear it after reading the archive, and new events need to be saved by default. </summary>
    [JsonIgnore]
    internal bool ArchiveDirty { get; set; } = true;
    /// <summary>The date when the archive is read, used for compatibility with moving the archive date after filling in the end point of old events. </summary>
    [JsonIgnore]
    internal string? ArchiveFileDate { get; set; }
    /// <summary>The content version when displayed; does not drop to disk, is compatible with old events and can capture any content updates on the original ID. </summary>
    [JsonIgnore]
    public string ContentVersion => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(this))));
    /// <summary> Whether the incremental original time passes the verification; the old event is empty, read the original evidence to judge. </summary>
    public bool? HasValidRecordedAt { get; set; }
    /// <summary>Positive increments clearly report new expiration batches; negative increments are calculated based on the earliest expiration priority. </summary>
    public List<InventoryExpiration>? Expirations { get; set; }
    /// <summary>UTC creation time plus a random suffix, which remains unchanged after creation. </summary>
    public string Id { get; set; } = DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmssfffffff", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N")[..8];
    /// <summary>Item name. </summary>
    public string Name { get; set; } = "";
    /// <summary>Error, Warning, Pending, Completed, Aborted, Planned; Aborted means that verification is replaced by manual inventory, and Planned is left to the demand module. </summary>
    public string State { get; set; } = "Pending";
    /// <summary>Read compatible with old color state values. </summary>
    public static string NormalizeState(string state, string kind) => state switch
    {
        "Red" => "Error", "Yellow" => kind == "SourceWarning" ? "Warning" : "Pending", "Warning" when kind == "Delta" => "Pending", "Green" or "Complete" => "Completed", "Gray" => "Planned", _ => state
    };
    /// <summary>Event types Delta, Report, CategoryWarning, ThresholdWarning, ExpirationCheck, VerifiedErrorWarning; SourceWarning is only compatible with historical records. </summary>
    public string Kind { get; set; } = "Report";
    /// <summary>Verify the reported batches for user feedback deduplication. </summary>
    public string AttemptId { get; set; } = "";
    /// <summary>corresponds to the stable identification of inventory errors; the business association does not rely on historical description text. </summary>
    public string ErrorId { get; set; } = "";
    /// <summary>Stable fingerprints that failed to be entered will no longer participate in deduplication after deleting items. </summary>
    public string ReportFingerprint { get; set; } = "";
    /// <summary> Repeat the cumulative number of failed inputs or category reminders from the same source, and do not add repeated rows to the history. </summary>
    public long RepeatCount { get; set; } = 1;
    /// <summary>The UTC time of the last time a repeated failed input or classification reminder was received. </summary>
    public DateTimeOffset? LastReceivedAt { get; set; }
    /// <summary>Whether it has been archived can be set by user operation or system status update, which is not equivalent to successful verification. </summary>
    public bool Archived { get; set; }
    /// <summary>The item has been explicitly deleted; the history is retained, but will not participate in the incremental deduplication after reconstruction. </summary>
    public bool ItemDeleted { get; set; }
    /// <summary>Whether to retain the green light prompt after completion. </summary>
    public bool KeepNotice { get; set; }
    /// <summary>Enter source. </summary>
    public string Source { get; set; } = "";
    /// <summary>Enter the recording time and the basis for incremental deduplication. </summary>
    public DateTimeOffset RecordedAt { get; set; }
    /// <summary>The time when the event was verified or archived; subsequent archiving does not cover the completed time. </summary>
    public DateTimeOffset? EndedAt { get; set; }
    /// <summary>The list displays the start and end times of events in the local time zone and is not written to storage. </summary>
    [JsonIgnore]
    public string TimeRange
    {
        get
        {
            var start = Id.Length >= 22 && DateTimeOffset.TryParseExact(Id[..22], "yyyyMMdd-HHmmssfffffff", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var created) ? created : RecordedAt;
            var end = EndedAt;
            // Compatible with older events where the endpoint field has not yet been stored, only explicitly completed or archived history items are taken.
            if (end == null && (Archived || State == "Completed"))
            {
                foreach (var line in History)
                {
                    var separator = line.IndexOf(' ');
                    if (separator > 0 && (line.Contains(" Green：") || line.Contains("Archived:")) &&
                        DateTimeOffset.TryParse(line[..separator], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
                    {
                        end = time;
                        break;
                    }
                }
            }
            return end is { } finished
                ? $"{start.ToLocalTime():yyyy-MM-dd HH:mm:ss} → {finished.ToLocalTime():yyyy-MM-dd HH:mm:ss}"
                : $"{start.ToLocalTime():yyyy-MM-dd HH:mm:ss}";
        }
    }
    /// <summary>Increment value or original reported quantity. </summary>
    public long Quantity { get; set; }
    /// <summary> Confirmed inventory when event is created. </summary>
    public long? Baseline { get; set; }
    /// <summary>Verify source. </summary>
    public string VerificationSource { get; set; } = "";
    /// <summary>Same round verification flag to avoid adding previously completed changes to the current round summary. </summary>
    public string VerificationId { get; set; } = "";
    /// <summary> Whether the cumulative calculation is consistent with the verified quantity; a blank value means that it has not been verified or the original inventory benchmark is missing and cannot be compared. </summary>
    public bool? VerifiedCorrect { get; set; }
    /// <summary>The first line of the two-line prompt. </summary>
    public string Message { get; set; } = "";
    /// <summary>Full status history and raw input for log details to view. </summary>
    public List<string> History { get; set; } = [];
}

/// <summary>Independent incremental input, manual editors do not use this model. </summary>
public sealed class InventoryDeltaReport
{
    /// <summary>The expiration batch corresponding to the new quantity; when items with expiry information are added, complete information must be provided. </summary>
    public List<InventoryExpiration>? Expirations { get; set; }
    /// <summary>Standard name. </summary>
    public string Name { get; set; } = "";
    /// <summary>Signed changing quantity. </summary>
    public long Delta { get; set; }
    /// <summary>The actual change time with time zone must be provided. </summary>
    public string RecordedAt { get; set; } = "";
}

/// <summary> Once verified and reported, any red light in the batch will be recorded as an error in the report. </summary>
public sealed class InventorySourceAttempt
{
    /// <summary>Batch identification. </summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    /// <summary>Associated account. </summary>
    public string Uid { get; set; } = "";
    /// <summary>Record time. </summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>Red light or manual feedback error; the same batch will not be counted repeatedly. </summary>
    public bool Failed { get; set; }
    /// <summary>Complete error summary, retaining up to twenty recent reports. </summary>
    public List<string> Errors { get; set; } = [];
}
