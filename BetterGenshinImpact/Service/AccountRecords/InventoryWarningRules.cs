using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BetterGenshinImpact.Service.AccountRecords.Model;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Service.AccountRecords;

/// <summary> Reminder configuration for item inventory threshold; does not execute code and does not affect red light verification. </summary>
public sealed class InventoryWarningRule
{
    /// <summary>Inventory threshold rule; each rule is enabled independently, and an empty list means the reminder is not enabled. </summary>
    public List<InventoryThresholdRule> InventoryRules { get; set; } = [];

}

public sealed partial class InventoryStore
{
    /// <summary>The latest rule reading error is fed back to the page and does not block normal inventory writing. </summary>
    private string? _thresholdRuleError;

    /// <summary>Verify all rules first; if the configuration is damaged, the original reminders and files will be retained, and the inventory will still be saved normally. </summary>
    private bool RefreshThresholdWarnings(InventoryDocument data)
    {
        // Expiration checking is a built-in reminder; it must also work properly when a rule is disabled or broken.
        var changed = RefreshExpirationChecks(data);
        InventoryThresholdRule[] rules;
        try
        {
            rules = ReadWarningRule().InventoryRules.Where(item => item.Enabled).ToArray();
            _thresholdRuleError = null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            _thresholdRuleError = ex.Message;
            return changed;
        }
        return EvaluateThresholdWarnings(data, rules) || changed;
    }
    /// <summary>A variety of independent rule examples are provided by default, all of which are disabled; multiple rules for the same item can be satisfied at the same time. </summary>
    private static List<InventoryThresholdRule> CreateInventoryRuleExamples() =>
    [
        new() { Id = "resin-expiring", Name = "Transient Resin", Kind = "ExpiresWithinDays", Threshold = 1,
            Message = "There are batches of temporary resin that are less than 1 day old or have expired." }
    ];

    /// <summary>Generate a multi-rule example for the first time; configuration overwriting and subscription are left to the subsequent unified mechanism. This entry only creates missing files. </summary>
    public Task<string> GetWarningRulesPathAsync() => Locked(() =>
    {
        var path = Path.Combine(_root, "warning-rules.json");
        if (!File.Exists(path)) Write(path, new InventoryWarningRule { InventoryRules = CreateInventoryRuleExamples() });
        return path;
    });

    /// <summary>Read each batch of reports once; if there is no file, the default rules will be used. If the illegal configuration is illegal, an error will be clearly reported and the original text will not be overwritten. </summary>
    private InventoryWarningRule ReadWarningRule()
    {
        var path = Path.Combine(_root, "warning-rules.json");
        if (!File.Exists(path)) return new InventoryWarningRule();
        try
        {
            using var reader = new JsonTextReader(new StringReader(File.ReadAllText(path)));
            var json = JObject.Load(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
            if (reader.Read()) throw new InvalidDataException("Reminder rule There is extra content after the JSON root object.");
            // Compatible with the old configuration, only the removed source reminder fields are ignored; other unknown fields still report errors.
            foreach (var name in new[] { "Enabled", "Source", "WindowSize", "ErrorThreshold", "Message" }) json.Remove(name);
            var rule = json.ToObject<InventoryWarningRule>(JsonSerializer.Create(new JsonSerializerSettings { MissingMemberHandling = MissingMemberHandling.Error }))!;
            if (rule.InventoryRules == null || rule.InventoryRules.Count > 100)
                throw new InvalidDataException("InventoryRules must be an array and cannot be null. The maximum number is 100. Empty arrays are allowed [].");
            // Locate rule errors item by item to avoid leaving the entire constraint to user guessing.
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (var index = 0; index < rule.InventoryRules.Count; index++)
            {
                var item = rule.InventoryRules[index];
                var location = $"InventoryRules No.{index + 1}strip";
                if (item == null) throw new InvalidDataException($"{location} cannot be null.");
                if (string.IsNullOrWhiteSpace(item.Id) || item.Id.Length > 128)
                    throw new InvalidDataException($"{location}: Id cannot be empty and cannot exceed 128 characters.");
                if (!ids.Add(item.Id)) throw new InvalidDataException($"{location}: Id '{item.Id}' is repeated.");
                if (string.IsNullOrWhiteSpace(item.Name) || item.Name.Length > 128)
                    throw new InvalidDataException($"{location} ({item.Id}): Name must be an item name of 1 to 128 characters.");
                if (item.Kind is not ("QuantityBelow" or "ExpiresWithinDays"))
                    throw new InvalidDataException($"{location} ({item.Id}): Kind can only be QuantityBelow (out of stock) or ExpiresWithinDays (immediate period).");
                if (item.Threshold <= 0 || item.Threshold > long.MaxValue ||
                    item.Kind == "QuantityBelow" && decimal.Truncate(item.Threshold) != item.Threshold)
                    throw new InvalidDataException($"{location} ({item.Id}): Threshold must be greater than 0 and not exceed 9223372036854775807; the inventory threshold must be an integer, and the expiration threshold is in days.");
                if (item.Message == null || item.Message.Length > 200)
                    throw new InvalidDataException($"{location} ({item.Id}): Message cannot be null or exceed 200 characters; use empty text to automatically generate reminders.");
            }
            return rule;
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException)
        {
            throw new InvalidDataException($"Reminder rules failed to load; inventory can still be read and reported normally. File: {path}; Reason: {ex.Message}", ex);
        }
    }

    /// <summary>Only updates events when the rule status changes; unknown is not treated as zero, and archiving does not terminate the current trigger round. </summary>
    private bool EvaluateThresholdWarnings(InventoryDocument data, InventoryThresholdRule[] rules)
    {
        var changed = false;
        void End(string id)
        {
            if (!data.ThresholdStates.Remove(id, out var state)) return;
            var previous = data.Events.FirstOrDefault(item => item.Id == state.EventId);
            if (previous != null && !previous.Archived) Transition(previous, "Completed", "The rule condition has been lifted or the rule has been deactivated.", true);
            changed = true;
        }
        foreach (var id in data.ThresholdStates.Keys.ToArray())
            if (!rules.Any(rule => rule.Id == id)) End(id);
        var now = DateTimeOffset.UtcNow;
        foreach (var rule in rules)
        {
            var signature = JsonConvert.SerializeObject(rule);
            if (data.ThresholdStates.TryGetValue(rule.Id, out var old) && old.Signature != signature) End(rule.Id);
            var record = data.Items.TryGetValue(rule.Name, out var records) ? records.FirstOrDefault() : null;
            if (record == null) continue;
            // When expiration information is not provided, the original round is retained and "unknown" is not mistaken for the condition being lifted.
            if (rule.Kind == "ExpiresWithinDays" && record.Expirations == null && record.Quantity > 0) continue;
            var matched = rule.Kind == "QuantityBelow" ? record.Quantity < rule.Threshold :
                record.Expirations?.Any(item => (decimal)(item.Time - now).TotalDays < rule.Threshold) == true;
            if (!matched) { End(rule.Id); continue; }
            if (data.ThresholdStates.TryGetValue(rule.Id, out var state))
            {
                var active = data.Events.FirstOrDefault(item => item.Id == state.EventId && !item.Archived);
                if (active != null && (active.Quantity != record.Quantity || active.Source != record.Source))
                {
                    active.Quantity = record.Quantity; active.Source = record.Source;
                    active.LastReceivedAt = now;
                    changed = true;
                }
                continue;
            }
            var message = string.IsNullOrWhiteSpace(rule.Message)
                ? rule.Kind == "QuantityBelow" ? $"Confirmed inventory of {rule.Name} is lower than {rule.Threshold}." : $"{rule.Name}There are batches that are less than {rule.Threshold} days due or have expired."
                : rule.Message;
            var warning = AddEvent(data, rule.Name, record.Source, "ThresholdWarning", "Warning", record.Quantity, now, message);
            warning.History.Add("Rule=" + signature);
            data.ThresholdStates[rule.Id] = new InventoryThresholdState { Name = rule.Name, Signature = signature, EventId = warning.Id };
            changed = true;
        }
        return changed;
    }
}
