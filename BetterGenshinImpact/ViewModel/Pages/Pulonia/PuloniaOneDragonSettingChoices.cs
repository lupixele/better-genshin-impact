using BetterGenshinImpact.GameTask.AutoFight.Strategy;
using System;
using System.IO;
using System.Linq;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.ViewModel.Pages;
using BetterGenshinImpact.GameTask.AutoBoss;
using BetterGenshinImpact.GameTask.AutoDomain;
using BetterGenshinImpact.GameTask.AutoDomain.TrainingGuide;
using BetterGenshinImpact.GameTask.AutoFight;
using BetterGenshinImpact.GameTask.AutoLeyLineOutcrop;
using BetterGenshinImpact.GameTask.Common.Element.Assets;
using BetterGenshinImpact.Pulonia.Executors;
using BetterGenshinImpact.ViewModel.Resin;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>Set card display options in one go; only modify the interface copy and do not change the executor Schema. </summary>
internal static class PuloniaOneDragonSettingChoices
{
    /// <summary>
    /// The mission type of the automatic secret realm; it allows the selection of automatic combos just like independent automatic battles.
    /// </summary>
    private static readonly string DomainTaskType = PuloniaSoloTaskExecutor.ToTaskType(AutoDomainTask.TaskId);

    /// <summary>
    /// Auto-Leyline quest type; only Auto-Leyline countries use the Leyline country list.
    /// </summary>
    private static readonly string LeyLineTaskType = PuloniaSoloTaskExecutor.ToTaskType(AutoLeyLineOutcropTask.TaskId);

    /// <summary>Add display options for secret realms and bosses, mark special selectors for battle strategies and alternative secret realms, and expand combat objects. </summary>
    internal static JObject Decorate(string name, JObject schema, JToken? value, string taskType)
    {
        var result = (JObject)schema.DeepClone();
        var key = System.Text.Json.JsonNamingPolicy.SnakeCaseLower.ConvertName(name);
        // Only the interface Schema is decorated, the execution contract remains a closed, nested resin_usage object.
        if (key == "resin_usage" && ResinUsageViewModelSupport.GetTask(taskType) is not null)
        {
            result["x-resin-usage"] = taskType;
            return result;
        }
        if (key is "strategy_name" or "combat_strategy_path")
        {
            result.Remove("enum");
            result["x-combat-strategy-kinds"] = (int)(taskType == DomainTaskType
                || taskType == PuloniaSoloTaskExecutor.ToTaskType(AutoFightEntryTask.TaskId)
                ? CombatStrategyKind.All : CombatStrategyKind.WithoutCombo);
        }
        // The alternative secrets are consistent with the automatic secrets settings page, using the secrets selection box grouped by country, and only real secrets are listed.
        // The migration activity secret realm of the physical strength plan also uses the secret realm selection box, only the corresponding types are listed, and there is a source single option of "Follow the training plan / designated secret realm"; the tag value is an option list type.
        var domainPicker = key switch
        {
            "training_guide_fallback_domain_name" => TrainingGuideDomainOptions.FallbackPicker,
            "material_overflow_domain_name" => TrainingGuideDomainOptions.MaterialOverflowPicker,
            "blessing_overflow_domain_name" => TrainingGuideDomainOptions.BlessingOverflowPicker,
            _ => null
        };
        if (domainPicker is not null)
        {
            result.Remove("enum");
            result["x-domain-picker"] = domainPicker;
        }
        string[]? choices = key switch
        {
            "domain_name" => ["", .. MapLazyAssets.Get().DomainNameList],
            "training_guide_fallback_sunday_selected_value" => ["", "1", "2", "3"],
            "boss_name" => ["", .. AutoBossData.SupportedBossNames],
            "country" when taskType == LeyLineTaskType => [.. TaskSettingsPageViewModel.LeyLineOutcropCountryList],
            "ley_line_outcrop_type" => ["flower of revelation", "Hidden gold flower"],
            // The combat strategy uses independent field form, and the directory is scanned by the selection control.
            "sunday_selected_value" => ["", "1", "2", "3"],
            "max_artifact_star" => ["1", "2", "3", "4"],
            _ => null
        };
        if (choices is not null)
        {
            // Temporarily unavailable options for external imports are still displayed, and users can proactively select alternatives.
            result["enum"] = new JArray(choices.Concat(value?.Type == JTokenType.String ? [value.Value<string>()!] : Array.Empty<string>()).Distinct());
        }
        result["description"] = key switch
        {
            "domain_name" => "Select the secret realm you want to farm.",
            "boss_name" => "Choose a leader to defeat.",
            "country" => "Select the country to which the mission will go.",
            "party_name" or "team_name" or "team" or "fight_team_name" => "Fill in the name of the team in the game. If left blank, use the current team.",
            "strategy_name" or "combat_strategy_path" => "Select the combat strategy to use for the current mission.",
            "boss_num" => "Select the boss number (1-3) in the Netherworld battle.",
            "fight_config" or "finish_detect_config" => "Expand and set the combat and end detection methods of the current mission.",
            "training_guide_run_preference" => "0: Draw an appropriate amount and rely on synthetic talent income to replenish materials; 1: Fully draw until the needs of the development plan are met.",
            "training_guide_crafting_bonus_reserve_percent" => "The proportion reserved for synthesizing additional income when brushing appropriately, ranging from 0–20.",
            "training_guide_reward_recognition_enabled" => "Identify rewards and update inventory after each round to reduce multiple brushing; requires 1920×1080 resolution.",
            "training_guide_reward_failure_budget_enabled" => "If the reward recognition fails, it will continue based on the first estimated budget, and if the recognition fails when it is closed, it will end.",
            "training_guide_low_ar_adaptation_enabled" => "When the adventure level is low, check whether the entrance is unlocked and automatically reduce the difficulty.",
            "training_guide_fallback_domain_name" => "After all development requirements are met, use the remaining resin to obtain the secret realm; leave it blank to keep the remaining resin.",
            "training_guide_fallback_sunday_selected_value" => "The reward serial number for the optional secret realm to be collected on Sunday or when it is fully opened for a limited time.",
            // The source description of the moving secret realm changes with the single option, see PuloniaOneDragonParameterFieldViewModel.DomainSourceDescription
            "material_overflow_domain_name" => "During the transfer period, you can use the essence to receive double the amount of the day.",
            "blessing_overflow_domain_name" => "During the consecration period, use the essence to receive double the amount of the day.",
            _ => result.Value<string>("description") ?? "Unmodified settings continue to use the values ​​from the parameter source."
        };
        if (value is JObject values && key != "settings")
        {
            var properties = result["properties"] as JObject ?? new JObject(values.Properties()
                .Select(p => new JProperty(p.Name, InferSchema(p.Value))));
            result["properties"] = new JObject(properties.Properties().Select(p => new JProperty(p.Name,
                Decorate(p.Name, (JObject)p.Value, values[p.Name], taskType))));
        }
        return result;
    }

    /// <summary>Only values ​​and no additional parameters of object sub-Schema, create display fields based on existing JSON types. </summary>
    private static JObject InferSchema(JToken value) => new()
    {
        ["type"] = value.Type switch
        {
            JTokenType.Boolean => "boolean", JTokenType.Integer => "integer", JTokenType.Float => "number",
            JTokenType.Object => "object", JTokenType.Array => "array", JTokenType.Null => new JArray("string", "null"), _ => "string"
        }
    };

    // The strategy catalog is loaded on demand by CombatStrategyCatalog / CombatStrategyPicker.
}
