using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using BetterGenshinImpact.Service.AccountRecords.Model;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Service.AccountRecords;

/// <summary>Single account inventory exchange; export current inventory, import confirmed development and test increments, and do not exchange errors and snapshots. </summary>
public sealed partial class InventoryStore
{
    /// <summary>Read a limited-size swap file; retain the original time string and report time errors to inventory verification. </summary>
    public static async Task<JObject> ReadExchangeAsync(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > 8 * 1024 * 1024) throw new InvalidDataException("Import file exceeds 8 MiB and is not loading.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        using var json = new JsonTextReader(new StringReader(await reader.ReadToEndAsync())) { DateParseHandling = DateParseHandling.None, MaxDepth = 16 };
        var package = JObject.Load(json, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
        if (json.Read()) throw new InvalidDataException("The import file contains multiple root objects or extra content at the end and is not loaded.");
        ValidateExchange(package);
        return package;
    }

    /// <summary>Check the structure completely before importing, and prohibit missing fields from being treated as zero quantity or current time. </summary>
    private static void ValidateExchange(JObject package)
    {
        if ((string?)package["format"] != "BetterGI.AccountRecords" || package["version"]?.Type != JTokenType.Integer || (int)package["version"]! != 1)
            throw new InvalidDataException("The file format or version is not supported. Only Komagaya inventory JSON (format=BetterGI.AccountRecords, version=1) is supported.");
        if (package["accounts"] is not JObject accounts || accounts.Count != 1 ||
            package["sources"] is not JObject sources || package["itemDefinitions"] is not JObject definitions)
            throw new InvalidDataException("The import file must contain only one account and provide sources (source dictionary) and itemDefinitions (supplementary dictionary) objects; empty objects can be used when the dictionary has no content.");
        var account = accounts.Properties().Single();
        // Check all sources first to avoid importing partial inventory only to later discover that subsequent sources cannot be saved.
        foreach (var entry in sources.Properties())
        {
            if (entry.Value is not JObject descriptor || entry.Name != entry.Name.Trim() ||
                (string?)descriptor["reference"] != entry.Name || descriptor["displayName"]?.Type != JTokenType.String)
                throw new InvalidDataException($"The source '{entry.Name}' has an incorrect structure: the entry must be an object, the reference must be consistent with the source key and have no leading or trailing blanks, and the displayName must be text.");
            _ = ValidateSource(new AccountRecordSource { Reference = entry.Name, DisplayName = (string)descriptor["displayName"]! });
        }
        if (!IsValidUid(account.Name))
            throw new InvalidDataException($"The imported UID '{account.Name}' is invalid and must be a non-zero first 9-10 digit number.");
        if (account.Value is not JObject body || body["inventory"] is not JObject inventory)
            throw new InvalidDataException($"UID {account.Name} Missing valid inventory object. Account content and inventory must be JSON objects.");
        if (inventory.Count > 5000)
            throw new InvalidDataException($"UID {account.Name} contains {inventory.Count} inventory items, exceeding the 5000 item limit.");
        foreach (var item in inventory.Properties())
        {
            if (string.IsNullOrWhiteSpace(item.Name) || item.Name != item.Name.Trim() || item.Name.Length > 128 ||
                item.Value is not JArray records || records.Count != 1 || records[0] is not JObject record ||
                record["quantity"]?.Type != JTokenType.Integer || record["recordedAt"]?.Type != JTokenType.String ||
                string.IsNullOrWhiteSpace((string?)record["recordedAt"]) || record["source"]?.Type != JTokenType.String)
                throw new InvalidDataException($"{item.Name}: The item name must be 1 to 128 characters with no leading or trailing blanks; the record array must have exactly one item, including the integer quantity, the non-empty time text recordedAt and the source text source.");
            _ = record["quantity"]!.Value<long>();
            if (record["expirations"] is { Type: not JTokenType.Null } expirations)
            {
                if (expirations is not JArray batches || batches.Count > 100 || batches.Any(batch => batch is not JObject ||
                    batch["quantity"]?.Type != JTokenType.Integer || batch["expiresAt"]?.Type != JTokenType.String))
                    throw new InvalidDataException($"{item.Name}: Expiration batch expirations must be an array and no more than 100 batches. Each batch must have an integer quantity and a time text expiresAt (the time must indicate the time zone).");
            }
            // Strictly adopt single-time standards and do not convert or ignore old dual-time fields, including explicit nulls.
            if (record.Property("verifiedAt") != null)
                throw new InvalidDataException($"{item.Name}: The verifiedAt field is not supported, only recordedAt is used for inventory records.");
            var source = (string)record["source"]!;
            if (source.Length is 0 or > 1024 || source != source.Trim() || sources[source] is not JObject descriptor ||
                (string?)descriptor["reference"] != source || descriptor["displayName"]?.Type != JTokenType.String)
                throw new InvalidDataException($"{item.Name}: source does not correspond to a valid source. The source must be 1 to 1024 characters with no leading or trailing blanks, and correspond to the entries in sources with the same reference and displayName as text.");
        }
        foreach (var item in definitions.Properties())
            if (inventory[item.Name] == null || item.Value is not JObject definition || definition["category"]?.Type != JTokenType.String ||
                string.IsNullOrWhiteSpace((string?)definition["category"]) || ((string)definition["category"]!).Length > 128)
                throw new InvalidDataException($"Invalid supplementary dictionary entry '{item.Name}': The item must exist in this document's inventory and provide a non-empty category of 1 to 128 characters.");
        if (body["deltas"] != null)
        {
            if (body["deltas"] is not JArray deltas || deltas.Count > 5000) throw new InvalidDataException("The deltas of the imported file must be an array with no more than 5000 items.");
            foreach (var delta in deltas)
            {
                if (delta is not JObject || delta["name"]?.Type != JTokenType.String || delta["delta"]?.Type != JTokenType.Integer ||
                    delta["recordedAt"]?.Type != JTokenType.String || delta["source"]?.Type != JTokenType.String ||
                    sources[(string)delta["source"]!] is not JObject descriptor || (string?)descriptor["reference"] != (string?)delta["source"] ||
                    descriptor["displayName"]?.Type != JTokenType.String) throw new InvalidDataException($"Change entry {delta.Path} Incomplete: must contain the text name, the integer delta, the time text recordedAt, and the source registered in sources.");
                _ = delta["delta"]!.Value<long>();
                // Increments also follow the single-time standard, and old fields cannot be silently ignored even if they are null.
                if (((JObject)delta).Property("verifiedAt") != null)
                    throw new InvalidDataException($"Change entry {delta.Path} does not support the verifiedAt field, inventory changes only use recordedAt.");
                // Reject empty names before any inventory or dictionary writes to avoid incremental phase failure when partial inventory has been saved.
                if (string.IsNullOrWhiteSpace((string?)delta["name"]))
                    throw new InvalidDataException($"The item name of change entry {delta.Path} cannot be empty or contain only whitespace characters, and the file is not imported.");
                if (delta["expirations"] is { Type: not JTokenType.Null } expirationToken &&
                    (expirationToken is not JArray batches || batches.Count > 100 || batches.Any(batch => batch is not JObject ||
                        batch["quantity"]?.Type != JTokenType.Integer || batch["expiresAt"]?.Type != JTokenType.String)))
                    throw new InvalidDataException($"The expirations of the change entry {delta.Path} must be an array and must not exceed 100 batches. Each batch must provide an integer quantity and a time text expiresAt with time zone.");
            }
        }
    }

    /// <summary>Export the current item and its referenced sources and user additions; does not expose local paths, errors, and caches. </summary>
    public Task<JObject> ExportInventoryAsync(string uid) => Locked(() =>
    {
        var data = Load(uid);
        var sources = Sources();
        var overrides = Read<Dictionary<string, InventoryItemOverride>>(Path.Combine(_root, "item-overrides.json"));
        var inventory = new JObject();
        var origins = new JObject();
        var definitions = new JObject();
        foreach (var item in data.Items.Where(pair => pair.Value.Count > 0))
        {
            var record = item.Value[0];
            inventory[item.Key] = new JArray(new JObject
            {
                ["quantity"] = record.Quantity, ["recordedAt"] = record.RecordedAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture), ["source"] = record.Source
            });
            if (record.Expirations != null)
                inventory[item.Key]![0]!["expirations"] = new JArray(record.Expirations.Select(batch => new JObject
                { ["quantity"] = batch.Quantity, ["expiresAt"] = batch.ExpiresAt }));
            origins[record.Source] = new JObject { ["reference"] = record.Source,
                ["displayName"] = sources.TryGetValue(record.Source, out var origin) ? origin.DisplayName : record.Source };
            if (overrides.TryGetValue(item.Key, out var definition)) definitions[item.Key] = new JObject { ["category"] = definition.Category };
        }
        return new JObject
        {
            ["format"] = "BetterGI.AccountRecords", ["version"] = 1,
            ["exportedAt"] = DateTimeOffset.UtcNow.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
            ["sources"] = origins, ["itemDefinitions"] = definitions,
            ["accounts"] = new JObject { [uid] = new JObject { ["inventory"] = inventory } }
        };
    });

    /// <summary>Partial merging by source; verification, conflict recording and atomic saving of each batch of reused inventory, and unmentioned items are not cleared. </summary>
    /// <remarks>Dictionary additions and each source are submitted separately; the saved content will not be rolled back if subsequent batches fail. </remarks>
    public async Task<InventoryReportResult> ImportInventoryAsync(JObject package, string uid, bool includeDefinitions, bool allowDeveloperDeltas = false)
    {
        package = (JObject)package.DeepClone();
        ValidateExchange(package);
        var body = ((JObject)package["accounts"]!).Properties().Single().Value;
        var deltas = body["deltas"] as JArray;
        if (deltas is { Count: > 0 } && !allowDeveloperDeltas) throw new InvalidOperationException("The file contains inventory increments for development testing and has not yet been confirmed for import.");
        _ = AccountDirectory(uid);
        if (includeDefinitions)
            await Locked(() =>
            {
                var definitions = Definitions();
                var path = Path.Combine(_root, "item-overrides.json");
                var overrides = Read<Dictionary<string, InventoryItemOverride>>(path);
                foreach (var item in ((JObject)package["itemDefinitions"]!).Properties())
                    if (!definitions.TryGetValue(item.Name, out var category) || string.IsNullOrEmpty(category))
                        overrides[item.Name] = new InventoryItemOverride { Category = ((string)item.Value["category"]!).Trim() };
                Write(path, overrides);
                return true;
            });
        var inventory = (JObject)((JObject)package["accounts"]!).Properties().Single().Value["inventory"]!;
        var result = new InventoryReportResult();
        foreach (var group in inventory.Properties().GroupBy(item => (string)item.Value[0]!["source"]!, StringComparer.Ordinal))
        {
            var descriptor = package["sources"]![group.Key]!;
            // Existing local source names are given priority. External files cannot be renamed to affect the display of other accounts.
            var source = new AccountRecordSource
            { Reference = group.Key, DisplayName = (string)descriptor["displayName"]! };
            var batch = group.Select(item => new InventoryReport { Name = item.Name,
                Category = (string?)package["itemDefinitions"]?[item.Name]?["category"],
                Expirations = item.Value[0]!["expirations"]?.ToObject<List<InventoryExpiration>>(),
                Quantity = (long)item.Value[0]!["quantity"]!, RecordedAt = (string)item.Value[0]!["recordedAt"]! });
            var imported = await ReportAsync(uid, source, batch, preserveSourceName: true);
            result.Accepted.AddRange(imported.Accepted);
            foreach (var warning in imported.Warnings) result.Warnings[warning.Key] = warning.Value;
            result.DuplicateCount += imported.DuplicateCount;
            result.DuplicateErrorCount += imported.DuplicateErrorCount;
            foreach (var error in imported.Rejected) result.Rejected[error.Key] = error.Value;
        }
        if (inventory.Count == 0) await AddUidAsync(uid);
        if (deltas != null)
        {
            var imported = await ReportDeltasAsync(uid, deltas.Select(item =>
            {
                var reference = (string)item["source"]!;
                return (new AccountRecordSource { Reference = reference, DisplayName = (string)package["sources"]![reference]!["displayName"]! },
                    new InventoryDeltaReport { Name = (string)item["name"]!, Delta = (long)item["delta"]!, RecordedAt = (string)item["recordedAt"]!,
                        Expirations = item["expirations"]?.ToObject<List<InventoryExpiration>>() });
            }));
            result.Accepted.AddRange(imported.Accepted);
            result.DuplicateCount += imported.DuplicateCount;
            result.DuplicateErrorCount += imported.DuplicateErrorCount;
            foreach (var error in imported.Rejected) result.Rejected[error.Key] = error.Value;
        }
        return result;
    }
}
