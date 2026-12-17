using System;
using System.Collections.Generic;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// The Chinese display names of task parameters and result fields are shared by the parameter editor, one-stop setting card and run history.
/// The key is a snake-shaped parameter name; unregistered fields return stable field names as they are, which is convenient for troubleshooting extended executor data.
/// </summary>
public static class PuloniaTaskFieldNames
{
    /// <summary>
    /// Mapping of field names to Chinese display names; initialized using the Add form, repeated registration will fail directly on first use.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> Names = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        // 1. Common parameters for independent tasks
        { "resin_usage", "Resin usage" },
        { "domain_name", "Domain" }, { "boss_name", "leader" },
        { "strategy_name", "battle strategy name" }, { "combat_strategy_path", "battle strategy" },
        { "team_name", "Team name" }, { "team", "Party" }, { "fight_team_name", "Party" },
        { "revive_retry_count", "Number of death retries" }, { "timeout", "Combat timeout (seconds)" },
        { "boss_num", "Netherworld leader serial number" },
        { "one_dragon_mode", "Leyline flower one-stop mode" }, { "max_artifact_star", "Decompose the maximum star rating" },
        { "auto_artifact_salvage", "Decompose the holy relic after the end" }, { "reward_recognition_enabled", "Recognize rewards" },
        { "sunday_selected_value", "Sunday reward serial number" }, { "ley_line_outcrop_type", "Ley Line Blossom Type" },
        { "fight_config", "Combat settings" }, { "return_to_statue_after_each_round", "Return to the idol at the end of each round" },
        { "friendship_team", "Favorable team" },
        { "scan_drops_after_reward_enabled", "Scan the dropped items after claiming the prize" },
        { "scan_drops_after_reward_seconds", "Scanning time for dropped objects (seconds)" }, { "fight_end_delay", "Wait after combat ends (seconds)" },
        { "short_movement", "short distance movement" }, { "walk_to_f", "Get closer to interaction" }, { "left_right_move_times", "Number of moves left and right" },
        { "auto_eat", "Auto Consume" }, { "min_resin_to_keep", "Retain original resin after synthesis" },
        { "teleport_type", "How to enter the pot" }, { "secret_treasure_objects", "Dongtianbaobao purchase" },
        { "wood_round_num", "Number of logging rounds" }, { "wood_daily_max_count", "Daily logging limit" },
        { "whole_process_timeout_seconds", "Phishing process timeout (seconds)" }, { "throw_rod_time_out_timeout_seconds", "Rod throwing timeout (seconds)" },
        { "fishing_time_policy", "fishing period" }, { "save_screenshot_on_key_tick", "Save screenshots of key fishing steps" },
        { "star", "The highest star rating for holy relics" }, { "java_script", "Break down the screening script" }, { "artifact_set_filter", "Holy Relic Set Filter" },
        { "max_num_to_check", "Maximum number of checks" }, { "recognition_failure_policy", "What to do when recognition fails" },
        { "codes", "Redemption code list" }, { "target_items", "material target" }, { "craft_count", "Specify the number of composite copies" },

        // 1.1 Automatic secret realm improvement guide settings
        { "training_guide_calculate_runs_enabled", "Calculate the number of times according to the development plan" },
        { "training_guide_run_preference", "Develop a brushing preference" },
        { "training_guide_crafting_bonus_reserve_percent", "Synthetic revenue reservation (%)" },
        { "training_guide_reward_recognition_enabled", "Update the development inventory according to the award results" },
        { "training_guide_reward_failure_budget_enabled", "Continue with fixed budget when reward recognition fails" },
        { "training_guide_diagnostics_enabled", "Keep diagnostic records" },
        { "training_guide_low_ar_adaptation_enabled", "Low adventure level adaptation" },
        { "training_guide_fallback_domain_name", "Alternative secret realm" },
        { "training_guide_fallback_sunday_selected_value", "Alternative Secret Realm Sunday Reward Serial Number" },
        { "material_overflow_domain_name", "Materials move into the secret realm" }, { "blessing_overflow_domain_name", "Consecrated Yiyong Secret Realm" },
        { "training_targets_json", "Custom training goals" },

        // 1.2 Physical plan parameters and results
        { "max_resin", "Physical usage (0 for all)" }, { "craft_condensed_first", "Prioritize synthesis of concentrated resin" },
        { "event_priority", "Prioritize content activities" }, { "event_strict_resin", "Strictly using 60 resin" },
        { "dire_prestige_target", "Dangerous battle honor target (0 means no limit)" },
        { "domain", "Auto Domain" }, { "boss", "Auto Boss Hunt" },
        { "stygian", "Auto Stygian Onslaught" }, { "ley_line", "Auto Ley Line Blossom" }, { "craft", "Synthetic concentrated resin" },
        { "budget", "physical budget" }, { "steps", "Execution steps" },

        // 2. Combat and end detection sub-settings (one-stop setting card to expand the combat object)
        { "team_names", "fighting team" }, { "fight_finish_detect_enabled", "Detection battle is over" },
        { "finish_detect_config", "End of battle detection" }, { "action_scheduler_by_cd", "Scheduling actions by cooling" },
        { "only_pick_elite_drops_mode", "Elite drop pickup mode" }, { "pick_drops_after_fight_enabled", "Pick up dropped items after combat" },
        { "pick_drops_after_fight_seconds", "Pickup time after combat (seconds)" }, { "fast_check_enabled", "Quickly end the test" },
        { "rotate_find_enemy_enabled", "Spin to find enemies" }, { "fast_check_params", "Quickly detect parameters" },
        { "check_after_switch_avatar", "Detect after switching roles" }, { "check_end_delay", "end detection delay" },
        { "before_detect_delay", "Delay before detection" }, { "rotary_factor", "Rotation range" },
        { "is_first_check", "first detection" }, { "check_before_burst", "Detect before casting elemental burst" },
        { "skip_fight_end_check_when_enemy_visible", "Skip end detection when enemy is visible" },
        { "block_check_before_battle_seconds", "Suspend detection after combat starts (seconds)" },
        { "paimon_end_check_enabled", "Paimon icon assisted end detection" }, { "paimon_end_check_delay", "Paimon Detection Delay (s)" },
        { "battle_threshold_for_loot", "Number of battles before picking up" }, { "kazuha_pickup_enabled", "Manyo assisted pickup" },
        { "qin_double_pick_up", "Piano secondary pickup" }, { "guardian_avatar", "protective role" },
        { "guardian_combat_skip", "Protect character to skip combat" }, { "guardian_avatar_hold", "Protect character long press skill" },
        { "burst_enabled", "Use elemental burst" }, { "kazuha_party_name", "Manyo pickup team" },
        { "swimming_enabled", "swimming aid" }, { "exp_based_pickup_enabled", "Identify pickups based on experience" },
        { "enable_combat_targeting", "Battle target locked" }, { "lock_lost_wait_time", "Target lost wait (seconds)" },
        { "seek_enemy_enabled", "Spin to find enemies" }, { "seek_enemy_interval_seconds", "Enemy Search Interval (s)" },
        { "seek_enemy_rotary_factor", "Enemy seeking rotation range" }, { "targeting_detection_interval", "Enemy Search Interval (ms)" },
        { "damage_number_recognition_mode", "Injury number identification method" }, { "draw_recognition_results", "Display recognition result border" },

        // 3. Map tracking, JS and host settings for recording and playback
        { "settings", "JS script settings" }, { "party_name", "Team name" }, { "skip_party_switch", "Skip team switching" },
        { "auto_pick_enabled", "Auto Pickup" }, { "auto_fight_enabled", "Auto Combat" }, { "auto_skip_enabled", "Automatically skip plot" },
        { "with_delay", "Press record delay playback" }, { "country", "Nation" },

        // 4. Shell and in-process C# parameters
        { "file_name", "program or command" }, { "arguments", "Parameter list" }, { "working_directory", "working directory" },
        { "operation", "C# operation name" }, { "values", "Calculation input" }, { "delay_milliseconds", "Delay (milliseconds)" },
        { "units", "Quota unit" }, { "event_key", "event key" }, { "occurred_at", "incident time" },
        { "report_twice", "Repeat event reporting (for acceptance)" },

        // 5. Running records and route CD result fields (the time field is displayed according to local time)
        { "resource_version", "Execute resource version" }, { "run_id", "Run ID" },
        { "route_cd", "Route CD configuration" }, { "route_material", "Identified material or category" },
        { "route_rule", "This CD rules" }, { "route_rule_source", "Basis for rules" },
        { "route_last_success_at", "last successful time" }, { "route_next_eligible_at", "Next execution time" },
        { "route_basis", "Collection completion basis" }
    };

    /// <summary>
    /// Returns the Chinese display name of the field; unregistered fields return the incoming field name as is.
    /// </summary>
    /// <param name="key">Snake field name; the caller is responsible for converting camelCase or Pascal naming to snake name first. </param>
    public static string GetDisplayName(string key) => Names.TryGetValue(key, out var name) ? name : key;
}
