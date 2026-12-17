using System.Collections.Generic;
using BetterGenshinImpact.GameTask.AutoBoss;
using BetterGenshinImpact.GameTask.AutoDomain;
using BetterGenshinImpact.GameTask.AutoLeyLineOutcrop;
using BetterGenshinImpact.GameTask.AutoStygianOnslaught;
using BetterGenshinImpact.GameTask.Common.Resin;
using BetterGenshinImpact.GameTask.ResinPlan;
using BetterGenshinImpact.GameTask.SoloTask;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.ViewModel.SoloTaskSettings;

/// <summary>
/// Setting instructions for a subtask in the physical plan: linkage method of parameter keys, hidden fields, summary fields and combat strategy fields.
/// Hidden fields are consistent with the fields rewritten by ResinPlanTask at runtime, and the interface does not allow users to edit values ​​that will not take effect.
/// </summary>
/// <param name="Key">Key in physical plan parameters. </param>
/// <param name="TaskId">Subtask ID. </param>
/// <param name="DisplayName">Subtask display name. </param>
/// Description of the role of <param name="Description"> in physical strength planning. </param>
/// <param name="HiddenFields">Determined by the physical strength plan, set the fields that are not displayed in the pop-up window. </param>
/// <param name="SummaryFields">The fields and labels displayed in the card summary. </param>
/// <param name="StrategyField"> Set the combat strategy field displayed in the pop-up window; it is null when there is no linkage. </param>
/// <param name="StrategyMirrorField">A hidden field linked to the combat strategy; it is used first in missions and updated when the strategy is modified. </param>
/// <param name="ClearMirror">Clear the linkage field when modifying the policy (true), or write the same policy (false). </param>
/// <param name="FieldTaskType">Set the task type according to which the card supplements the options and resin editor; when null, use solo.{TaskId}. </param>
/// <param name="ResinCapability">Set the ability used in the resin usage field in the pop-up window; null means that the resin usage is determined by the physical plan and is not displayed. </param>
public sealed record ResinPlanSubTaskSpec(
    string Key,
    string TaskId,
    string DisplayName,
    string Description,
    IReadOnlyList<string> HiddenFields,
    IReadOnlyList<(string Field, string Label)> SummaryFields,
    string? StrategyField = null,
    string? StrategyMirrorField = null,
    bool ClearMirror = false,
    string? FieldTaskType = null,
    ResinUsageCapability? ResinCapability = null)
{
    /// <summary>The ability key of the boss resin editor in the stamina plan: only the original essence is used, and no temporary or fragile supplements are provided. </summary>
    public const string BossResinTaskKey = "resin_plan.boss";

    /// <summary>
    /// Automatic secret realm: developed according to the improvement guide; resin, secret realm and reward identification are determined by the physical plan, and the alternative secret realm is used for remaining resin.
    /// The secret realms of Shengcai Yiyong and Consecrated Yiyong are selected separately (the default is to follow the training plan).
    /// </summary>
    public static ResinPlanSubTaskSpec Domain { get; } = new("domain", AutoDomainTask.TaskId, "Auto Domain",
        "Select the secret realm according to the in-game development plan (Adventure Certificate → Improvement Guide), and you can continuously refresh multiple secret realms; the remaining resin can be used to cultivate alternative secret realms; the secret realm for the migration event is selected in the settings, and the cultivation plan is followed by default.",
        ["resin_usage", "domain_name", "sunday_selected_value", "training_guide_calculate_runs_enabled",
            "reward_recognition_enabled", "target_items", "training_targets_json"],
        // If the Miyong activity secret realm is empty, it means following the training plan. The summary only displays the manually specified secret realm.
        [("party_name", "Party"), ("training_guide_fallback_domain_name", "Alternative secret realm"),
            ("material_overflow_domain_name", "Materials move in"), ("blessing_overflow_domain_name", "Consecrated Yiyong")]);

    /// <summary>
    /// Automatic boss subjugation: The number of times follows the leader's own resin usage settings (specify the number of times or brush until exhausted). Only the original essence is used in the stamina plan, and no instant or fragile replenishment is used.
    /// </summary>
    public static ResinPlanSubTaskSpec Boss { get; } = new("boss", AutoBossTask.TaskId, "Auto Boss Hunt",
        "According to the leader's resin usage settings, only the original resin is used; the battle is unstable and is not turned on by default.",
        ["reward_recognition_enabled", "target_items", "combat_strategy_path"],
        [("boss_name", "leader"), ("team_name", "Party")],
        "strategy_name", "combat_strategy_path",
        FieldTaskType: BossResinTaskKey, ResinCapability: ResinPlanBudget.BossCapability);

    /// <summary>Automatic Netherland Danger: The first item of remaining resin will be automatically skipped after the chaos outbreak period ends. </summary>
    public static ResinPlanSubTaskSpec Stygian { get; } = new("stygian", AutoStygianOnslaughtTask.TaskId, "Auto Stygian Onslaught",
        "Consume the remaining resin; it can only be collected during the chaos outbreak period, and will be automatically skipped after the outbreak period ends.",
        ["resin_usage", "combat_script_bag_path", "dire_prestige_target"],
        [("boss_num", "Leader serial number"), ("fight_team_name", "Party")],
        "strategy_name", "combat_script_bag_path", ClearMirror: true);

    /// <summary>Automatic Leyline Flower: Consumes remaining resin after the Netherworld battle. </summary>
    public static ResinPlanSubTaskSpec LeyLine { get; } = new("ley_line", AutoLeyLineOutcropTask.TaskId, "Auto Ley Line Blossom",
        "Consume the remaining resin and draw it according to the set country and leyline flower type.",
        ["resin_usage", "target_items"],
        [("country", "Nation"), ("ley_line_outcrop_type", "Type")]);

    /// <summary>
    /// Read the resin usage settings of the subtask, and remove the resin types not used by the physical plan for interface display.
    /// For display only: The physical plan generates resin settings by itself during runtime, and the original values ​​in the parameters are not overwritten.
    /// </summary>
    /// <param name="param">Subtask parameters. </param>
    /// <returns>Resin settings for display; null when resin usage is determined by physical planning. </returns>
    public ResinUsage? ReadResinUsage(JObject param)
    {
        if (ResinCapability is not { } capability)
        {
            return null;
        }

        ResinUsage usage;
        try
        {
            usage = param["resin_usage"] is JObject value ? SoloTaskJson.Deserialize<ResinUsage>(value.ToString()) : capability.Defaults;
        }
        catch (System.Text.Json.JsonException)
        {
            usage = capability.Defaults;
        }

        var allowed = usage.Allowed.Clone();
        foreach (var kind in ResinKinds.InOrder)
        {
            if (!capability.IsSupported(kind))
            {
                allowed[kind] = false;
            }
        }

        return usage with { Allowed = allowed };
    }
}
