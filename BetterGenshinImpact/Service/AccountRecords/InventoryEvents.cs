using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using BetterGenshinImpact.Service.AccountRecords.Model;
using Newtonsoft.Json;

namespace BetterGenshinImpact.Service.AccountRecords;

/// <summary>Increment, verification and event archiving; all operations are serialized through the same storage lock. </summary>
public sealed partial class InventoryStore
{
    /// <summary>After verifying the new effective total inventory quantity, historical errors will be archived and merged into a confirmable orange light reminder. </summary>
    private static void ConfirmPreviousErrors(InventoryDocument data, string name, InventoryRecord record)
    {
        var errors = data.Events.Where(item => item.Name == name && item.State == "Error" && !item.Archived &&
            (item.Kind != "Delta" || !HasReliableDeltaTime(item) || item.RecordedAt < record.RecordedAt)).ToArray();
        if (errors.Length == 0 && !data.Errors.ContainsKey(name)) return;
        data.Errors.Remove(name);
        foreach (var error in errors)
        {
            error.VerificationSource = record.Source;
            error.VerificationId = record.AttemptId;
            Transition(error, "Error", "The current quantity has been verified by the new inventory report, and the original error has been converted into a historical reminder.", true);
        }
        const string message = "This material has had one or more errors and the current inventory quantity has been verified. The original error has been retained in history, please confirm and archive this reminder.";
        var warning = data.Events.FirstOrDefault(item => item.Name == name && item.Kind == "VerifiedErrorWarning" && !item.Archived);
        if (warning == null)
            warning = AddEvent(data, name, record.Source, "VerifiedErrorWarning", "Warning", record.Quantity, record.RecordedAt, message);
        else
        {
            warning.Source = record.Source;
            warning.Quantity = record.Quantity;
            warning.RecordedAt = record.RecordedAt;
            Transition(warning, "Warning", message);
        }
        warning.VerificationSource = record.Source;
        warning.VerificationId = record.AttemptId;
        warning.History.Add($"ConfirmedQuantity={record.Quantity}; RecordedAt={record.RecordedAt:O}; ErrorIds={string.Join(",", errors.Select(item => item.Id))}");
    }

    /// <summary>Only the legal increment occurrence time participates in the sequential comparison; missing, illegal or advanced time cannot permanently prevent re-verification. </summary>
    private static bool HasReliableDeltaTime(InventoryEvent item)
    {
        if (item.HasValidRecordedAt is { } valid) return valid;
        // The old event already has original time evidence; the parsing result must be consistent with the event time, and the reception time filled in at the time of failure cannot be misused.
        var raw = item.History.FirstOrDefault(line => line.StartsWith("RecordedAt=", StringComparison.Ordinal));
        if (raw == null) return false;
        var parsed = Parse(new InventoryReport { Quantity = 0, RecordedAt = raw[11..] }, item.Source,
            DateTimeOffset.UtcNow, out _);
        return parsed != null && parsed.RecordedAt == item.RecordedAt;
    }

    /// <summary>Update the classification orange light by item and source; classification conflicts do not modify the dictionary, do not participate in quantity rejection or incremental verification. </summary>
    private static void CheckReportedCategories(InventoryDocument data, string name, string source,
        IEnumerable<string?> categories, string localCategory, DateTimeOffset now, InventoryReportResult result)
    {
        var supplied = categories.Where(value => value != null).Select(value => value!.Trim()).Distinct(StringComparer.Ordinal).ToArray();
        if (supplied.Length == 0) return;
        var warning = data.Events.FirstOrDefault(item => !item.Archived && !item.ItemDeleted &&
            item.Name == name && item.Source == source && item.Kind == "CategoryWarning");
        if (supplied.All(value => value == localCategory))
        {
            // The reminder will end only if the consistent classification is clearly reported; omitting the classification does not mean that the conflict has been resolved.
            if (warning != null) Transition(warning, "Completed", "The classification of this report is consistent with the local one, and the classification reminder has ended.", true);
            return;
        }

        var invalid = supplied.Any(value => value.Length is 0 or > 128);
        var incoming = invalid ? "Invalid classification" : string.Join("、", supplied.Take(5));
        var message = $"The source reporting classification '{incoming}' is inconsistent or invalid with the local classification '{localCategory}'. The local classification has been retained; the quantity is independently verified. Please check the reporting feedback for the results.";
        result.Warnings[name] = message;
        if (warning == null)
            warning = AddEvent(data, name, source, "CategoryWarning", "Warning", 0, now, message);
        else
        {
            if (warning.RepeatCount < long.MaxValue) warning.RepeatCount++;
            warning.Message = message;
            warning.RecordedAt = now;
        }
        warning.LastReceivedAt = now;
        // Only the creation record and the latest classification evidence will be retained. Repeated reports will not add unlimited history.
        if (warning.History.Count > 1) warning.History.RemoveRange(1, warning.History.Count - 1);
        warning.History.Add($"{now:O} CategoryChecked Source={source}; LocalCategory={localCategory}; IncomingCategory={incoming}; RepeatCount={warning.RepeatCount}");
    }

    /// <summary>Only the similar completion events within the user-selected range that are not blocked when submitted are archived, and new events that appear later are not included. </summary>
    public Task<int> ArchiveCompletedEventsAsync(string uid, string kind, IReadOnlyCollection<string> eventIds) => Locked(() =>
    {
        var data = Load(uid);
        // Time conditions such as expiration may also change after the user opens the prompt, and needs to be updated first before confirming qualifications.
        var changed = RefreshThresholdWarnings(data);
        var selected = eventIds.ToHashSet(StringComparer.Ordinal);
        var completed = InventoryEventPolicy.GetCompletedArchiveCandidates(data, kind).Where(item => selected.Contains(item.Id)).ToArray();
        foreach (var item in completed) Transition(item, item.State, "Users have been archived in batches.", true);
        if (completed.Length > 0 || changed) PersistInventory(data);
        return completed.Length;
    });
    /// <summary> Obtain an increment that has not yet been verified; green light retention does not mean that the increment remains to be verified. </summary>
    private static InventoryEvent[] Pending(InventoryDocument data, string name) => data.Events
        .Where(item => item.Name == name && item.Kind == "Delta" && item.State == "Pending" && !item.Archived).ToArray();

    /// <summary>Save source name mapping; reporting evidence is carried by event records. </summary>
    private void SaveSources()
    {
        var path = Path.Combine(_root, "sources.json");
        Write(path, _sources);
        _sourceStamp = File.GetLastWriteTimeUtc(path);
    }

    /// <summary>Create status events with time and evidence. </summary>
    private static InventoryEvent AddEvent(InventoryDocument data, string name, string source, string kind, string state,
        long quantity, DateTimeOffset time, string message, long? baseline = null)
    {
        if (state != "Completed" && data.Events.Count(value => !value.Archived && value.State != "Completed") >= 5000)
            throw new InvalidDataException("The number of unarchived and uncompleted events has reached 5,000, and no new events of this type can be added at the moment. Please verify pending changes, processing errors, or archive archivable reminders before trying again; merely archiving completed events will not release this quota.");
        var item = new InventoryEvent { Name = name, Source = source, Kind = kind, State = state,
            Quantity = quantity, RecordedAt = time, Message = message, Baseline = baseline };
        item.History.Add($"{DateTimeOffset.UtcNow:O} EventCreated State={state}\nMessage={TraceMessage(message)}\nName={name}; Source={source}; Baseline={baseline}; Quantity={quantity}; RecordedAt={time:O}");
        data.Events.Add(item);
        return item;
    }

    /// <summary>Additional status history; event ID unchanged. </summary>
    private static void Transition(InventoryEvent item, string state, string message, bool archived = false)
    {
        item.ArchiveDirty = true;
        item.State = state;
        if (!archived) item.Message = message;
        item.Archived = archived;
        if (state == "Completed" || archived) item.EndedAt ??= DateTimeOffset.UtcNow;
        item.History.Add($"{DateTimeOffset.UtcNow:O} EventUpdated State={state}; Archived={archived}\nMessage={TraceMessage(message)}");
    }

    /// <summary>Verify the increment using the actual recorded time that has been verified, no earlier than any changes that have not yet been verified. </summary>
    private static string? VerificationError(InventoryDocument data, string name, InventoryRecord? candidate)
    {
        if (candidate == null) return null;
        var pending = Pending(data, name);
        if (pending.Length > 0 && candidate.RecordedAt == pending.Max(item => item.RecordedAt)) return "The inventory and changes to be verified are recorded at the same time, so it is impossible to determine the order. Please report inventory with a later actual collection time and retain time accuracy.";
        if (pending.Length > 0 && candidate.RecordedAt < pending.Max(item => item.RecordedAt)) return "The record time reported this time is earlier than the inventory change to be verified, and the changed quantity cannot be confirmed. Please collect and report again, or manually fill in the current actual inventory total after checking the game.";
        return null;
    }

    /// <summary>Verify all covered changes after receiving the effective inventory report. The inconsistency in the estimation itself is not a source error. </summary>
    private static void VerifyPending(InventoryDocument data, string name, InventoryRecord record)
    {
        var pending = Pending(data, name);
        if (pending.Length == 0) return;
        // Changes without a basis are covered by the current total inventory and cannot be compared assuming that the original inventory is zero.
        decimal? expected = pending[0].Baseline is { } baseline
            ? (decimal)baseline + pending.Sum(item => (decimal)item.Quantity) : null;
        var verificationId = record.AttemptId.Length > 0 ? record.AttemptId : Guid.NewGuid().ToString("N");
        foreach (var item in pending)
        {
            item.VerificationSource = record.Source;
            item.VerificationId = verificationId;
            item.VerifiedCorrect = expected.HasValue ? expected.Value == record.Quantity : null;
            Transition(item, "Completed", "This material has had increase or decrease information, and verification has been completed.");
            item.History.Add($"VerificationSource={record.Source}; Quantity={record.Quantity}; VerifiedCorrect={item.VerifiedCorrect}; RecordedAt={record.RecordedAt:O}");
        }
    }

    /// <summary>Incremental writing entry; deduplication by account, item, source and UTC time, manual editing of sources is not allowed. </summary>
    public Task<InventoryReportResult> ReportDeltaAsync(string uid, AccountRecordSource source, IEnumerable<InventoryDeltaReport> reports)
        => ReportDeltasAsync(uid, reports.Select(report => (source, report)));

    /// <summary>Cross-source increments are stably sorted by recording time, processed and saved in the same storage lock operation. </summary>
    private Task<InventoryReportResult> ReportDeltasAsync(string uid, IEnumerable<(AccountRecordSource Source, InventoryDeltaReport Report)> reports)
    {
        var batch = reports.Select(item => (Source: ValidateSource(item.Source),
            Report: new InventoryDeltaReport { Name = item.Report.Name, Delta = item.Report.Delta, RecordedAt = item.Report.RecordedAt,
                Expirations = item.Report.Expirations?.Select(value => value == null ? null! : new InventoryExpiration { Quantity = value.Quantity, ExpiresAt = value.ExpiresAt }).ToList() }))
            .OrderBy(item => DateTimeOffset.TryParse(item.Report.RecordedAt, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : DateTimeOffset.MaxValue).ToArray();
        // Consistent with full inventory reporting, empty names are rejected before persistence and cannot be aggregated into empty name error rows.
        if (batch.Any(item => string.IsNullOrWhiteSpace(item.Report.Name)))
            throw new ArgumentException("The item name cannot be empty or contain only blank characters. This batch of reports has not been saved.");
        if (batch.Any(item => item.Source.Reference == LocalQuantitySource || item.Source.Reference.Length is 0 or > 1024))
            throw new ArgumentException("Manually edited sources can only submit the current inventory total and cannot submit increased or decreased quantities. Please auto-reporters use their own source identification.");
        return Locked(() =>
        {
            var origins = Sources();
            var data = Load(uid); var settings = Settings(); Snapshot(data, settings);
            var definitions = Definitions();
            var result = new InventoryReportResult();
            foreach (var entry in batch)
            {
                var report = entry.Report;
                var reference = entry.Source.Reference;
                if (!origins.ContainsKey(reference)) origins[reference] = entry.Source;
                var name = report.Name.Trim();
                var attemptId = Convert.ToHexString(SHA256.HashData(
                    Encoding.UTF8.GetBytes(uid + "\n" + reference + "\n" + JsonConvert.SerializeObject(report))));
                var parsed = Parse(new InventoryReport { Quantity = 0, RecordedAt = report.RecordedAt }, reference, DateTimeOffset.UtcNow, out var reason);
                if (string.IsNullOrWhiteSpace(report.RecordedAt)) reason = "Inventory changes lack the time of occurrence, and this increase or decrease is not included in the calculation. Please provide the source with the time of occurrence and resubmit it with the time zone.";
                // Only received event constraints are accumulated again; failed events must be re-verified, and try again after correcting the input and supplementing the dictionary.
                var related = data.Events.Where(item => !item.ItemDeleted && item.Kind == "Delta" && item.Name == name &&
                    item.Source == reference && (parsed != null ? item.RecordedAt == parsed.RecordedAt : item.AttemptId == attemptId)).ToArray();
                var accepted = related.FirstOrDefault(item => item.State != "Error");
                var receiptPrefix = parsed == null ? "" : DeltaReceiptPrefix(reference, parsed.RecordedAt);
                var savedReceipt = parsed == null ? null : data.EventReceipts.GetValueOrDefault(name)?.FirstOrDefault(value => value.StartsWith(receiptPrefix, StringComparison.Ordinal));
                var legacyReceipt = parsed != null && HasReceipt(data, name, DeltaReceipt(reference, parsed.RecordedAt));
                var sameAccepted = accepted != null && accepted.Quantity == report.Delta && SameExpirations(accepted.Expirations, report.Expirations);
                if (sameAccepted || savedReceipt == receiptPrefix + DeltaContentKey(report.Delta, report.Expirations) ||
                    legacyReceipt && related.Length == 0 && savedReceipt == null)
                {
                    result.DuplicateCount++;
                    if (accepted != null)
                    {
                        if (accepted.RepeatCount < long.MaxValue) accepted.RepeatCount++;
                        accepted.LastReceivedAt = DateTimeOffset.UtcNow;
                        accepted.ArchiveDirty = true;
                    }
                    continue;
                }
                data.Items.TryGetValue(name, out var records);
                var baseline = records?.FirstOrDefault();
                if (name.Length is 0 or > 128 || !definitions.ContainsKey(name)) reason = "The names of items with inventory changes are empty, exceed 128 characters, or are not included. This increase or decrease is not included in the calculation. Please correct the name or add the item dictionary and resubmit.";
                else if (baseline != null && parsed != null && parsed.RecordedAt == baseline.RecordedAt) reason = "The recording time of inventory changes and inventory confirmation are the same, so it is impossible to judge the order. This increase or decrease is not included in the calculation. Please keep the actual time of occurrence and sufficient accuracy from the source.";
                else if (baseline != null && parsed != null && parsed.RecordedAt < baseline.RecordedAt) reason = "This change predates the current confirmed inventory and may have been included in that inventory, so it is not included in the imputation. Please check the time of occurrence and do not accumulate it repeatedly; if there is any doubt about the quantity, please check the game and manually fill in the current actual inventory total.";
                var pending = Pending(data, name);
                // When there is no confirmed inventory, signed changes are retained and a zero inventory baseline is not created; range verification is only applicable to existing baselines.
                // TODO: Requirement verification can determine compliance based on increments (such as +5); when negative numbers are involved, an error should be reported and left to be implemented by the requirements module.
                if (reason == null && baseline != null && parsed != null &&
                    !HasValidDeltaSequence(baseline, pending, report, parsed.RecordedAt))
                    reason = "After cumulative changes based on the time of occurrence, the quantity exceeds the effective inventory range (less than 0 or exceeds the upper limit of 64-digit integers), and this increase or decrease is not included in the calculation. Please check the change record, or manually fill in the current actual inventory total after viewing the game.";
                if (reason == null) reason = ValidateDeltaExpirations(report, baseline, pending);
                if (accepted != null || savedReceipt != null)
                    reason = "Increments have been received for the same item, source and time of occurrence, but this time with different content. Please check the source; if you need to correct the inventory, please report the new actual inventory total. Repeated accumulation or overwriting of received increments is not allowed.";
                // Exactly the same number of failed merges; successful retries only end errors for the same event and do not clear other inventory exceptions.
                var repeatedError = related.FirstOrDefault(item => item.State == "Error" && item.Quantity == report.Delta &&
                    SameExpirations(item.Expirations, report.Expirations));
                if (reason != null && repeatedError != null)
                {
                    if (repeatedError.RepeatCount < long.MaxValue) repeatedError.RepeatCount++;
                    repeatedError.LastReceivedAt = DateTimeOffset.UtcNow;
                    repeatedError.ArchiveDirty = true;
                    if (!repeatedError.Archived && repeatedError.Message != reason)
                        Transition(repeatedError, "Error", reason);
                    result.DuplicateCount++;
                    if (!repeatedError.Archived) result.DuplicateErrorCount++;
                    continue;
                }
                if (reason == null)
                    foreach (var error in related.Where(item => item.State == "Error" && !item.Archived))
                        Transition(error, "Error", "The same increment has been rechecked and received, and the original error has been corrected.", true);
                var item = AddEvent(data, name, reference, "Delta", reason == null ? "Pending" : "Error", report.Delta,
                    parsed?.RecordedAt ?? DateTimeOffset.UtcNow, reason ?? "The current increase or decrease is only an estimate and is subject to subsequent verification.", baseline?.Quantity);
                // The increment also preserves stable reporting identifiers and does not change the original deduplication rules based on source and time.
                item.AttemptId = attemptId;
                item.HasValidRecordedAt = parsed != null;
                item.History.Add("RecordedAt=" + report.RecordedAt);
                item.Expirations = report.Expirations;
                item.History.Add("Current=" + Newtonsoft.Json.JsonConvert.SerializeObject(baseline));
                if (reason == null) result.Accepted.Add(name); else result.Rejected[name] = reason;
            }
            Save(data); SaveSources(); return result;
        });
    }

    /// <summary>Verify the entire set of display versions within the lock; any change will reject the entire operation to avoid partial archiving. </summary>
    private static InventoryEvent[] GetUnchangedNoticeEvents(InventoryDocument data, string name, IReadOnlyDictionary<string, string> versions)
    {
        var selected = data.Events.Where(item => versions.ContainsKey(item.Id)).ToArray();
        if (selected.Length != versions.Count || selected.Any(item => item.Name != name || item.Archived || item.ItemDeleted ||
            item.ContentVersion != versions[item.Id]))
            throw new InvalidOperationException("The prompt content has been updated and the current operation has not been executed. Please refresh and reconfirm.");
        return selected;
    }

    /// <summary>Verify and archive reminders or independent errors displayed by the card once, and do not process events that are added or updated later. </summary>
    public Task ArchiveNoticeEventsAsync(string uid, string name, IReadOnlyDictionary<string, string> eventVersions)
    {
        var versions = eventVersions.ToDictionary(pair => pair.Key, pair => pair.Value);
        return Locked(() =>
        {
            var data = Load(uid);
            var selected = GetUnchangedNoticeEvents(data, name, versions);
            if (selected.Any(item => item.State is not ("Warning" or "Error") ||
                data.Errors.TryGetValue(name, out var error) && item.ErrorId == error.Id))
                throw new InvalidOperationException("The current event cannot be archived directly. Please refresh and handle the corresponding exception or verify the inventory.");
            foreach (var item in selected) Transition(item, item.State, "User confirmed.", true);
            if (selected.Length > 0) PersistInventory(data);
            return true;
        });
    }

    /// <summary>Retain or archive events; Pending does not allow direct archiving, and conflicts must be resolved first when there are unprocessed inventory errors. </summary>
    public Task UpdateEventAsync(string uid, string id, bool keep, bool acknowledge) => Locked(() =>
    {
        var data = Load(uid);
        var item = data.Events.SingleOrDefault(value => value.Id == id) ?? throw new InvalidOperationException("The event no longer exists and may have been cleaned up. Please refresh the event list and select again.");
        if (keep) { item.ArchiveDirty = true; item.KeepNotice = true; item.History.Add($"{DateTimeOffset.UtcNow:O} KeepNotice=True"); }
        else if (acknowledge && !item.Archived && item.State != "Pending")
        {
            if (data.Errors.TryGetValue(item.Name, out var error) && item.ErrorId == error.Id)
                throw new InvalidOperationException("This exception has not been handled and cannot be archived directly. Please discard the exception report; you can also check the game and manually fill in the current actual inventory total. After saving, the item will be archived as having an exception.");
            Transition(item, item.State, "User confirmed.", true);
        }
        PersistInventory(data);
        return true;
    });

    /// <summary>Archive unprocessed red light incidents and retain all historical evidence. </summary>
    private static void ArchiveErrors(InventoryDocument data, string name, string reason)
    {
        foreach (var item in data.Events.Where(item => item.Name == name && item.State == "Error" && !item.Archived))
            Transition(item, "Error", reason, true);
    }
}
