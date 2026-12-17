using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BetterGenshinImpact.GameTask.Common.Resin;
using BetterGenshinImpact.GameTask.ResinPlan;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.Pulonia.Executors;
using BetterGenshinImpact.Pulonia.Models;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// Interpret node results by task type: the key result keys, verification boundaries, and resource categories of each executor are all described here, and the interface is only responsible for formatted display.
/// Unrecognized extension fields are retained as is, and data from the extension executor is not discarded.
/// </summary>
public static class PuloniaTaskResultInterpreter
{
    /// <summary>
    /// The path where rewards are summarized in the result data, corresponding to ResinClaimData.Rewards items serialized by SoloTaskJson.
    /// </summary>
    public const string RewardItemsKey = "rewards.items";

    /// <summary>
    /// Types of tasks for physical planning; results are presented by stages.
    /// </summary>
    private static readonly string ResinPlanTaskType = PuloniaSoloTaskExecutor.ToTaskType(ResinPlanTask.TaskId);

    /// <summary>
    /// Key result field for the Shell executor; marked as not returned when missing, does not pretend to be exit code 0 or empty output.
    /// </summary>
    private static readonly (string Key, string Label)[] ShellKeyFields =
    [
        ("exit_code", "process exit code"), ("standard_output", "standard output"), ("standard_error", "standard error"),
        ("standard_output_truncated", "Standard output is truncated"), ("standard_error_truncated", "Standard error is truncated")
    ];

    /// <summary>
    /// Result field for map trace route CD; only shown when the executor actually writes.
    /// </summary>
    private static readonly string[] RouteKeys =
    [
        "route_material", "route_rule", "route_rule_source", "route_last_success_at",
        "route_next_eligible_at"
    ];

    /// <summary>
    /// Each map tracking result has the same fixed description (basis for collection completion). The verification boundary has been explained in the prompt and will not be displayed one by one.
    /// </summary>
    private const string RouteBasisKey = "route_basis";

    /// <summary>The time field saved as UTC ISO string in the route CD result is converted to local time when displayed. </summary>
    private static readonly HashSet<string> RouteTimeKeys =
        new(["route_last_success_at", "route_next_eligible_at"], StringComparer.Ordinal);

    /// <summary>
    /// Verification boundaries for each type of results to avoid interpreting script return or route end as having been received/collected successfully.
    /// </summary>
    public static string GetVerificationNote(string taskType) => taskType switch
    {
        "pathing" => "Route CD estimates collection completion based on successful execution of the entire file, and does not record partial success; it does not represent point-by-point collection quantity or actual revenue.",
        "javascript" => "The normal return of the old JS script does not mean that the game side effects have been verified; only the data and evidence actually returned by the executor are displayed.",
        "keymouse" => "The end of macro playback does not mean the completion of the game goal; the recording file itself has no structured benefit evidence.",
        "shell" => "退出码表示进程结果；标准输出/错误每路最多保留 65536 字符，截断会明确标记。",
        "csharp" => "The return value comes from the registered C# capability; partial acknowledgment does not equal success for the entire node.",
        _ when PuloniaSoloTaskExecutor.IsSoloTaskType(taskType) =>
            "The result type and reason code of an independent task are given by the task itself; 'Executed, not verified' means that the task has no confirmation method and the game status needs to be checked. The rewards only list the items identified in the task, and no income will be calculated if they are not identified.",
        _ => "没有返回领取/合成数量时不推算收益；“已执行，未核验”需要核对游戏状态。"
    };

    /// <summary>
    /// The Chinese label of the snapshot node resource path.
    /// </summary>
    public static string GetResourcePathLabel(string taskType) => taskType switch
    {
        "pathing" => "route file", "javascript" => "JS project directory", "keymouse" => "Recording file", _ => "Resource path"
    };

    /// <summary>
    /// Select key results by type and keep the display order: reason code, reward, type key field, and finally all other fields.
    /// </summary>
    /// <param name="result">Node attempt result. </param>
    /// <returns>Result items arranged in display order; an empty list when the executor does not come with any structured data. </returns>
    public static IReadOnlyList<PuloniaTaskResultEntry> ReadEntries(PuloniaTaskNodeResult result)
    {
        var entries = new List<PuloniaTaskResultEntry>();
        var handled = new HashSet<string>(StringComparer.Ordinal);
        var data = result.Data;
        // 1. The reason code is a machine-readable identifier. The interface is placed in the technical details. The result message already explains the reason and will not be repeated here.
        // 2. The reward summary (rewards.items of ResinClaimData) is displayed line by line on the interface as "name × quantity".
        if (TryReadRewards(result, out var rewards))
        {
            handled.Add("rewards");
            entries.Add(new PuloniaTaskResultEntry("Reward", PuloniaTaskResultEntryKind.Rewards, rewards));
        }
        if (data["resin"] is JObject resin)
        {
            try
            {
                var report = SoloTaskJson.Deserialize<ResinUsageReport>(resin.ToString());
                report.Claims ??= new();
                report.Consumed ??= new();
                entries.Add(new PuloniaTaskResultEntry("Resin usage", PuloniaTaskResultEntryKind.Value,
                    new JValue(ResinUsageText.Report(report))));
                handled.Add("resin");
            }
            catch (Exception e) when (e is System.Text.Json.JsonException or ArgumentException)
            {
                // Resin data for damaged or other actuators is left to the original fields shown later and is not derived from a report.
            }
        }
        // 3. Various types of key results
        switch (result.TaskType)
        {
            case "shell":
                foreach (var (key, label) in ShellKeyFields)
                    AddKeyField(entries, handled, data, key, label);
                break;
            case "pathing":
                AddPathingFields(entries, handled, data, PuloniaRouteCooldown.IsCooldownSkip(result));
                break;
            case "csharp":
                if (data.ContainsKey("sum"))
                {
                    AddKeyField(entries, handled, data, "sum", "Calculate total");
                    AddKeyField(entries, handled, data, "value_count", "The number of values ​​involved in the calculation");
                }
                break;
        }
        if (result.TaskType == ResinPlanTaskType)
            AddResinPlanFields(entries, handled, data);
        // 4. All other fields are retained, and unregistered extended keys use the original field names.
        foreach (var property in data.Properties().Where(item => !handled.Contains(item.Name)))
            entries.Add(new PuloniaTaskResultEntry(PuloniaTaskFieldNames.GetDisplayName(property.Name),
                PuloniaTaskResultEntryKind.Value, property.Value));
        return entries;
    }

    /// <summary>
    /// Explain the physical plan results: one line for the budget, one line for each stage "Results: Description", and the rewards have been combined and displayed in the "Reward" item.
    /// </summary>
    private static void AddResinPlanFields(List<PuloniaTaskResultEntry> entries, HashSet<string> handled, JObject data)
    {
        if (data["budget"] is JObject budget)
        {
            handled.Add("budget");
            entries.Add(new PuloniaTaskResultEntry("physical budget", PuloniaTaskResultEntryKind.Value,
                new JValue(FormatResinPlanBudget(budget))));
        }

        // One row of activity recognition results; not displayed when recognition is not performed (old records or null)
        if (data.ContainsKey("events"))
        {
            handled.Add("events");
            if (data["events"] is JObject events)
                entries.Add(new PuloniaTaskResultEntry("Activity recognition", PuloniaTaskResultEntryKind.Value,
                    new JValue(FormatResinPlanEvents(events))));
        }

        if (data["steps"] is not JArray steps)
            return;
        handled.Add("steps");
        var index = 0;
        foreach (var step in steps.OfType<JObject>())
        {
            index++;
            entries.Add(new PuloniaTaskResultEntry($"Step {index} · {step.Value<string>("name")}",
                PuloniaTaskResultEntryKind.Value, new JValue(FormatResinPlanStep(step))));
        }
    }

    /// <summary>Format the budget line for the physical plan. </summary>
    private static string FormatResinPlanBudget(JObject budget)
    {
        var max = budget.Value<int?>("max_resin") ?? 0;
        var condensed = budget["start_condensed"] is { Type: JTokenType.Integer } value ? value.ToString() : "Quantity not recognized";
        var text = (max > 0 ? $"Maximum {max} points" : "All available resins")
                   + $";Pristine at the beginning{budget.Value<int?>("start_original") ?? 0},concentrate{condensed}"
                   + $";Total consumption for receiving prizes{budget.Value<int?>("spent_points") ?? 0}point";
        var crafted = budget.Value<int?>("crafted_condensed") ?? 0;
        return crafted > 0 ? text + $";Synthetic Condensation {crafted}" : text;
    }

    /// <summary>Activity identification in formatted physical planning: shifting activities and disorder outbreak states. </summary>
    private static string FormatResinPlanEvents(JObject events)
    {
        if (events.Value<bool?>("recognized") != true)
        {
            var message = events.Value<string>("message");
            return string.IsNullOrWhiteSpace(message) ? "The activity page cannot be recognized and is treated as no activity." : $"Unable to identify the activity page ({message}), treated as no activity";
        }

        // Each migration activity is displayed as "name (double 3/3 remaining today)"; unknown activity values ​​(such as new ones added in subsequent versions) are displayed according to the original text
        var overflows = (events["overflows"] as JArray)?.OfType<JObject>()
            .Select(item =>
            {
                var text = item.Value<string>("event") ?? string.Empty;
                var name = Enum.TryParse<ResinPlanOverflowEvent>(text, out var value) ? ResinPlanEventDetector.DisplayName(value) : text;
                var remaining = ResinPlanEventDetector.FormatRemaining(new ResinPlanOverflowStatus
                {
                    RemainingClaims = item.Value<int?>("remaining_claims"),
                    DailyClaims = item.Value<int?>("daily_claims")
                });
                return $"{name} (double {remaining} remaining today)";
            })
            .ToArray() ?? [];
        var burst = Enum.TryParse<StygianBurstState>(events.Value<string>("stygian_burst"), out var state)
            ? ResinPlanEventDetector.DisplayName(state)
            : "Not recognized";
        return (overflows.Length > 0 ? "Migration activities:" + string.Join("、", overflows) : "No migration activity")
               + ";The outbreak period of the Netherland Crisis War Disorder:" + burst;
    }

    /// <summary>Format a stage of the physical strength plan: results, objects, instructions and rewards for this step. </summary>
    private static string FormatResinPlanStep(JObject step)
    {
        var kind = step.Value<string>("kind") switch
        {
            nameof(SoloTaskResultKind.Succeeded) => "success",
            nameof(SoloTaskResultKind.Unverified) => "Executed, not verified",
            nameof(SoloTaskResultKind.Partial) => "partially completed",
            nameof(SoloTaskResultKind.Failed) => "fail",
            _ => "jump over"
        };
        var target = step.Value<string>("target");
        var text = string.IsNullOrWhiteSpace(target) ? kind : $"{kind}（{target}）";
        var message = step.Value<string>("message");
        if (!string.IsNullOrWhiteSpace(message))
            text += "：" + message;
        if (step.Value<bool?>("executed") != true)
            return text;

        // Only the rewards actually recognized by the subtasks are listed; tasks that do not have the ability to be recognized are clearly marked, and no income is calculated.
        var rewards = (step.SelectToken("rewards.items") as JArray)?.OfType<JObject>()
            .Select(item => $"{item.Value<string>("name")} ×{item.Value<int?>("count") ?? 0}").ToArray() ?? [];
        if (rewards.Length > 0)
            text += ";award:" + string.Join("、", rewards);
        else if (step.Value<bool?>("rewards_recognized") != true && (step.SelectToken("resin.claim_count")?.Value<int?>() ?? 0) > 0)
            text += ";No rewards are recognized for this task yet";
        return text;
    }

    /// <summary>
    /// Interpret map tracking results: the actual executed route displays complete execution, failure reasons and pickup statistics according to is_success;
    /// When there is no execution result due to an executor exception, only "route complete execution" is marked and not returned; nodes skipped due to route CD only display the CD field.
    /// </summary>
    /// <param name="entries">Result item list. </param>
    /// <param name="handled">Processed field name. </param>
    /// <param name="data">Node result data. </param>
    /// Whether the <param name="isCooldownSkip"> node is skipped (not executed) due to route CD. </param>
    private static void AddPathingFields(List<PuloniaTaskResultEntry> entries, HashSet<string> handled, JObject data,
        bool isCooldownSkip)
    {
        if (data.ContainsKey("is_success"))
        {
            AddKeyField(entries, handled, data, "is_success", "Complete route execution");
            AddKeyField(entries, handled, data, "success_fight_count", "Number of successful battles");
            handled.Add("error_message");
            entries.Add(data["error_message"] is { Type: not JTokenType.Null } error
                ? new PuloniaTaskResultEntry("Reason for failure", PuloniaTaskResultEntryKind.Value, error)
                : new PuloniaTaskResultEntry("Reason for failure", data.Value<bool>("is_success")
                    ? PuloniaTaskResultEntryKind.NoFailure : PuloniaTaskResultEntryKind.FailureNotProvided));
            handled.Add("revive_count");
            handled.Add("collected_items");
            entries.Add(data["revive_count"] is { Type: not JTokenType.Null } revive
                ? new PuloniaTaskResultEntry("Number of resurrections", PuloniaTaskResultEntryKind.Value, revive)
                : new PuloniaTaskResultEntry("Number of resurrections", PuloniaTaskResultEntryKind.NotCounted));
            entries.Add(data["collected_items"] is JObject items
                ? new PuloniaTaskResultEntry("Pick up items", PuloniaTaskResultEntryKind.CollectedItems, items)
                : new PuloniaTaskResultEntry("Pick up items", PuloniaTaskResultEntryKind.NotCounted));
        }
        else if (!isCooldownSkip)
            // There is no execution result when the executor is abnormal, and the clear mark is not returned, and success or failure is not inferred; because the node skipped by CD has not been executed in the first place, it is no longer marked.
            AddKeyField(entries, handled, data, "is_success", "Complete route execution");
        else
            handled.Add("is_success");
        handled.Add(RouteBasisKey);
        foreach (var key in RouteKeys.Where(data.ContainsKey))
        {
            if (!RouteTimeKeys.Contains(key))
            {
                AddKeyField(entries, handled, data, key, PuloniaTaskFieldNames.GetDisplayName(key));
                continue;
            }
            // The time field is displayed in local time, consistent with skipping messages and the CD overview; when there is no time, it is displayed as "None".
            handled.Add(key);
            var text = data.Value<string>(key);
            entries.Add(new PuloniaTaskResultEntry(PuloniaTaskFieldNames.GetDisplayName(key), PuloniaTaskResultEntryKind.Value,
                new JValue(DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
                    ? time.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) : "none")));
        }
    }

    /// <summary>
    /// Determine whether rewards.items in the result data can be interpreted as rewards.
    /// Each item must have a name; an empty array is only interpreted as "reward not recognized" for independent tasks to avoid misreading extended data.
    /// </summary>
    /// <param name="result">Node result. </param>
    /// <param name="rewards">An array that can be interpreted by reward; null if it cannot be interpreted. </param>
    /// <returns> Returns true if it can be interpreted by reward. </returns>
    private static bool TryReadRewards(PuloniaTaskNodeResult result, out JArray? rewards)
    {
        rewards = null;
        if (result.Data.SelectToken(RewardItemsKey) is not JArray items)
            return false;
        var isSoloTask = PuloniaSoloTaskExecutor.IsSoloTaskType(result.TaskType);
        var isRewardShaped = items.All(item => item is JObject entry && entry["name"] is { Type: JTokenType.String });
        if (!isRewardShaped || (items.Count == 0 && !isSoloTask))
            return false;
        rewards = items;
        return true;
    }

    /// <summary>
    /// Register a key result field; mark as not returned if missing, do not interpret missing bool or exit code as false or 0.
    /// </summary>
    private static void AddKeyField(List<PuloniaTaskResultEntry> entries, HashSet<string> handled,
        JObject data, string key, string label)
    {
        handled.Add(key);
        entries.Add(data.TryGetValue(key, out var value)
            ? new PuloniaTaskResultEntry(label, PuloniaTaskResultEntryKind.Value, value)
            : new PuloniaTaskResultEntry(label, PuloniaTaskResultEntryKind.NotReturned));
    }
}
