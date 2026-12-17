using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using BetterGenshinImpact.Service.AccountRecords.Model;
using Newtonsoft.Json;

namespace BetterGenshinImpact.Service.AccountRecords;

/// <summary>Archived events are saved independently by date, and the main inventory file only retains active events. </summary>
public sealed partial class InventoryStore
{
    /// <summary> Use structured fields to calculate incremental deduplication keys and are not affected by field separators. </summary>
    private static string DeltaReceipt(string source, DateTimeOffset time) => "Delta:" + Convert.ToHexString(
        SHA256.HashData(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(new { Source = source, RecordedAt = time.UtcDateTime }))));

    /// <summary>New vouchers explicitly save UTC time to facilitate cleanup after confirming inventory coverage; the source still uses hashing. </summary>
    private static string DeltaReceiptPrefix(string source, DateTimeOffset time) =>
        "DeltaV2:" + time.UtcTicks.ToString(CultureInfo.InvariantCulture) + ":" +
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source))) + ":";

    /// <summary>Incremental content summary ignores expiration batch order and equivalent time zone representation. </summary>
    private static string DeltaContentKey(long quantity, List<InventoryExpiration>? expirations) => Convert.ToHexString(
        SHA256.HashData(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(new
        {
            Quantity = quantity,
            Expirations = expirations?.Select(item => item == null ? "null" : $"{item.Quantity}:{NormalizeReportTime(item.ExpiresAt)}")
                .OrderBy(value => value, StringComparer.Ordinal).ToArray()
        }))));

    /// <summary>Stable deduplication certificate with cleared history. </summary>
    /// <remarks>Valid incremental vouchers that are not covered by confirmed inventory are retained; old vouchers without time metadata are retained conservatively. </remarks>
    private static bool HasReceipt(InventoryDocument data, string name, string receipt) =>
        data.EventReceipts.TryGetValue(name, out var receipts) && receipts.Contains(receipt);

    /// <summary>The UTC archive date to which the event belongs. </summary>
    private static string ArchiveDate(InventoryEvent item) =>
        (item.EndedAt ?? item.RecordedAt).UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>Reliably save the history first, and then move it out from the main file; after interruption, deduplicate according to event ID. </summary>
    private void PersistInventory(InventoryDocument data)
    {
        if (!data.EventArchiveLoaded) LoadEventArchive(data);
        // All events share the same quota; only archived or completed records are eliminated to protect unresolved status.
        var removed = data.Events.Where(item => item.Archived || item.State == "Completed")
            .OrderBy(item => item.EndedAt ?? item.RecordedAt).ThenBy(item => item.Id)
            .Take(Math.Max(0, data.Events.Count - Settings().EventLimit)).ToArray();
        foreach (var item in removed)
        {
            if (item.Archived) data.PendingArchiveCleanupDates.Add(item.ArchiveFileDate ?? ArchiveDate(item));
            if (!data.EventReceipts.TryGetValue(item.Name, out var receipts)) data.EventReceipts[item.Name] = receipts = [];
            receipts.Add("Id:" + item.Id);
            if (!item.ItemDeleted)
            {
                if (item.Kind == "Delta")
                {
                    // Old credentials can be safely migrated with original events; error events no longer occupy the deduplication key of received events.
                    receipts.Remove(DeltaReceipt(item.Source, item.RecordedAt));
                    if (item.State != "Error") receipts.Add(DeltaReceiptPrefix(item.Source, item.RecordedAt) + DeltaContentKey(item.Quantity, item.Expirations));
                }
                if (item.ReportFingerprint.Length > 0) receipts.Add("Report:" + item.ReportFingerprint);
            }
        }
        var directory = Path.Combine(AccountDirectory(data.Uid), "events");
        var changed = data.Events.Where(item => item.Archived && item.ArchiveDirty).ToArray();
        foreach (var item in changed.Where(item => item.ArchiveFileDate != null && item.ArchiveFileDate != ArchiveDate(item)))
            data.PendingArchiveCleanupDates.Add(item.ArchiveFileDate!);
        // Unchanged dates are no longer read or serialized; only this change is merged, and other events within that date are retained.
        foreach (var group in changed.GroupBy(ArchiveDate))
        {
            var path = Path.Combine(directory, group.Key + ".json");
            var previous = Read<List<InventoryEvent>>(path);
            var merged = previous.Concat(group).GroupBy(item => item.Id).Select(items => items.Last()).ToList();
            if (JsonConvert.SerializeObject(previous) != JsonConvert.SerializeObject(merged)) Write(path, merged);
        }
        var events = data.Events;
        try
        {
            data.Events = events.Where(item => !item.Archived && !HasReceipt(data, item.Name, "Id:" + item.Id)).ToList();
            Write(Path.Combine(AccountDirectory(data.Uid), "inventory.json"), data);
        }
        finally { data.Events = events; }
        // The history is cleared after the credentials have been written to the main file; interrupted retry will not repeatedly receive cleared events.
        data.Events = events.Where(item => !HasReceipt(data, item.Name, "Id:" + item.Id)).ToList();
        var locations = data.Events.Where(item => item.Archived).ToDictionary(item => item.Id, ArchiveDate);
        foreach (var date in data.PendingArchiveCleanupDates)
        {
            var path = Path.Combine(directory, date + ".json");
            var previous = Read<List<InventoryEvent>>(path);
            var retained = previous.Where(item => !HasReceipt(data, item.Name, "Id:" + item.Id) &&
                (!locations.TryGetValue(item.Id, out var currentDate) || currentDate == date)).ToList();
            if (retained.Count != previous.Count)
            {
                if (retained.Count == 0) File.Delete(path);
                else Write(path, retained);
            }
            // Even if the master file cleanup is complete, the backups left over from the last interruption must be cleaned before tombstones can be undoed.
            File.Delete(path + ".bak");
        }
        // The recovery ID will be removed only after all archives have been successfully cleaned; any exceptions in the process will retain the dropped tombstones.
        var compacted = data.PendingArchiveCleanupDates.Count > 0;
        data.PendingArchiveCleanupDates.Clear();
        foreach (var pair in data.EventReceipts.ToArray())
        {
            var baseline = data.Items.GetValueOrDefault(pair.Key)?.FirstOrDefault();
            compacted |= pair.Value.RemoveWhere(value => value.StartsWith("Id:", StringComparison.Ordinal) ||
                baseline != null && value.StartsWith("DeltaV2:", StringComparison.Ordinal) &&
                long.TryParse(value.Split(':')[1], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks) &&
                ticks < baseline.RecordedAt.UtcTicks) > 0;
            if (pair.Value.Count == 0) data.EventReceipts.Remove(pair.Key);
        }
        if (compacted)
        {
            var retainedEvents = data.Events;
            try
            {
                data.Events = retainedEvents.Where(item => !item.Archived).ToList();
                Write(Path.Combine(AccountDirectory(data.Uid), "inventory.json"), data);
            }
            finally { data.Events = retainedEvents; }
        }
        foreach (var item in data.Events.Where(item => item.Archived))
        {
            item.ArchiveDirty = false;
            item.ArchiveFileDate = ArchiveDate(item);
        }
    }

    /// <summary>History is used for traceability and cross-archive deduplication. Duplicate increments are not allowed for ordinary archives. </summary>
    /// <remarks>The inventory page only reads active events; the event window and write operations that require historical deduplication read retained archives. </remarks>
    private void LoadEventArchive(InventoryDocument data, bool restoreBackup = true)
    {
        data.EventArchiveLoaded = true;
        var directory = Path.Combine(AccountDirectory(data.Uid), "events");
        if (!Directory.Exists(directory)) return;
        var events = new List<InventoryEvent>();
        foreach (var path in Directory.EnumerateFiles(directory, "*.json").OrderBy(path => path, StringComparer.Ordinal))
        {
            var archived = Read<List<InventoryEvent>>(path, restoreBackup);
            if (archived.Any(item => item == null || item.History == null || !item.Archived))
                throw new InvalidDataException($"The event archive file structure is incorrect and cannot be read: {path}.");
            var date = Path.GetFileNameWithoutExtension(path);
            foreach (var item in archived)
            {
                item.ArchiveDirty = false;
                item.ArchiveFileDate = date;
                // Compatible with the interruption status of the old version where only the tombstone has been placed and the date has not yet been placed yet to be cleared.
                if (HasReceipt(data, item.Name, "Id:" + item.Id)) data.PendingArchiveCleanupDates.Add(date);
            }
            events.AddRange(archived.Where(item => !HasReceipt(data, item.Name, "Id:" + item.Id)));
        }
        data.Events = events.Concat(data.Events).GroupBy(item => item.Id).Select(items => items.Last()).OrderBy(item => item.Id, StringComparer.Ordinal).ToList();
    }
}
