using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Service.AccountRecords.Model;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Service.AccountRecords;

/// <summary>Unified read and write entry for inventory; cross-process serialization, local merging, atomic saves and bounded date snapshots. </summary>
public sealed partial class InventoryStore
{
    /// <summary>The manual modification source corresponds to the actual writing method, and the display name is maintained independently. </summary>
    private const string LocalQuantitySource = "AccountRecords." + nameof(SetLocalQuantityAsync);

    /// <summary>Compatible with early manual editing sources to avoid duplication of the same source in the queue. </summary>
    private static string NormalizeSource(string source) => source is "Local/AccountRecords" or "AccountRecords.LocalEdit"
        ? LocalQuantitySource : source;
    /// <summary>Unify the source constraints of all reporting entries, and empty display names fall back to the actual source. </summary>
    private static AccountRecordSource ValidateSource(AccountRecordSource source)
    {
        var reference = NormalizeSource(source.Reference?.Trim() ?? "");
        var displayName = string.IsNullOrWhiteSpace(source.DisplayName) ? reference : source.DisplayName.Trim();
        if (reference.Length is 0 or > 1024 || displayName.Length > 1024)
            throw new ArgumentException("The source information does not meet the requirements: the source ID cannot be empty, and neither the ID nor the display name can exceed 1024 characters.");
        return new AccountRecordSource { Reference = reference, DisplayName = reference == LocalQuantitySource ? "Komagaya - human editor" : displayName };
    }
    /// <summary>Account data root directory. </summary>
    private readonly string _root;
    /// <summary>Shared model dictionary. </summary>
    private readonly InventoryCatalog _catalog;
    /// <summary>Inter-process mutex name for the same data root. </summary>
    private readonly string _mutexName;
    /// <summary>The source dictionary in the current reading transaction, the page does not need to read the resource list line by line. </summary>
    private Dictionary<string, AccountRecordSource> _sources = [];
    /// <summary>Source file version, used to detect updates from other processes. </summary>
    private DateTime _sourceStamp;

    /// <summary>Use user data in the current running directory. </summary>
    public InventoryStore(InventoryCatalog catalog) : this(catalog, Global.Absolute(@"User\AccountRecords")) { }

    /// <summary>Allows tests to use independent data roots. </summary>
    public InventoryStore(InventoryCatalog catalog, string root)
    {
        _catalog = catalog;
        _root = Path.GetFullPath(root);
        _mutexName = "Local\\BetterGI.AccountRecords." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(_root.ToUpperInvariant())));
    }

    /// <summary>The read, modify, and write operations are executed serially in the background; the mutex is acquired and released in the same thread, and cross-file rollback is not provided. </summary>
    private Task<T> Locked<T>(Func<T> action, bool initialize = true) => Task.Run(() =>
    {
        using var mutex = new Mutex(false, _mutexName);
        var acquired = false;
        try
        {
            try { acquired = mutex.WaitOne(TimeSpan.FromSeconds(10)); }
            catch (AbandonedMutexException) { acquired = true; }
            if (!acquired) throw new IOException("The Koga House record is being used by other operations, and the access permission has not been obtained after waiting for ten seconds.");
            if (initialize) EnsureSupplementaryDictionary();
            return action();
        }
        finally { if (acquired) mutex.ReleaseMutex(); }
    });

    /// <summary> Create a supplementary dictionary when used for the first time; existing files (including empty files) will not be overwritten, and entries deleted by the user will not be replaced. </summary>
    private void EnsureSupplementaryDictionary()
    {
        var path = Path.Combine(_root, "item-overrides.json");
        if (File.Exists(path)) return;
        Write(path, CreatePresetCategories());
    }

    /// <summary>The preset categories shared by first initialization and manual recovery only contain clear standard names and do not contain fake ones. </summary>
    private static Dictionary<string, InventoryItemOverride> CreatePresetCategories() =>
        new(StringComparer.Ordinal)
        {
            ["rough stone"] = new() { Category = "rare currency" },
            ["Mora"] = new() { Category = "common currency" },
            ["Crystal of Creation"] = new() { Category = "rare currency" },
            ["Original resin"] = new() { Category = "Resin" },
            ["Concentrated resin"] = new() { Category = "Resin" },
            ["fragile resin"] = new() { Category = "Resin" },
            ["Transient Resin"] = new() { Category = "Resin" }
        };

    /// <summary>Restore the preset classification and retain other entries; verify, merge and save in the storage lock, and retain the backup of existing files through Write. </summary>
    public Task RestorePresetCategoriesAsync() => Locked(() =>
    {
        var path = Path.Combine(_root, "item-overrides.json");
        var entries = Read<Dictionary<string, InventoryItemOverride>>(path);
        foreach (var pair in CreatePresetCategories()) entries[pair.Key] = pair.Value;
        Write(path, entries);
        return true;
    });

    /// <summary>Replace all account records with the initial default; prepare a new directory first, and restore the original directory if the replacement fails. </summary>
    public Task ResetToDefaultsAsync() => Locked(() =>
    {
        var replacement = _root + ".reset-" + Guid.NewGuid().ToString("N");
        var backup = _root + ".backup-" + Guid.NewGuid().ToString("N");
        // Presets do not contain UIDs or inventories; the model dictionary is provided by the resource pack, and the supplementary dictionary restores built-in entries.
        try
        {
            Write(Path.Combine(replacement, "settings.json"), new AccountRecordsSettings());
            Write(Path.Combine(replacement, "item-overrides.json"), CreatePresetCategories());
            Write(Path.Combine(replacement, "sources.json"), new Dictionary<string, AccountRecordSource>());
            Write(Path.Combine(replacement, "warning-rules.json"), new InventoryWarningRule { InventoryRules = CreateInventoryRuleExamples() });
            Directory.Move(_root, backup);
            try { Directory.Move(replacement, _root); }
            catch
            {
                Directory.Move(backup, _root);
                throw;
            }
            // The original data is retained in a separate backup directory and is no longer read by account lists, snapshots or dictionaries.
            _sources = [];
            _sourceStamp = default;
            _thresholdRuleError = null;
            return true;
        }
        finally
        {
            if (Directory.Exists(replacement)) Directory.Delete(replacement, true);
        }
    });

    /// <summary>The game UID uses nine to ten ASCII digits, and the first digit cannot be zero. </summary>
    public static bool IsValidUid(string uid) => Regex.IsMatch(uid, @"\A[1-9][0-9]{8,9}\z");
    /// <summary>First exclude non-numeric paths, then verify the 9-10 digit UID and return to the account directory. </summary>
    private string AccountDirectory(string uid)
    {
        if (!Regex.IsMatch(uid, @"\A[0-9]{1,20}\z")) throw new ArgumentException("UID must be 9 to 10 digits and the first digit is non-zero.");
        if (!IsValidUid(uid))
            throw new ArgumentException("UID must be 9 to 10 digits and the first digit is non-zero.");
        return Path.Combine(_root, uid);
    }

    /// <summary>
    /// List UIDs of existing data directories according to recent record changes; empty accounts are listed next. The page's UID list is instead provided by the Pulonia account directory.
    /// Only the data directories on disk (such as reset and test) are listed here.
    /// </summary>
    public Task<string[]> ListUidsAsync() => Task.Run(() => !Directory.Exists(_root) ? [] :
        Directory.EnumerateDirectories(_root).Select(Path.GetFileName)
            .Where(name => name != null && IsValidUid(name)).Cast<string>()
            .OrderByDescending(LastModified).ThenBy(name => name, StringComparer.Ordinal).ToArray());

    /// <summary>Only read the summary file modification time to sort the accounts, and do not deserialize the inventory of each account. </summary>
    private DateTimeOffset LastModified(string uid)
    {
        var path = Path.Combine(AccountDirectory(uid), "inventory.json");
        try
        {
            return File.Exists(path)
                ? new DateTimeOffset(File.GetLastWriteTimeUtc(path))
                : DateTimeOffset.MinValue;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return DateTimeOffset.MinValue;
        }
    }

    /// <summary>When returning to the page, only the total table modification time is checked, the content is not read, and maintenance or storage write locks are not entered. </summary>
    public Task<DateTime> GetInventoryUpdatedAtAsync(string uid) =>
        Task.Run(() => File.GetLastWriteTimeUtc(Path.Combine(AccountDirectory(uid), "inventory.json")));

    /// <summary>Explicitly create an empty account and do not generate fictitious inventory; the page no longer adds a UID manually, and it is still used to create a data directory when importing empty inventory. </summary>
    public Task AddUidAsync(string uid) => Locked(() =>
    {
        if (!IsValidUid(uid)) throw new ArgumentException("UID must be 9 to 10 digits and the first digit is non-zero.");
        var path = Path.Combine(AccountDirectory(uid), "inventory.json");
        if (!File.Exists(path)) Write(path, new InventoryDocument { Uid = uid });
        return true;
    });

    /// <summary>Whether the UID already has the Kogaya data directory; UIDs that cannot be used for Kogaya (such as the first digit is 0) are unlikely to have data and will directly return false. </summary>
    public Task<bool> HasUidDataAsync(string uid) => !IsValidUid(uid)
        ? Task.FromResult(false)
        : Task.Run(() => Directory.Exists(AccountDirectory(uid)));

    /// <summary>
    /// After the account UID is modified, rename the data directory from the old UID to the new UID, and rewrite the UID recorded in the inventory file (verified when reading).
    /// Executed within a cross-process storage lock; do nothing if the old UID has no data, reject if the new UID already has data, and do not merge the two records.
    /// </summary>
    /// <remarks>
    /// The UID in the date snapshot is only recorded and is not verified when read, leaving it unchanged. If the file fails to be rewritten after the directory is moved, it will not be rolled back, and the exception will be prompted by the caller.
    /// </remarks>
    /// <param name="oldUid">UID</param> before modification
    /// <param name="newUid">Modified UID</param>
    /// <exception cref="InvalidOperationException">New UID Already has Komaharaya data</exception>
    public Task RenameUidAsync(string oldUid, string newUid) => Locked(() =>
    {
        var source = AccountDirectory(oldUid);
        var target = AccountDirectory(newUid);
        if (!Directory.Exists(source) || source == target) return false;
        if (Directory.Exists(target))
            throw new InvalidOperationException($"UID {newUid} already has a record of Kogaya, and the record of UID {oldUid} cannot be moved here.");
        // 1. Rename the entire directory within the same data root, and move event archives and snapshots accordingly
        Directory.Move(source, target);
        // 2. The main inventory file and its backup record the corresponding UID, which is rewritten to the new UID. The backup can also pass the verification when restoring.
        foreach (var name in new[] { "inventory.json", "inventory.json.bak" })
            RewriteDocumentUid(Path.Combine(target, name), newUid);
        return true;
    }, initialize: false);

    /// <summary>
    /// Only the UID field of the inventory file is rewritten, and other contents are retained as the original text (the time text is not parsed); it will not be changed if the file does not exist or cannot be parsed.
    /// Corrupted master files are still restored from backup on read according to existing rules.
    /// </summary>
    /// <param name="path">Inventory file path</param>
    /// <param name="uid">New UID</param>
    private static void RewriteDocumentUid(string path, string uid)
    {
        if (!File.Exists(path)) return;
        JObject document;
        try
        {
            using var reader = new JsonTextReader(new StringReader(File.ReadAllText(path))) { DateParseHandling = DateParseHandling.None };
            document = JObject.Load(reader);
        }
        catch (JsonException) { return; }
        document[nameof(InventoryDocument.Uid)] = uid;
        // After the temporary file is written, it is replaced as a whole without leaving a backup: the backup file itself is also rewritten here.
        var temporary = path + ".tmp";
        try
        {
            File.WriteAllText(temporary, document.ToString(Formatting.Indented), new UTF8Encoding(false));
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    /// <summary>You can also read shared display and save preferences without an account. </summary>
    public Task<AccountRecordsSettings> GetSettingsAsync() => Locked(() => Settings());

    /// <summary>Compatible with existing callers: perform maintenance first, then read the account; the new display code explicitly selects reading or maintenance. </summary>
    public async Task<InventoryWorkspace> LoadAsync(string uid, bool includeHistory = true)
    {
        await MaintainAsync(uid);
        return await ReadAsync(uid, includeHistory);
    }

    /// <summary>Maintain date snapshot, old source migration and time reminder; explicitly called when page entry, active refresh and minute check. </summary>
    public Task MaintainAsync(string uid) => Locked(() =>
    {
        Sources();
        var data = Load(uid, includeHistory: false);
        var settings = Settings();
        Snapshot(data, settings);
        if (RefreshThresholdWarnings(data)) PersistInventory(data);
        return true;
    });

    /// <summary>Only reads the snapshot required for display, does not initialize files, migrate sources, create reminders or date snapshots. </summary>
    public Task<InventoryWorkspace> ReadAsync(string uid, bool includeHistory = true) => Locked(() =>
    {
        var sources = Sources(migrate: false);
        var data = Load(uid, includeHistory, restoreBackup: false);
        if (!includeHistory) data.Events.RemoveAll(item => item.Archived);
        var workspace = new InventoryWorkspace
        {
            Inventory = data, Settings = Settings(restoreBackup: false), Definitions = Definitions(restoreBackup: false), WarningRuleError = _thresholdRuleError,
            Sources = sources.ToDictionary(pair => pair.Key,
                pair => new AccountRecordSource { Reference = pair.Value.Reference, DisplayName = pair.Value.DisplayName }, StringComparer.Ordinal)
        };
        workspace.UpdatedAt = File.GetLastWriteTimeUtc(Path.Combine(AccountDirectory(uid), "inventory.json"));
        return workspace;
    }, initialize: false);

    /// <summary>Batch partial reporting; failed items retain the original inventory, and successful items are saved together. </summary>
    /// <remarks>
    /// The source is provided explicitly by the caller, and the call stack is not automatically traced. The built-in automatic judgment or correction method should pass in its own method identifier and human-readable name;
    /// The script retains the actual directory identification, and the file import retains the original source, and cannot be uniformly marked as manually edited.
    /// </remarks>
    public Task<InventoryReportResult> ReportAsync(string uid, AccountRecordSource source, IEnumerable<InventoryReport> reports, bool preserveSourceName = false)
    {
        // Copy the caller's data to avoid external modification of the reported collection while waiting for the lock.
        var batch = reports.Select(report => new InventoryReport { Name = report.Name, Category = report.Category, Quantity = report.Quantity, RecordedAt = report.RecordedAt,
            Expirations = report.Expirations?.Select(item => item == null ? null! : new InventoryExpiration { Quantity = item.Quantity, ExpiresAt = item.ExpiresAt }).ToList() }).ToArray();
        var origin = ValidateSource(source);
        // Empty names do not identify the item and reject the entire batch before writing any inventory or events.
        if (batch.Any(report => string.IsNullOrWhiteSpace(report.Name)))
            throw new ArgumentException("The item name cannot be empty or contain only blank characters. This batch of reports has not been saved.");
        return Locked(() =>
        {
            if (origin.Reference.Length == 0 || origin.Reference.Length > 1024) throw new ArgumentException("The source ID is empty or exceeds 1024 characters, and the report cannot be received.");
            var sources = Sources();
            var data = Load(uid);
            var settings = Settings();
            var definitions = Definitions();
            Snapshot(data, settings);
            if (!preserveSourceName || !sources.ContainsKey(origin.Reference))
            {
                sources[origin.Reference] = origin;
            }
            var attemptId = batch.All(item => item.RecordedAt != null)
                ? Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(uid + "\n" + origin.Reference + "\n" + JsonConvert.SerializeObject(batch))))
                : Guid.NewGuid().ToString("N");
            var now = DateTimeOffset.UtcNow;
            var result = new InventoryReportResult();
            foreach (var group in batch.GroupBy(report => report.Name?.Trim() ?? "", StringComparer.Ordinal))
            {
                var report = group.First();
                report.Name = group.Key;
                // Classification reminders are independent of quantity verification; duplicate quantity reports still need to be checked for classification and the local dictionary will not be rewritten.
                if (definitions.TryGetValue(group.Key, out var localCategory) && !string.IsNullOrEmpty(localCategory))
                    CheckReportedCategories(data, group.Key, origin.Reference, group.Select(item => item.Category), localCategory, now, result);
                data.Items.TryGetValue(group.Key, out var records);
                var current = records?.FirstOrDefault();
                var candidate = Parse(report, origin.Reference, now, out var reason);
                if (group.Skip(1).Any(other => other.Quantity != report.Quantity || other.RecordedAt != report.RecordedAt || !SameExpirations(other.Expirations, report.Expirations)))
                    reason = "In this report, there are multiple records for the same item with inconsistent quantity, recording time or expiration information. Please merge the sources into one correct record and re-submit it, or check the game and manually fill in the current actual inventory total.";
                // Received information records from the same source, same time, same quantity and same expiry will not participate in this round of conflict or incremental verification.
                // Keep parsing and batch conflict checking first to avoid mistakenly discarding different quantities as duplicates.
                if (reason == null && candidate != null && records?.Any(record =>
                    record.Source == candidate.Source && record.RecordedAt == candidate.RecordedAt && record.Quantity == candidate.Quantity && SameExpirations(record.Expirations, candidate.Expirations)) == true)
                {
                    result.DuplicateCount++;
                    continue;
                }
                if (!definitions.ContainsKey(group.Key)) reason = "The name of the item is not included and is not adopted in this record. Please change it to a standard name, or confirm adding it to the supplementary dictionary, and then fill in the current actual inventory total in the game.";
                var conflict = reason == null && current != null && candidate != null &&
                    (candidate.RecordedAt < current.RecordedAt || candidate.RecordedAt == current.RecordedAt && (candidate.Quantity != current.Quantity || !SameExpirations(candidate.Expirations, current.Expirations)));
                if (conflict) reason = "This report is earlier than the current inventory record, or the quantity and expiration information at the same time are inconsistent, and the current inventory is not covered. You can discard this abnormality report; you can also check the game and manually fill in the current actual inventory total; after saving, the abnormality of the item will be archived.";
                var verificationError = VerificationError(data, report.Name, candidate);
                if (verificationError != null) { reason = verificationError; conflict = false; }
                if (reason != null)
                {
                    var fingerprint = report.RecordedAt == null ? "" : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
                        JsonConvert.SerializeObject(new { Source = origin.Reference, report.Name, report.Quantity,
                            RecordedAt = NormalizeReportTime(report.RecordedAt) }) +
                        (report.Expirations == null ? "" : JsonConvert.SerializeObject(report.Expirations)))));
                    if (fingerprint.Length > 0 && HasReceipt(data, group.Key, "Report:" + fingerprint))
                    {
                        result.DuplicateCount++;
                        continue;
                    }
                    var repeated = fingerprint.Length == 0 ? null : data.Events.FirstOrDefault(item => !item.ItemDeleted && item.ReportFingerprint == fingerprint);
                    if (repeated != null)
                    {
                        if (repeated.RepeatCount < long.MaxValue) repeated.RepeatCount++;
                        repeated.LastReceivedAt = now;
                        repeated.ArchiveDirty = true;
                        result.DuplicateCount++;
                        if (!repeated.Archived && repeated.State == "Error") result.DuplicateErrorCount++;
                        continue;
                    }
                    if (data.Errors.Count >= 5000 && !data.Errors.ContainsKey(group.Key))
                        throw new InvalidDataException("The number of pending inventory exceptions has reached 5,000, and no new exceptions can be added at the moment. Please abandon the exception report or manually confirm the current inventory before trying again.");
                    data.Errors[group.Key] = new InventoryError
                    {
                        Code = conflict ? "RecordConflict" : !definitions.ContainsKey(group.Key) ? "UnknownName" : "Validation",
                        Message = reason, Source = origin.Reference, Incoming = report, Current = current,
                        CanAccept = false, OccurredAt = now
                    };
                    result.Rejected[group.Key] = reason;
                    var failure = AddEvent(data, group.Key, origin.Reference, "Report", "Error", report.Quantity,
                        candidate?.RecordedAt ?? now, reason, current?.Quantity);
                    failure.ErrorId = data.Errors[group.Key].Id;
                    failure.History.Add($"Id={data.Errors[group.Key].Id}；AttemptId={attemptId}；RecordedAt={report.RecordedAt}");
                    failure.AttemptId = attemptId;
                    failure.ReportFingerprint = fingerprint;
                    failure.LastReceivedAt = now;
                    failure.History.Add("Current=" + JsonConvert.SerializeObject(current) + "；Incoming=" + JsonConvert.SerializeObject(report));
                    continue;
                }
                candidate!.AttemptId = origin.Reference == LocalQuantitySource ? "" : attemptId;
                VerifyPending(data, group.Key, candidate);
                Accept(data, group.Key, candidate!, settings.RecentLimit);
                ConfirmPreviousErrors(data, group.Key, candidate);
                var accepted = AddEvent(data, group.Key, origin.Reference, "Report", "Completed", candidate.Quantity,
                    candidate.RecordedAt, "Inventory report received.", current?.Quantity);
                accepted.AttemptId = attemptId;
                accepted.Expirations = candidate.Expirations;
                accepted.Archived = true;
                accepted.EndedAt = now;
                accepted.History.Add("Incoming=" + JsonConvert.SerializeObject(report));
                result.Accepted.Add(group.Key);
                // The original error has been turned into a historical orange light, the user confirmation entrance is retained, and the old error will not be judged as correct.
            }
            Save(data); SaveSources();
            return result;
        });
    }

    /// <summary>The collector proactively reports identification failure, does not create zero inventory, and does not refresh the effective record time. </summary>
    public Task ReportFailureAsync(string uid, AccountRecordSource source, string name, string message) => Locked(() =>
    {
        source = ValidateSource(source);
        if (string.IsNullOrWhiteSpace(source.Reference) || source.Reference.Length > 1024 || string.IsNullOrWhiteSpace(name) || name.Length > 128 || message.Length > 4096)
            throw new ArgumentException("Collection failure cannot be recorded: the source identifier must be 1 to 1024 characters, the item name must be 1 to 128 characters, and the failure description cannot exceed 4096 characters.");
        name = name.Trim();
        var sources = Sources();
        var data = Load(uid);
        if (data.Errors.Count >= 5000 && !data.Errors.ContainsKey(name)) throw new InvalidDataException("The number of pending inventory exceptions has reached 5,000, and new collection failures cannot be recorded yet. Please handle the existing exception first and try again.");
        if (!sources.ContainsKey(source.Reference)) sources[source.Reference] = new AccountRecordSource { Reference = source.Reference, DisplayName = source.DisplayName };
        var attemptId = Guid.NewGuid().ToString("N");
        Write(Path.Combine(_root, "sources.json"), sources);
        _sourceStamp = File.GetLastWriteTimeUtc(Path.Combine(_root, "sources.json"));
        data.Items.TryGetValue(name, out var records);
        Snapshot(data, Settings());
        var failure = new InventoryError
        {
            Code = "ReadFailed", Source = source.Reference, Current = records?.FirstOrDefault(),
            Incoming = new InventoryReport { Name = name },
            Message = $"Collection failed:{message}。{(records?.Count > 0 ? "It has been confirmed that inventory remains unchanged." : "There is currently no confirmed inventory and failure results are not recorded as zero.")}" +
                "Please collect it again, or check the game and manually fill in the current actual inventory total; after manual confirmation, the item will be archived as abnormal."
        };
        // Unprocessed collection failures with the same source and description are merged to retain error correlations to avoid repeated failures from depleting the active event quota.
        var repeated = data.Events.FirstOrDefault(item => item.Name == name && item.Source == source.Reference &&
            item.Kind == "Report" && item.State == "Error" && !item.Archived && !item.ItemDeleted &&
            item.Message == failure.Message);
        if (repeated != null)
        {
            if (repeated.RepeatCount < long.MaxValue) repeated.RepeatCount++;
            repeated.LastReceivedAt = DateTimeOffset.UtcNow;
            failure.Id = repeated.ErrorId.Length > 0 ? repeated.ErrorId : failure.Id;
            repeated.ErrorId = failure.Id;
            data.Errors[name] = failure;
            Save(data);
            return true;
        }
        data.Errors[name] = failure;
        var failureEvent = AddEvent(data, name, source.Reference, "Report", "Error", 0, DateTimeOffset.UtcNow, failure.Message, records?.FirstOrDefault()?.Quantity);
        failureEvent.LastReceivedAt = DateTimeOffset.UtcNow;
        failureEvent.ErrorId = data.Errors[name].Id;
        failureEvent.History.Add($"Id={data.Errors[name].Id}；AttemptId={attemptId}");
        failureEvent.AttemptId = attemptId;
        failureEvent.History.Add("Message=" + message);
        failureEvent.History.Add("Current=" + JsonConvert.SerializeObject(records?.FirstOrDefault()));
        Save(data);
        return true;
    });

    /// <summary>Strictly interpret the required actual recording time and do not replace missing time with receiving time. </summary>
    private static InventoryRecord? Parse(InventoryReport report, string source, DateTimeOffset now, out string? error)
    {
        error = null;
        var time = now;
        if (report.Quantity < 0) error = "The reported inventory quantity is a negative number and is not adopted for this record. Please collect it again, or check the game and manually fill in the current actual inventory total (not the increased or decreased quantity).";
        else if (string.IsNullOrWhiteSpace(report.RecordedAt))
            error = "This report lacks recording time and the inventory has not been updated. Please collect and report again, or manually fill in the current actual inventory total after checking the game.";
        else if (
                 (!Regex.IsMatch(report.RecordedAt.Trim(), @"(?:[zZ]|[+-]\d{2}:?\d{2})$") ||
                  !DateTimeOffset.TryParse(report.RecordedAt, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out time)))
            error = "The reported recording time cannot be parsed or the time zone is not indicated. Please correct the time in the source or import file and resubmit it; you can also check the game and manually fill in the current actual inventory total.";
        else if (time > now.AddMinutes(5)) error = "The reported recording time is more than five minutes later than the local time. Please check the source and local clock before submitting again, or check the game and manually fill in the current actual inventory total.";
        if (error == null) error = ValidateExpirations(report.Expirations, report.Quantity);
        return error == null ? new InventoryRecord { Quantity = report.Quantity, RecordedAt = time.ToUniversalTime(), Source = source,
            Expirations = report.Expirations?.Select(item => new InventoryExpiration { Quantity = item.Quantity, ExpiresAt = item.Time.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture) }).OrderBy(item => item.Time).ThenBy(item => item.Quantity).ToList() } : null;
    }

    /// <summary>The batch quantity does not exceed the total inventory, and the time must have an explicit time zone; expired records are allowed for traceability. </summary>
    internal static string? ValidateExpirations(List<InventoryExpiration>? entries, long quantity)
    {
        if (entries == null) return null;
        if (entries.Count > 100) return "The number of expired batches reported at a time exceeds 100. Please merge the batches with the same expiration date to ensure that the number does not exceed 100 and then resubmit.";
        decimal total = 0;
        foreach (var entry in entries)
        {
            if (entry == null || entry.Quantity <= 0 || string.IsNullOrWhiteSpace(entry.ExpiresAt) ||
                !Regex.IsMatch(entry.ExpiresAt.Trim(), @"(?:[zZ]|[+-]\d{2}:?\d{2})$") ||
                !DateTimeOffset.TryParse(entry.ExpiresAt, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out _))
                return "The expiration batch lacks valid data: the quantity of each batch must be greater than 0, and the expiration time must be parsable and the time zone must be indicated. Please correct the batch information and resubmit it.";
            total += entry.Quantity;
        }
        return total > quantity ? "The total quantity of expired batches is greater than the total inventory reported this time. Please check the total number and quantity of each batch before submitting again." : null;
    }

    /// <summary>Compare batch expiration content, ignoring batch arrangement and equivalent time zone writing. </summary>
    private static bool SameExpirations(List<InventoryExpiration>? left, List<InventoryExpiration>? right) =>
        JsonConvert.SerializeObject(left?.Select(item => item == null ? "null" : $"{item.Quantity}:{NormalizeReportTime(item.ExpiresAt)}").OrderBy(value => value, StringComparer.Ordinal)) ==
        JsonConvert.SerializeObject(right?.Select(item => item == null ? "null" : $"{item.Quantity}:{NormalizeReportTime(item.ExpiresAt)}").OrderBy(value => value, StringComparer.Ordinal));

    /// <summary>The same source is replaced and moved to the front of the team; the amount obtained is not inferred based on the change in quantity. </summary>
    private static void Accept(InventoryDocument data, string name, InventoryRecord record, int limit)
    {
        if (!data.Items.TryGetValue(name, out var records)) data.Items[name] = records = [];
        records.RemoveAll(item => item.Source == record.Source);
        records.Insert(0, record);
        if (records.Count > limit) records.RemoveRange(limit, records.Count - limit);
    }

    /// <summary>Discard exceptions and retain evidence; accept requests and reject them. Inventory can only be updated through effective reporting or manual confirmation. </summary>
    public Task ResolveAsync(string uid, string name, string errorId, bool accept,
        IReadOnlyDictionary<string, string>? eventVersions = null)
    {
        // Invalid accept requests do not wait for storage locks or initialization, and still pass exceptions through the returned Task.
        if (accept) return Task.FromException(new InvalidOperationException("Exception records cannot be accepted directly. Please discard the exception report, or manually confirm the current actual inventory total."));
        var versions = eventVersions?.ToDictionary(pair => pair.Key, pair => pair.Value);
        return Locked(() =>
        {
            var data = Load(uid);
            if (!data.Errors.TryGetValue(name, out var error) || error.Id != errorId)
                throw new InvalidOperationException("This exception has been updated by another operation and the current operation is not executed. Please refresh and reselect the exception to be handled.");
            // Cards only handle the scope captured when presented; old calls without snapshots only handle associated inventory errors.
            var selected = versions != null ? GetUnchangedNoticeEvents(data, name, versions) :
                data.Events.Where(item => item.Name == name && item.ErrorId == errorId && !item.Archived).ToArray();
            if (!selected.Any(item => item.ErrorId == errorId) || selected.Any(item => item.State != "Error"))
                throw new InvalidOperationException("The exception in the prompt has changed, please refresh and select again.");
            var settings = Settings();
            Snapshot(data, settings);
            data.Errors.Remove(name);
            foreach (var item in selected) Transition(item, "Error", "The user abandons the exception report.", true);
            Save(data);
            return true;
        });
    }

    /// <summary>The user submits the current actual inventory, ends the previous items to be verified and archives the backlog errors; retains evidence of completed verification. </summary>
    /// <remarks>
    /// It is only used for manual editing of the interface. The source is fixed to AccountRecords.SetLocalQuantityAsync and displays "Komakariya-Manual Editing".
    /// This entry must not be reused for subsequent automatic calculations, inferences, and inventory corrections. The respective sources should be explicitly passed in through ReportAsync to avoid being mistakenly marked as manual verification.
    /// </remarks>
    /// <param name="originalName">The unknown name is explicitly corrected this time; it only ends existing matters and does not establish name mapping. </param>
    public Task SetLocalQuantityAsync(string uid, string name, long quantity, string? incorrectAttemptId = null, string? originalName = null,
        List<InventoryExpiration>? expirations = null)
    {
        // Batch objects that are still modifiable by the interface must not be referenced while waiting for a storage lock.
        var batches = expirations?.Select(item => item == null ? null! : new InventoryExpiration { Quantity = item.Quantity, ExpiresAt = item.ExpiresAt }).ToList();
        return Locked(() =>
        {
            if (quantity < 0 || !Definitions().ContainsKey(name)) throw new ArgumentException("Unable to submit for manual verification: the item name must have been included, and the current actual inventory total must be a non-negative integer.");
            var sources = Sources();
            var data = Load(uid);
            var expirationError = ValidateExpirations(batches, quantity);
            if (expirationError != null) throw new ArgumentException(expirationError);
            if (quantity > 0 && batches == null && (data.Items.GetValueOrDefault(name)?.FirstOrDefault()?.Expirations != null ||
                Pending(data, name).Any(item => item.Expirations != null)))
                throw new ArgumentException("This item already has expiration information, please check and submit the expiration batch at the same time; if there are no remaining known batches, please clearly submit an empty batch list.");
            // Already included names cannot be merged through manual revision; the original names must be re-confirmed during editing when they are included.
            var renamed = originalName != null && originalName != name;
            if (renamed && Definitions().ContainsKey(originalName!))
                throw new InvalidOperationException("The original item name has been included and cannot be merged with unknown names. The current operation has not been performed.");
            var settings = Settings();
            Snapshot(data, settings);
            if (incorrectAttemptId != null)
            {
                var feedbackName = renamed ? originalName! : name;
                data.Items.TryGetValue(feedbackName, out var previousRecords);
                var original = previousRecords?.FirstOrDefault(record => record.AttemptId == incorrectAttemptId);
                var originalEvent = data.Events.LastOrDefault(item => item.Name == feedbackName && item.AttemptId == incorrectAttemptId);
                var originalSource = original?.Source ?? originalEvent?.Source;
                if (originalSource == null) throw new InvalidOperationException("The original reported record to be marked as an error no longer exists or exceeds the retention range. Please refresh and try again; you can also cancel 'Mark last report with errors' and then submit the current actual inventory total.");
                var feedback = AddEvent(data, feedbackName, originalSource, "Report", "Error", quantity, DateTimeOffset.UtcNow, "The user marked the last report with an error.");
                feedback.History.Add("AttemptId=" + incorrectAttemptId);
                feedback.AttemptId = incorrectAttemptId;
                feedback.History.Add("Current=" + JsonConvert.SerializeObject(previousRecords?.FirstOrDefault()));
            }
            sources[LocalQuantitySource] = new AccountRecordSource { Reference = LocalQuantitySource, DisplayName = "Komagaya - human editor" };
            Write(Path.Combine(_root, "sources.json"), sources);
            _sourceStamp = File.GetLastWriteTimeUtc(Path.Combine(_root, "sources.json"));
            var manual = new InventoryRecord { Quantity = quantity, RecordedAt = DateTimeOffset.UtcNow, Source = LocalQuantitySource,
                Expirations = batches?.Select(item => new InventoryExpiration { Quantity = item.Quantity,
                    ExpiresAt = item.Time.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture) }).OrderBy(item => item.Time).ToList() };
            Accept(data, name, manual, settings.RecentLimit);
            // The manual total replaces the old calculation, and uncompleted verifications are not judged as success or failure; only events before this submission are ended within the same lock.
            foreach (var pending in data.Events.Where(item => (item.Name == name || renamed && item.Name == originalName) && !item.Archived &&
                         item.State == "Pending" && (item.Kind == "Delta" || item.Kind == "ExpirationCheck")))
            {
                Transition(pending, "Aborted", "The user has submitted the current actual inventory, and the original matters to be verified have been terminated.", true);
                pending.History.Add($"ManualConfirmation Name={name}; Source={manual.Source}; Quantity={manual.Quantity}; RecordedAt={manual.RecordedAt:O}");
            }
            data.Errors.Remove(name);
            ArchiveErrors(data, name, "The user has submitted the current actual inventory and historical exceptions have been archived; this does not mean that the original report is correct.");
            if (renamed)
            {
                // The original name and input remain unchanged; the same inventory save ends with all backlog errors under the original name.
                data.Errors.Remove(originalName!);
                // The correction target and manual confirmation value are retained independently and are not converted into files or appended to previously archived events.
                foreach (var error in data.Events.Where(item => item.Name == originalName && item.State == "Error" && !item.Archived))
                    error.History.Add(FormattableString.Invariant($"ManualCorrection OriginalName={originalName}; Name={name}; Source={manual.Source}; Quantity={manual.Quantity}; RecordedAt={manual.RecordedAt:O}"));
                ArchiveErrors(data, originalName!, $"The user has corrected the unknown name to '{name}' and confirmed the current inventory of {quantity}, and the historical exception has been archived.");
            }
            Save(data);
            return true;
        });
    }

    /// <summary>Save the name or missing category confirmed by the user separately, without overwriting the existing categories of the model. </summary>
    public Task DefineAsync(string name, string category) => Locked(() =>
    {
        name = name.Trim(); category = category.Trim();
        if (name.Length is 0 or > 128 || category.Length is 0 or > 128) throw new ArgumentException("Neither item name nor category can be empty, and each can't exceed 128 characters.");
        if (_catalog.Items.TryGetValue(name, out var builtIn) && builtIn.Length != 0)
            throw new InvalidOperationException("The item's classification is provided by the built-in dictionary and cannot be overridden here.");
        var path = Path.Combine(_root, "item-overrides.json");
        var overrides = Read<Dictionary<string, InventoryItemOverride>>(path);
        overrides[name] = new InventoryItemOverride { Category = category };
        Write(path, overrides);
        return true;
    });

    /// <summary>Save the shared configuration and apply provenance record, archive event, and snapshot retention caps to all legal UIDs. </summary>
    public Task ConfigureAsync(AccountRecordsSettings settings) => Locked(() =>
    {
        Configure(settings);
        return true;
    });

    /// <summary>Modify the latest preferences within the lock; the retention limit can only be modified through a dedicated entrance with confirmation basis. </summary>
    public Task<AccountRecordsSettings> UpdateSettingsAsync(Action<AccountRecordsSettings> update) => Locked(() =>
    {
        var settings = Settings();
        var limits = (settings.RecentLimit, settings.SnapshotLimit, settings.EventLimit);
        update(settings);
        if (limits != (settings.RecentLimit, settings.SnapshotLimit, settings.EventLimit))
            throw new InvalidOperationException("Modifying the retention limit requires reconfirming the current settings.");
        Configure(settings);
        return settings;
    });

    /// <summary>The retention upper limit mapping shared by interface confirmation and internal lock comparison. </summary>
    internal static int GetRetentionLimit(AccountRecordsSettings settings, string kind) => kind switch
    {
        "recent" => settings.RecentLimit, "snapshots" => settings.SnapshotLimit, "events" => settings.EventLimit,
        _ => throw new ArgumentException("Unknown retention setting.", nameof(kind))
    };

    /// <summary>Reject writing if the upper limit changes during the confirmation period; comparison, saving and cropping are performed within the same lock. </summary>
    public Task<AccountRecordsSettings> SetRetentionAsync(string kind, int count, int expectedLimit) => Locked(() =>
    {
        var settings = Settings();
        if (GetRetentionLimit(settings, kind) != expectedLimit)
            throw new InvalidOperationException("The retention upper limit has been modified by other operations, and the history is not saved or cleared this time. Please reopen settings to confirm.");
        if (count < (kind == "events" ? 1000 : 1) || count > (kind == "events" ? 50000 : kind == "snapshots" ? 30 : 10))
            throw new ArgumentOutOfRangeException(nameof(count), "The reserved quantity exceeds the allowed range.");
        if (kind == "events") settings.EventLimit = count;
        else if (kind == "snapshots") settings.SnapshotLimit = count;
        else settings.RecentLimit = count;
        Configure(settings);
        return settings;
    });

    /// <summary>Only called by the entry holding the storage lock, unified configuration saving and necessary history trimming. </summary>
    private void Configure(AccountRecordsSettings settings)
    {
        var previous = Settings();
        settings.RecentLimit = Math.Clamp(settings.RecentLimit, 1, 10);
        settings.SnapshotLimit = Math.Clamp(settings.SnapshotLimit, 1, 30);
        settings.EventLimit = Math.Clamp(settings.EventLimit, 1000, 50000);
        Write(Path.Combine(_root, "settings.json"), settings);
        // Display preferences only save settings; only lowering the retention limit requires maintaining the history of each account.
        if (previous.RecentLimit <= settings.RecentLimit && previous.SnapshotLimit <= settings.SnapshotLimit &&
            previous.EventLimit <= settings.EventLimit) return;
        if (Directory.Exists(_root))
            foreach (var directory in Directory.EnumerateDirectories(_root).Where(path => IsValidUid(Path.GetFileName(path))))
            {
                var data = Load(Path.GetFileName(directory));
                foreach (var records in data.Items.Values)
                    if (records.Count > settings.RecentLimit) records.RemoveRange(settings.RecentLimit, records.Count - settings.RecentLimit);
                PersistInventory(data);
                PruneSnapshots(directory, settings.SnapshotLimit);
            }
    }

    /// <summary> Set the top mark of the current account item without modifying the quantity, source or recording time. </summary>
    public Task SetPriorAsync(string uid, string name, bool prior) => Locked(() =>
    {
        var data = Load(uid);
        if (!data.Items.ContainsKey(name) && !data.Errors.ContainsKey(name) &&
            !data.Events.Any(item => item.Name == name && !item.Archived))
            throw new InvalidOperationException("The item record has been deleted or no longer exists, and the current operation is not performed.");
        if (prior) data.Prior.Add(name); else data.Prior.Remove(name);
        PersistInventory(data);
        return true;
    });

    /// <summary>Delete items and their exceptions, copies in date snapshots. </summary>
    public Task DeleteItemAsync(string uid, string name) => Locked(() =>
    {
        var data = Load(uid);
        data.Items.Remove(name); data.Errors.Remove(name);
        data.Prior.Remove(name);
        foreach (var id in data.ThresholdStates.Where(pair => pair.Value.Name == name).Select(pair => pair.Key).ToArray())
            data.ThresholdStates.Remove(id);
        if (data.EventReceipts.TryGetValue(name, out var receipts)) receipts.RemoveWhere(value => !value.StartsWith("Id:", StringComparison.Ordinal));
        foreach (var item in data.Events.Where(item => item.Name == name && !item.ItemDeleted))
        {
            item.ItemDeleted = true;
            Transition(item, item.State, "User deletes item record.", true);
        }
        var directory = Path.Combine(AccountDirectory(uid), "snapshots");
        if (Directory.Exists(directory))
            foreach (var path in Directory.EnumerateFiles(directory, "*.json"))
            {
                var snapshot = Read<InventoryDocument>(path);
                snapshot.Items.Remove(name); snapshot.Errors.Remove(name); Write(path, snapshot);
                File.Delete(path + ".bak");
            }
        Save(data);
        File.Delete(Path.Combine(AccountDirectory(uid), "inventory.json.bak"));
        return true;
    });

    /// <summary>Clear the account inventory or all data; remove the account directory when deleting the UID. </summary>
    public Task ClearAsync(string uid, bool allData, bool deleteUid) => Locked(() =>
    {
        var directory = AccountDirectory(uid);
        if (Directory.Exists(directory))
        {
            if (allData || deleteUid) Directory.Delete(directory, true);
            else
            {
                foreach (var file in new[] { "inventory.json", "inventory.json.bak" }) File.Delete(Path.Combine(directory, file));
                var eventsDirectory = Path.Combine(directory, "events");
                if (Directory.Exists(eventsDirectory)) Directory.Delete(eventsDirectory, true);
                var snapshots = Path.Combine(directory, "snapshots");
                if (Directory.Exists(snapshots)) Directory.Delete(snapshots, true);
            }
        }
        if (!deleteUid) Write(Path.Combine(directory, "inventory.json"), new InventoryDocument { Uid = uid });
        return true;
    });

    /// <summary>Read and verify the file; retain the original text when the editable dictionary is wrong, and try to backup and restore other files when the syntax is damaged. </summary>
    private static T Read<T>(string path, bool restoreBackup = true) where T : new()
    {
        if (!File.Exists(path)) return new T();
        try
        {
            var text = NormalizeUserDictionary(path, File.ReadAllText(path));
            ValidateDictionaryFile(path, text);
            return JsonConvert.DeserializeObject<T>(text) ?? throw new JsonSerializationException("File contains no readable data objects.");
        }
        catch (JsonException)
        {
            if (Path.GetFileName(path) is "sources.json" or "item-overrides.json")
                throw new InvalidDataException($"Dictionary JSON cannot be parsed, backup not restored automatically: {path}");
            if (!File.Exists(path + ".bak")) throw new InvalidDataException($"The log file cannot be parsed and there is no .bak backup for automatic recovery: {path}");
            var backupText = NormalizeUserDictionary(path, File.ReadAllText(path + ".bak"));
            ValidateDictionaryFile(path, backupText);
            var backup = JsonConvert.DeserializeObject<T>(backupText) ?? throw new InvalidDataException($"Official records and backups cannot be read: {path}");
            if (restoreBackup)
            {
                File.Copy(path, path + ".corrupt", true);
                File.Copy(path + ".bak", path, true);
            }
            return backup;
        }
    }

    /// <summary>Atomic replacement of temporary files in the same directory after completion, keeping a backup for failure recovery. </summary>
    private static void Write<T>(string path, T data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonConvert.SerializeObject(data, Formatting.Indented), new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(temporary, path, path + ".bak");
            else File.Move(temporary, path);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    /// <summary>Read account content, unknown structures are not covered silently. </summary>
    private InventoryDocument Load(string uid, bool includeHistory = true, bool restoreBackup = true)
    {
        var data = Read<InventoryDocument>(Path.Combine(AccountDirectory(uid), "inventory.json"), restoreBackup);
        if (data.SchemaVersion != 1 || data.Items == null || data.Errors == null || data.Uid == null || data.Uid.Length > 0 && data.Uid != uid ||
            data.Items.Values.Any(records => records == null || records.Any(record => record == null || record.Quantity < 0 || string.IsNullOrEmpty(record.Source))) ||
            data.Errors.Values.Any(error => error == null || error.Incoming == null))
            throw new InvalidDataException("The version, UID or record structure of the inventory file does not meet the requirements: schemaVersion must be 1, UID must be consistent with the selected account, and fields such as quantity and source must be valid.");
        data.Uid = uid;
        if (data.Prior == null || data.Prior.Any(string.IsNullOrWhiteSpace))
            throw new InvalidDataException("The inventory file's Prior list is null or contains empty item names and cannot be loaded.");
        if (data.ThresholdStates == null || data.ThresholdStates.Values.Any(state => state == null || state.Name == null || state.Signature == null || state.EventId == null))
            throw new InvalidDataException("The ThresholdStates alert state of the inventory file is missing required fields such as item name, rule signature, or event ID and cannot be loaded.");
        if (data.Items.Values.SelectMany(records => records).Any(record => ValidateExpirations(record.Expirations, record.Quantity) != null))
            throw new InvalidDataException("The expiration batch in the inventory file does not meet the quantity or time requirements and cannot be loaded.");
        if (data.Events == null || data.Events.Any(item => item == null || item.History == null)) throw new InvalidDataException("The inventory file's Events list, events, or History fields are empty and cannot be loaded.");
        if (data.EventReceipts == null || data.EventReceipts.Values.Any(value => value == null)) throw new InvalidDataException("The EventReceipts deduplication information of the inventory file is empty or contains empty entries and cannot be loaded.");
        if (data.PendingArchiveCleanupDates == null || data.PendingArchiveCleanupDates.Any(date =>
            !DateTime.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)))
            throw new InvalidDataException("The inventory file's pending cleanup archive date is invalid.");
        if (includeHistory) LoadEventArchive(data, restoreBackup);
        foreach (var item in data.Events)
        {
            var previous = (item.State, item.ErrorId);
            item.State = InventoryEvent.NormalizeState(item.State, item.Kind);
            InventoryEventCompatibility.RestoreErrorId(item);
            if (previous != (item.State, item.ErrorId)) item.ArchiveDirty = true;
        }
        // The source error reminder has been removed. Old event archives retain evidence and are no longer involved in item status display.
        foreach (var warning in data.Events.Where(item => item.Kind == "SourceWarning" && !item.Archived))
            Transition(warning, "Completed", "The source error reminder feature has been removed.", true);
        foreach (var pair in data.Errors)
            if (!data.Events.Any(item => item.ErrorId == pair.Value.Id))
            {
                var legacy = AddEvent(data, pair.Key, pair.Value.Source, "Report", "Error", pair.Value.Incoming.Quantity, pair.Value.OccurredAt,
                    pair.Value.Message, pair.Value.Current?.Quantity);
                legacy.Id = pair.Value.OccurredAt.UtcDateTime.ToString("yyyyMMdd-HHmmssfffffff", CultureInfo.InvariantCulture) + "-" + pair.Value.Id;
                legacy.ErrorId = pair.Value.Id;
                legacy.History.Add("Id=" + pair.Value.Id);
            }
        foreach (var name in data.Items.Keys.ToArray())
        {
            foreach (var record in data.Items[name]) record.Source = NormalizeSource(record.Source);
            data.Items[name] = data.Items[name].GroupBy(record => record.Source, StringComparer.Ordinal).Select(group => group.First()).ToList();
        }
        foreach (var error in data.Errors.Values)
        {
            error.Source = NormalizeSource(error.Source);
            if (error.Current != null) error.Current.Source = NormalizeSource(error.Current.Source);
        }
        return data;
    }

    /// <summary>Save local change time. </summary>
    private void Save(InventoryDocument data)
    {
        RefreshThresholdWarnings(data);
        data.ModifiedAt = DateTimeOffset.UtcNow;
        PersistInventory(data);
    }

    /// <summary>Read sharing settings and prevent manually modified files from exceeding the capacity limit. </summary>
    private AccountRecordsSettings Settings(bool restoreBackup = true)
    {
        var settings = Read<AccountRecordsSettings>(Path.Combine(_root, "settings.json"), restoreBackup);
        settings.RecentLimit = Math.Clamp(settings.RecentLimit, 1, 10);
        settings.SnapshotLimit = Math.Clamp(settings.SnapshotLimit, 1, 30);
        settings.EventLimit = Math.Clamp(settings.EventLimit, 1000, 50000);
        return settings;
    }

    /// <summary>Reuse the source dictionary when the file remains unchanged, and re-read it after updating across instances. </summary>
    private Dictionary<string, AccountRecordSource> Sources(bool migrate = true)
    {
        var path = Path.Combine(_root, "sources.json");
        var stamp = File.GetLastWriteTimeUtc(path);
        if (stamp != _sourceStamp)
        {
            _sources = Read<Dictionary<string, AccountRecordSource>>(path, restoreBackup: migrate);
            _sourceStamp = File.GetLastWriteTimeUtc(path);
        }
        if (migrate)
        {
            MigrateSourceAttempts(_sources);
            _sourceStamp = File.GetLastWriteTimeUtc(path);
        }
        _sources.Remove("Local/AccountRecords");
        _sources.Remove("AccountRecords.LocalEdit");
        _sources[LocalQuantitySource] = new AccountRecordSource { Reference = LocalQuantitySource, DisplayName = "Komagaya - human editor" };
        return _sources;
    }

    /// <summary>The original dictionary takes precedence, and user additions only fill in name or category gaps. </summary>
    private Dictionary<string, string> Definitions(bool restoreBackup = true)
    {
        var definitions = _catalog.Items.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        // User-supplied dictionaries take precedence over built-in categories; after deleting supplementary entries, they naturally fall back to the model dictionary.
        var path = Path.Combine(_root, "item-overrides.json");
        var overrides = File.Exists(path) ? Read<Dictionary<string, InventoryItemOverride>>(path, restoreBackup) : CreatePresetCategories();
        foreach (var pair in overrides)
            definitions[pair.Key] = pair.Value.Category;
        return definitions;
    }

    /// <summary>Four o'clock in the morning Beijing time corresponds to 20 o'clock UTC the day before. The fixed offset is not affected by the local daylight saving time. </summary>
    public static DateOnly RecordDay(DateTimeOffset time) => DateOnly.FromDateTime(time.UtcDateTime.AddHours(4));

    /// <summary>Save the last inventory of the old period before the first read or write across days, with only one copy per date. </summary>
    private void Snapshot(InventoryDocument data, AccountRecordsSettings settings)
    {
        if (!settings.SnapshotsEnabled || data.ModifiedAt == null || data.Items.Count == 0) return;
        var day = RecordDay(data.ModifiedAt.Value);
        if (day >= RecordDay(DateTimeOffset.UtcNow)) return;
        var directory = AccountDirectory(data.Uid);
        var path = Path.Combine(directory, "snapshots", day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".json");
        if (!File.Exists(path)) Write(path, new InventoryDocument
        {
            Uid = data.Uid, ModifiedAt = data.ModifiedAt,
            Items = data.Items.Where(pair => pair.Value.Count > 0).ToDictionary(pair => pair.Key, pair => new List<InventoryRecord> { pair.Value[0] }, StringComparer.Ordinal)
        });
        PruneSnapshots(directory, settings.SnapshotLimit);
    }

    /// <summary> Count according to the date of recording, and do not delete the last valid snapshot according to the number of days from today. </summary>
    private static void PruneSnapshots(string accountDirectory, int limit)
    {
        var directory = Path.Combine(accountDirectory, "snapshots");
        if (!Directory.Exists(directory)) return;
        foreach (var path in Directory.EnumerateFiles(directory, "*.json").OrderByDescending(Path.GetFileName, StringComparer.Ordinal).Skip(limit))
        {
            File.Delete(path); File.Delete(path + ".bak");
        }
    }
}
