using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Service.AccountRecords;

/// <summary>External dictionary verification and stable English diagnostic text. </summary>
public sealed partial class InventoryStore
{
    /// <summary>Supplementary dictionary allows clearing to zero entries, and will not misjudge active clearing as damage and restore old backups. </summary>
    internal static string NormalizeUserDictionary(string path, string text) =>
        string.Equals(Path.GetFileName(path), "item-overrides.json", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(text)
            ? "{}" : text;

    /// <summary>The legal time is fingerprinted according to UTC, and the illegal original text remains unchanged to distinguish input. </summary>
    private static string? NormalizeReportTime(string? value) => value != null &&
        DateTimeOffset.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var time)
        ? time.UtcDateTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture) : value;

    /// <summary>The edited dictionary must satisfy structural constraints; the original file is retained and incorrect fields are pointed out. </summary>
    internal static void ValidateDictionaryFile(string path, string text)
    {
        var file = Path.GetFileName(path);
        if (file is not ("sources.json" or "item-overrides.json")) return;
        using var reader = new JsonTextReader(new StringReader(text)) { DateParseHandling = DateParseHandling.None };
        var root = JObject.Load(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
        if (reader.Read()) throw new InvalidDataException($"There is redundant content after the dictionary JSON root object, and the original file has not been rewritten: {path}");
        // At the same time, the field positions and constraints are pointed out, and the original file is retained for users to revise.
        void Require(bool valid, string field, string requirement)
        {
            if (!valid) throw new InvalidDataException($"Invalid dictionary field: {path}\n{field}: {requirement}. The original document has not been rewritten.");
        }
        foreach (var property in root.Properties())
        {
            var key = property.Name;
            Require(!string.IsNullOrWhiteSpace(key) && key == key.Trim() && key.Length <= (file == "sources.json" ? 1024 : 128), key,
                $"The key cannot be empty or contain leading and trailing whitespace, up to{(file == "sources.json" ? 1024 : 128)}character");
            Require(property.Value is JObject, key, "Entry must be a JSON object and cannot be null");
            var item = (JObject)property.Value;
            if (file == "item-overrides.json")
            {
                Require(item["Category"]?.Type == JTokenType.String && !string.IsNullOrWhiteSpace((string?)item["Category"]) && ((string)item["Category"]!).Length <= 128, key + ".Category", "Category must be non-empty text of 1 to 128 characters");
                continue;
            }
            Require(item["Reference"]?.Type == JTokenType.String && (string?)item["Reference"] == key, key + ".Reference", "The source identifier must be text and exactly match the entry key");
            Require(item["DisplayName"]?.Type == JTokenType.String && !string.IsNullOrWhiteSpace((string?)item["DisplayName"]) && ((string)item["DisplayName"]!).Length <= 1024, key + ".DisplayName", "The display name must be a non-empty text of 1 to 1024 characters.");
            // The old version uses the model's default empty list when Attempts is omitted, and rejects explicit null.
            if (item["Attempts"] == null) continue;
            Require(item["Attempts"] is JArray, key + ".Attempts", "The old version report record must be an array and cannot be null.");
            foreach (var attempt in (JArray)item["Attempts"]!)
            {
                Require(attempt is JObject, attempt.Path, "The old version of the reported record must be the object");
                Require(attempt["Id"]?.Type == JTokenType.String && !string.IsNullOrWhiteSpace((string?)attempt["Id"]), attempt.Path + ".Id", "Record ID must be non-empty text");
                Require(attempt["Uid"]?.Type == JTokenType.String && System.Text.RegularExpressions.Regex.IsMatch((string)attempt["Uid"]!, "^[0-9]{1,20}$"), attempt.Path + ".Uid", "The old version account ID must be 1 to 20 digits of text.");
                Require(attempt["CreatedAt"]?.Type == JTokenType.String && DateTimeOffset.TryParse((string?)attempt["CreatedAt"], out _), attempt.Path + ".CreatedAt", "The creation time must be a parsable time text");
                Require(attempt["Failed"]?.Type == JTokenType.Boolean, attempt.Path + ".Failed", "Failure flag can only be true or false");
                if (attempt["Errors"] != null) Require(attempt["Errors"] is JArray errors && errors.All(error => error.Type == JTokenType.String), attempt.Path + ".Errors", "The error description must be a text array");
            }
        }
    }

    /// <summary>Only the fixed instructions of this module are translated, and the original input from third parties will not be rewritten. </summary>
    private static string TraceMessage(string message) => message switch
    {
        "This report lacks recording time and the inventory has not been updated. Please collect and report again, or manually fill in the current actual inventory total after checking the game." => "RecordedAt is required; inventory was not updated.",
        "The record time reported this time is earlier than the inventory change to be verified, and the changed quantity cannot be confirmed. Please collect and report again, or manually fill in the current actual inventory total after checking the game." => "RecordedAt precedes pending deltas; verification rejected.",
        "The current increase or decrease is only an estimate and is subject to subsequent verification." => "Inventory delta is an estimate pending verification.",
        "The verification record lacks trusted scan times and cannot confirm current inventory changes." or
        "This report lacks scanning time and cannot verify inventory changes. Please rescan, or manually fill in the current actual inventory total after viewing the game." or
        "This report lacks verification time and cannot verify inventory changes. Please collect and report again, or manually fill in the current actual inventory total after checking the game." => "VerifiedAt is required to verify pending inventory deltas.",
        "The verification scan time is invalid and will be verified later." or
        "This scan time cannot be used for verification. Please check the time format, time zone and source clock. You can also manually fill in the current actual inventory total after viewing the game." or
        "The verification time reported this time is invalid. Please check the time format, time zone and source clock. You can also manually fill in the current actual inventory total after viewing the game." => "VerifiedAt is invalid; verification remains pending.",
        "The verification record has expired and current inventory changes cannot be confirmed." or
        "This scan precedes the inventory change to be verified and cannot confirm the changed quantity. Please rescan, or manually fill in the current actual inventory total after viewing the game." or
        "The verification time reported this time is earlier than the inventory change to be verified, and the changed quantity cannot be confirmed. Please collect and report again, or manually fill in the current actual inventory total after checking the game." => "VerifiedAt precedes pending deltas; verification rejected.",
        "The scan time was later than the inventory record time and verification could not be completed." or
        "The reported scanning time is later than the inventory record time, and the order of the two is inconsistent. Please correct the source time field and resubmit it, or check the game and manually fill in the current actual inventory total." or
        "The reported verification time is later than the inventory recording time, and the order of the two is inconsistent. Please correct the source time field and resubmit it, or check the game and manually fill in the current actual inventory total." => "VerifiedAt is later than RecordedAt; verification rejected.",
        "Increments must carry timestamps." or
        "Inventory changes lack the time of occurrence, and this increase or decrease is not included in the calculation. Please provide the source with the time of occurrence and resubmit it with the time zone." => "RecordedAt is required for a delta.",
        "The incremental item is not in the dictionary." or
        "The names of items with inventory changes are empty, exceed 128 characters, or are not included. This increase or decrease is not included in the calculation. Please correct the name or add the item dictionary and resubmit." => "Name is not present in the item dictionary.",
        "The inventory baseline has not been confirmed and this increment is unreliable and has been rejected." or
        "There is no confirmed inventory for this item, and this increase or decrease has not been included in the calculation. Please scan the inventory first, or manually fill in the current actual inventory total after viewing the game." or
        "There is no confirmed inventory for this item, and this increase or decrease has not been included in the calculation. Please report the current inventory first, or manually fill in the current actual inventory total after checking the game." => "No confirmed Baseline exists; delta rejected.",
        "The increment is older than the current confirmed inventory and has been rejected." or
        "This change predates the current confirmed inventory and may have been included in that inventory, so it is not included in the imputation. Please check the time of occurrence and do not accumulate it repeatedly; if there is any doubt about the quantity, please check the game and manually fill in the current actual inventory total." => "Delta RecordedAt precedes the confirmed inventory record.",
        "The incremental calculation is outside the valid inventory range and has been rejected." or
        "After cumulative changes based on the time of occurrence, the quantity exceeds the effective inventory range (less than 0 or exceeds the upper limit of 64-digit integers), and this increase or decrease is not included in the calculation. Please check the change record, or manually fill in the current actual inventory total after viewing the game." => "Estimated Quantity is outside the valid inventory range.",
        "There are conflicting duplicate records in the same batch." or
        "In this report, there are multiple records for the same item with inconsistent quantity, recording time or expiration information. Please merge the sources into one correct record and re-submit it, or check the game and manually fill in the current actual inventory total." => "Conflicting records for the same Name exist in one batch.",
        // Compatible with event descriptions saved before name change.
        "The name is not in the item dictionary. Please manually revise the name or confirm to supplement the user dictionary." or
        "The name is not in the item dictionary. Please manually revise the name or confirm adding it to the supplementary dictionary." or
        "The name of the item is not included and is not adopted in this record. Please change it to a standard name, or confirm adding it to the supplementary dictionary, and then fill in the current actual inventory total in the game." => "Name is not present in the item dictionary; manual correction or confirmation is required.",
        "The incoming record is earlier than the current record, or there are different numbers at the same time. Please choose to accept or discard, or right-click to modify the quantity manually." or
        "The incoming record is older than the current record, or has different quantity or expiry information for the same time. Please choose to accept or discard, or right-click to modify the quantity manually." or
        "This report is earlier than the current inventory record, or the quantity and expiration information at the same time are inconsistent, and the current inventory is not covered. You can discard this abnormality report; you can also check the game and manually fill in the current actual inventory total; after saving, the abnormality of the item will be archived." => "Incoming RecordedAt is older, or Quantity/Expirations differ at the same RecordedAt; accept, discard, or correct manually.",
        "The quantity cannot be negative, please right-click to modify the quantity manually." or
        "The reported inventory quantity is a negative number and is not adopted for this record. Please collect it again, or check the game and manually fill in the current actual inventory total (not the increased or decreased quantity)." => "Quantity must be non-negative; manual correction is required.",
        "The time cannot be parsed or the time zone is missing. Please modify it manually and submit it again." or
        "The reported recording time cannot be parsed or the time zone is not indicated. Please correct the time in the source or import file and resubmit it; you can also check the game and manually fill in the current actual inventory total." => "RecordedAt is invalid or has no time zone.",
        "The recording time exceeds the current time by five minutes. Please check the source clock, or right-click to manually modify the quantity to reconfirm." or
        "The reported recording time is more than five minutes later than the local time. Please check the source and local clock before submitting again, or check the game and manually fill in the current actual inventory total." => "RecordedAt is more than five minutes in the future; check the source clock.",
        "This material has had increase or decrease information, and verification has been completed." => "Pending inventory deltas have been verified.",
        "This material has had increase or decrease information, and verification has been completed. Manual confirmation." => "Pending inventory deltas have been verified manually.",
        "The user marked the last scan as having errors." or
        "The user marked the last report with an error." => "The user reported an error in the previous report.",
        "Users have been archived in batches." => "The user archived completed events in bulk.",
        "User confirmed." => "The user acknowledged this event.",
        "User deletes item record." => "The user deleted the item record.",
        "The user accepts the conflict record." => "The user accepted the conflicting record.",
        "The user abandons the exception report." => "The user discarded the rejected report.",
        "The user has manually revised the inventory." => "The user corrected inventory manually.",
        _ => "See the original Message supplied by the source."
    };
}
