using System;
using System.Collections.Generic;
using System.Linq;
using BetterGenshinImpact.Pulonia.Models;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// Shared settings directory: all setting items registered by the code, not persisted. The first host settings covering map tracking, JS and Shell,
/// The value type and default value are taken from the Schema and default value of the host parameter, ensuring that "unset" is consistent with the capability default value.
/// </summary>
public static class PuloniaSettingCatalog
{
    /// <summary>Team and character categories. </summary>
    public const string PartyCategory = "party";

    /// <summary>Combat category. </summary>
    public const string FightCategory = "fight";

    /// <summary>End of battle detection category. </summary>
    public const string FightEndCategory = "fight_end";

    /// <summary>Visual recognition category in combat. </summary>
    public const string FightVisionCategory = "fight_vision";

    /// <summary>Pick up category. </summary>
    public const string PickupCategory = "pickup";

    /// <summary>Walking category. </summary>
    public const string TravelCategory = "travel";

    /// <summary> Rush category. </summary>
    public const string HurryCategory = "hurry";

    /// <summary>Food category. </summary>
    public const string EatCategory = "eat";

    /// <summary>Route CD category; setting item ID is <c>route.cooldown</c>. </summary>
    public const string RouteCategory = "route";

    /// <summary>Shell category. </summary>
    public const string ShellCategory = "shell";

    /// <summary>Recording and playback category. </summary>
    public const string KeyMouseCategory = "keymouse";

    /// <summary>Route CD setting item ID. </summary>
    public const string RouteCooldownKey = "route.cooldown";

    /// <summary>Conditional team selection setting item ID. </summary>
    public const string PartySourceKey = "party.source";

    /// <summary>The host setting category shared by map tracking and JS. </summary>
    public static readonly string[] HostCategories =
        [PartyCategory, FightCategory, FightEndCategory, FightVisionCategory, PickupCategory, TravelCategory, HurryCategory, EatCategory];

    /// <summary>All categories, arranged in editor order. </summary>
    public static IReadOnlyList<PuloniaSettingCategory> Categories { get; } =
    [
        new(PartyCategory, "Teams and roles", 10),
        new(FightCategory, "fighting", 20),
        new(FightEndCategory, "End of battle detection", 30),
        new(FightVisionCategory, "Visual recognition in combat", 40),
        new(PickupCategory, "pick up", 50),
        new(TravelCategory, "walk", 60),
        new(HurryCategory, "On the way", 70),
        new(EatCategory, "food", 80),
        new(RouteCategory, "Route CD", 90),
        new(KeyMouseCategory, "Recording Playback", 95),
        new(ShellCategory, "Shell", 100)
    ];

    /// <summary>Host parameter Schema: map tracking public parameters plus route CD; JS uses the part except route CD. </summary>
    private static readonly JObject HostSchema = CreateHostSchema();

    /// <summary>The default value of host parameters is the same as the default value of map tracking capability. </summary>
    private static readonly JObject HostDefaults = PuloniaTaskCommonSettings.CreateDefaults("pathing");

    /// <summary>Shell host parameter Schema. </summary>
    private static readonly JObject ShellSchema = PuloniaTaskCommonSettings.CreateSchemaProperties("shell");

    /// <summary>Shell host parameter default value. </summary>
    private static readonly JObject ShellDefaults = PuloniaTaskCommonSettings.CreateDefaults("shell");

    /// <summary>Recording and playback parameter schema, consistent with the recording and playback capability description. </summary>
    private static readonly JObject KeyMouseSchema = new() { ["with_delay"] = new JObject { ["type"] = "boolean" } };

    /// <summary>The default value of recording and playback parameters is consistent with the description of recording and playback capabilities. </summary>
    private static readonly JObject KeyMouseDefaults = new() { ["with_delay"] = false };

    /// <summary>Intra-category sort count, used only during static initialization. </summary>
    private static readonly Dictionary<string, int> OrderCounters = new(StringComparer.Ordinal);

    /// <summary>All setting items are arranged by category and order within the category. </summary>
    public static IReadOnlyList<PuloniaSettingDefinition> Definitions { get; } = CreateDefinitions();

    /// <summary>Setting items indexed by ID. </summary>
    private static readonly IReadOnlyDictionary<string, PuloniaSettingDefinition> ByKey =
        Definitions.ToDictionary(item => item.Key, StringComparer.Ordinal);

    /// <summary>Find the setting item. </summary>
    public static bool TryGet(string key, out PuloniaSettingDefinition definition)
        => ByKey.TryGetValue(key, out definition!);

    /// <summary>Get the setting item and throw an exception if it does not exist. </summary>
    public static PuloniaSettingDefinition Get(string key)
        => ByKey.TryGetValue(key, out var definition)
            ? definition
            : throw new KeyNotFoundException("Unknown shared settings:" + key);

    /// <summary>Get the category. </summary>
    public static PuloniaSettingCategory GetCategory(string id) => Categories.First(item => item.Id == id);

    /// <summary>
    /// Generate bindings for host capabilities: All settings in the selected category are mapped to their respective parameter paths.
    /// </summary>
    /// <param name="categories">Category of ability use. </param>
    public static IReadOnlyDictionary<string, string> CreateBindings(params string[] categories)
        => Definitions.Where(item => categories.Contains(item.Category))
            .ToDictionary(item => item.Key, item => item.ParameterPath, StringComparer.Ordinal);

    /// <summary>
    /// Determine whether all conditions of the setting items are met.
    /// </summary>
    /// <param name="conditions">Condition list. </param>
    /// <param name="valueOf">Get the effective value of the setting item. </param>
    public static bool Evaluate(IReadOnlyList<PuloniaSettingCondition> conditions, Func<string, JToken?> valueOf)
        => conditions.All(condition =>
        {
            var value = valueOf(condition.Key) ?? JValue.CreateNull();
            var contained = condition.Values.Any(item => JToken.DeepEquals(item, value));
            return condition.Negate ? !contained : contained;
        });

    /// <summary>Create all setting items; the order is the display order in the editor. </summary>
    private static List<PuloniaSettingDefinition> CreateDefinitions()
    {
        var avatarChoices = new List<PuloniaSettingChoice>
        {
            new("", "Not specified"), new("1", "Position 1"), new("2", "Position 2"), new("3", "Position 3"), new("4", "Position 4")
        };
        var fixedParty = new[] { When(PartySourceKey, "fixed") };
        const string conditionReason = "Determined by map tracking condition configuration";
        var hasGuardian = new[] { When(PartySourceKey, "fixed"), Unless("party.guardian_avatar_index", "") };
        var fightGuardian = new[] { Unless("fight.guardian_avatar", "") };
        var finishDetect = new[] { When("fight_end.enabled", true) };
        var rotate = new[] { When("fight_end.enabled", true), When("fight_end.rotate_find_enemy_enabled", true) };
        var hurry = new[] { Unless("hurry.avatar", "") };
        var mavuika = new[] { When("hurry.avatar", "automatic", "Mavica") };
        var jumpFly = new[] { When("hurry.avatar", "automatic", "Mavica"), When("hurry.mwk_jump_fly_enabled", true) };
        return
        [
            // Teams and roles
            Define(PartyCategory, "source", PuloniaTaskCommonSettings.PartySourceParameter, "Source of team and character slots",
                "Use the following settings: execute according to the filled-in team and role positions; configure according to map tracking conditions: automatically select the team, walking position and survival position according to the condition configuration, and the other settings will not be affected.",
                choices: [new("fixed", "Use settings below"), new("condition", "Configure according to map tracking conditions")]),
            Define(PartyCategory, "party_name", "party_name", "Team to switch to",
                "The team name is manually set in the game. If it is empty, it will not be switched.", enabledWhen: fixedParty, disabledReason: conditionReason),
            Define(PartyCategory, "skip_party_switch", "skip_party_switch", "Skip team switching",
                "After opening, the team will not be switched and the current team will be used directly for execution."),
            Define(PartyCategory, "visit_statue_before_switch", "is_visit_statue_before_switch_party", "Go to the statue before switching teams",
                "Switch teams at the Seven-Heaven Statue to avoid switching failures caused by abnormal conditions.", enabledWhen: fixedParty, disabledReason: conditionReason),
            Define(PartyCategory, "main_avatar_index", "main_avatar_index", "walking position",
                "The number of the main walking character in the team; it is recommended to be the same as the survival position. There is no need to configure it if there are no special requirements.",
                choices: avatarChoices, enabledWhen: fixedParty, disabledReason: conditionReason),
            Define(PartyCategory, "guardian_avatar_index", "guardian_avatar_index", "Survival bit",
                "The number of the character in the team who opens the shield or restores blood. We recommend Qi Liangliang and Laila.",
                choices: avatarChoices, enabledWhen: fixedParty, disabledReason: conditionReason),
            Define(PartyCategory, "guardian_skill_interval", "guardian_elemental_skill_second_interval", "Survival position combat skill interval",
                "The interval between releasing elemental combat skills in the survival position can be slightly larger than the actual skill CD.", unit: "Second", visibleWhen: hasGuardian),
            Define(PartyCategory, "guardian_skill_long_press", "guardian_elemental_skill_long_press", "Long press combat skills in survival position",
                "Zhongli can press and hold to open a shield, Qiliangliang can press and hold to turn into a cat, etc.", visibleWhen: hasGuardian),

            // fighting
            Define(FightCategory, "strategy_name", "auto_fight_config.StrategyName", "battle strategy",
                editor: PuloniaSettingEditorKind.CombatStrategy),
            Define(FightCategory, "timeout", "auto_fight_config.Timeout", "Combat timeout", "The battle will automatically stop after the time is reached.", unit: "Second"),
            Define(FightCategory, "action_scheduler_by_cd", "auto_fight_config.ActionSchedulerByCd", "Press skill CD to skip the move",
                "When the elemental combat skill CD is not over, this person will be skipped from attacking. Fill in the person's name or 'name, seconds', separate multiple items with semicolons, for example: Baizhu; Zhongli, 12;"),
            Define(FightCategory, "swimming_enabled", "auto_fight_config.SwimmingEnabled", "swimming detection",
                "If you enter swimming during the battle, go back to the battle node first. If you fail, go to the Seven Heavens Statue."),
            Define(FightCategory, "team_names", "auto_fight_config.TeamNames", "Force assigned team roles",
                "Without identifying the team, fight directly according to the filled-in character names, separated by English commas.", advanced: true),
            Define(FightCategory, "guardian_avatar", "auto_fight_config.GuardianAvatar", "Prioritize the release of skills in the shield position",
                "During the battle, the skills of the character at that position are detected in real time and released first. Select 'Don't Specify' to turn it off.", advanced: true, choices: avatarChoices),
            Define(FightCategory, "guardian_combat_skip", "auto_fight_config.GuardianCombatSkip", "Shield breast position automatically released E",
                "Disable the character's combat strategy and instead automatically release elemental combat skills.", advanced: true, visibleWhen: fightGuardian),
            Define(FightCategory, "burst_enabled", "auto_fight_config.BurstEnabled", "Shield breast position automatically released Q",
                "Disables the character's combat strategy and automatically releases elemental bursts instead.", advanced: true, visibleWhen: fightGuardian),
            Define(FightCategory, "guardian_avatar_hold", "auto_fight_config.GuardianAvatarHold", "Shield breast position long press combat technique",
                "Short press to turn off, long press to turn on.", advanced: true, visibleWhen: fightGuardian),

            // End of battle detection
            Define(FightEndCategory, "enabled", "auto_fight_config.FightFinishDetectEnabled", "Auto Detect Combat End",
                "Stops auto-battle when it detects that the battle has ended."),
            Define(FightEndCategory, "fast_check_enabled", "auto_fight_config.FinishDetectConfig.FastCheckEnabled", "Trigger end checks faster",
                "After completing a round of actions, an end-of-combat check is triggered when conditions are met.", visibleWhen: finishDetect),
            Define(FightEndCategory, "fast_check_params", "auto_fight_config.FinishDetectConfig.FastCheckParams", "Quickly check parameters",
                "Fill in the seconds to trigger the check if the time since the last check exceeds this time. Fill in the name to trigger the check after the character's action; separate multiple items with semicolons, such as 5; Bai Shu;",
                advanced: true, visibleWhen: [When("fight_end.enabled", true), When("fight_end.fast_check_enabled", true)]),
            Define(FightEndCategory, "rotate_find_enemy_enabled", "auto_fight_config.FinishDetectConfig.RotateFindEnemyEnabled", "Rotate to Find Enemies",
                "(Experimental) Detect the enemy before checking the end of the battle to determine whether it needs to be approached or rotated to find it; mutually exclusive with 'Skip the end check when the enemy is visible'.", visibleWhen: finishDetect),
            Define(FightEndCategory, "rotary_factor", "auto_fight_config.FinishDetectConfig.RotaryFactor", "Rotation speed",
                "1-13, the bigger it is, the faster it is. It is recommended to rotate about 360° in a single time.", advanced: true, visibleWhen: rotate),
            Define(FightEndCategory, "check_before_burst", "auto_fight_config.FinishDetectConfig.CheckBeforeBurst", "Q pre-check",
                "Check whether the battle is over before releasing Elemental Burst.", advanced: true, visibleWhen: rotate),
            Define(FightEndCategory, "is_first_check", "auto_fight_config.FinishDetectConfig.IsFirstCheck", "Try Facing Enemies",
                "Look for the enemy when you start a battle, and try to face the enemy during the battle.", advanced: true, visibleWhen: rotate),
            Define(FightEndCategory, "skip_check_when_enemy_visible", "auto_fight_config.FinishDetectConfig.SkipFightEndCheckWhenEnemyVisible",
                "Skip end check when enemy is visible", "Skip end-of-combat check when enemy health bar is detected; mutually exclusive with 'Rotate to find enemy location'.",
                advanced: true, visibleWhen: finishDetect),
            Define(FightEndCategory, "check_after_switch_avatar", "auto_fight_config.FinishDetectConfig.CheckAfterSwitchAvatar", "Check after cutting the person",
                "Check the end of the battle immediately after cutting someone, without waiting for the previous action to shake; currently only the JSON strategy is in effect.", advanced: true, visibleWhen: finishDetect),
            Define(FightEndCategory, "block_check_seconds", "auto_fight_config.FinishDetectConfig.BlockCheckBeforeBattleSeconds", "After the start of the war, the blockade ends and the inspection",
                "The end check within this period after the start of the battle is directly regarded as not over, and 0 means no blocking.", advanced: true, unit: "Second", visibleWhen: finishDetect),
            Define(FightEndCategory, "paimon_check_enabled", "auto_fight_config.FinishDetectConfig.PaimonEndCheckEnabled", "Paimon Assist Detection",
                "When Paimon's avatar is visible after pressing L, the battle end detection will be skipped early.", visibleWhen: finishDetect),
            Define(FightEndCategory, "paimon_check_delay", "auto_fight_config.FinishDetectConfig.PaimonEndCheckDelay", "Paimon detection delay",
                "Press L and wait for this time before detecting the Paimon avatar.", advanced: true, unit: "Second",
                visibleWhen: [When("fight_end.enabled", true), When("fight_end.paimon_check_enabled", true)]),
            Define(FightEndCategory, "check_end_delay", "auto_fight_config.FinishDetectConfig.CheckEndDelay", "Delay before checking",
                "Wait before triggering the end check to ensure that the action is completed after shaking; it can be specified individually for the character, such as 0.4; Zhongli, 1.5", advanced: true, visibleWhen: finishDetect),
            Define(FightEndCategory, "before_detect_delay", "auto_fight_config.FinishDetectConfig.BeforeDetectDelay", "Check delay after key press",
                "Check the delay of the color block on the screen after pressing to switch teams; when the battle cannot be ended, it can be increased appropriately, such as 0.75, but not so high that it actually opens the team interface.",
                advanced: true, unit: "Second", visibleWhen: finishDetect),

            // Visual recognition in combat
            Define(FightVisionCategory, "combat_targeting", "auto_fight_config.EnableCombatTargeting", "Keep Searching for Enemies in Combat",
                "During combat, continue to try to face the enemy when circumstances allow.", advanced: true),
            Define(FightVisionCategory, "lock_lost_wait_time", "auto_fight_config.LockLostWaitTime", "Unlock waiting time",
                "When the enemy is invisible, wait for this time and then start rotating to search for the enemy.", advanced: true, unit: "Second"),
            Define(FightVisionCategory, "targeting_interval", "auto_fight_config.TargetingDetectionInterval", "enemy detection interval",
                advanced: true, unit: "millisecond"),
            Define(FightVisionCategory, "damage_number_mode", "auto_fight_config.DamageNumberRecognitionMode", "Injury number identification method",
                "When the health bar is invisible or the position of the health bar is fixed, damage numbers are used to assist in locating the enemy.", advanced: true,
                choices: [new(0, "Disable"), new(1, "OCR recognition"), new(2, "Color Recognition")]),
            Define(FightVisionCategory, "draw_results", "auto_fight_config.DrawRecognitionResults", "Plot recognition results",
                "Display the border of recognition results such as health bars, damage numbers, etc. on the mask window.", advanced: true),

            // pick up
            Define(PickupCategory, "auto_pick", "auto_pick_enabled", "Auto Pickup", "Pick up items dropped and collected along the route."),
            Define(PickupCategory, "after_fight_scan", "auto_fight_config.PickDropsAfterFightEnabled", "Scanning the drop beam after battle",
                "After the battle, rotate the camera to look for the dropped light beam and get close to it (used when Manyo and Qin are not available)."),
            Define(PickupCategory, "after_fight_scan_seconds", "auto_fight_config.PickDropsAfterFightSeconds", "Maximum light beam scanning time",
                unit: "Second", visibleWhen: [When("pickup.after_fight_scan", true)]),
            Define(PickupCategory, "kazuha", "auto_fight_config.KazuhaPickupEnabled", "Manyo or Koto gathering materials",
                "After the battle, Manyo or Qin press and hold elemental combat skills to gather materials."),
            Define(PickupCategory, "kazuha_party_name", "auto_fight_config.KazuhaPartyName", "Manyo pickup team",
                "If there is no Manyo in the team, switch to this team to pick up. If it is empty, it will not switch.", visibleWhen: [When("pickup.kazuha", true)]),
            Define(PickupCategory, "qin_double", "auto_fight_config.QinDoublePickUp", "Secondary Pickup",
                "If you pick it up again when it is empty for the first time, it will be forced to pick it up even if Manyo has just used the skill.", advanced: true),
            Define(PickupCategory, "exp_based", "auto_fight_config.ExpBasedPickupEnabled", "Determine whether to pick up based on experience value",
                "Skip post-battle pickup when no elite monster experience icon is detected.", advanced: true),
            Define(PickupCategory, "battle_threshold", "auto_fight_config.BattleThresholdForLoot", "Pickup Combat Count Threshold",
                "When the number of battles is less than this value, post-battle pickup will not be performed. It will only take effect if it is not less than 2; leaving it blank means no limit.", advanced: true),
            Define(PickupCategory, "only_elite_mode", "auto_fight_config.OnlyPickEliteDropsMode", "Only pick up drops from elites",
                "Requires routes marked with monster types; non-elite points handle pickups as selected.",
                choices: [new("Closed", "Close"), new("AllowAutoPickupForNonElite", "Non-elites are allowed to pick up automatically"),
                    new("DisableAutoPickupForNonElite", "Non-elites turn off automatic pickup")]),

            // walk
            Define(TravelCategory, "auto_run", "auto_run_enabled", "Auto sprint"),
            Define(TravelCategory, "auto_skip", "auto_skip_enabled", "Automatically skip plot", "Automatically exit when accidentally entering the plot while walking."),
            Define(TravelCategory, "gadget_interval", "use_gadget_interval_ms", "Interval between use of small props",
                "Small props are automatically used during movement, 0 means not used.", unit: "millisecond"),
            Define(TravelCategory, "recover_timing", "recover_timing", "Low HP Recovery Timing",
                choices: [new(0, "any waypoint"), new(1, "Only at teleport point"), new(2, "No reply")]),

            // On the way
            Define(HurryCategory, "avatar", "hurry_on_avatar", "Traversal Character",
                "When 'Auto' is selected, the walking position will be used first. If it is not supported, other supported characters in the team will be tried.",
                choices: [new("", "Not in a hurry"), new("automatic", "automatic"), new("Mavica", "Mavica"), new("Xianyun", "Xianyun"), new("sandonie", "sandonie"),
                    new("Chaska", "Chaska"), new("wanderer", "wanderer"), new("ifa", "ifa"), new("Xinonen", "Xinonen"),
                    new("Falga", "Falga"), new("night orchid", "night orchid")]),
            Define(HurryCategory, "travel_mode", "travel_mode", "Traversal Mode", "Accurate approach is suitable for gathering, slowing down between nodes; continuous driving is suitable for hoeing.",
                choices: [new("Accurate approach", "Accurate approach"), new("Continuously rushing", "Continuously rushing")], visibleWhen: hurry),
            Define(HurryCategory, "distance", "distance", "Traversal Enable Distance", "When the node distance is greater than this value, the rush skill is enabled, and 0 is turned off.",
                unit: "rice", visibleWhen: hurry),
            Define(HurryCategory, "approach_stop_distance", "approach_stop_distance", "Approach Stop Distance",
                "The distance before reaching the node to start decelerating, getting off the vehicle or cutting off people cannot be greater than the rush activation distance.", unit: "rice", visibleWhen: hurry),
            Define(HurryCategory, "switch_to_walk", "switch_to_walk_enabled", "Switch to Walker When Nearby", visibleWhen: hurry),
            Define(HurryCategory, "frame_interval", "hurry_on_frame_interval", "rush frame interval",
                "When the equipment performance is sufficient, it can be appropriately reduced to improve stability. The effective range is 1-150.", advanced: true, unit: "millisecond", visibleWhen: hurry),
            Define(HurryCategory, "mwk_jump_fly_enabled", "mwk_jump_fly_enabled", "Jump and fly on your way", visibleWhen: mavuika),
            Define(HurryCategory, "mwk_jump_fly_distance", "mwk_jump_fly_distance", "Jump-Fly Enable Distance",
                "When the node distance is greater than this value, jumping is enabled, and it needs to be greater than the rush enable distance.", unit: "rice", visibleWhen: jumpFly),
            Define(HurryCategory, "mwk_jump_fly_interval", "mwk_jump_fly_interval_seconds", "Jump or jump interval",
                "Xianyun actually uses half the value.", unit: "Second", visibleWhen: [When("hurry.avatar", "automatic", "Mavica", "Xianyun")]),
            Define(HurryCategory, "mwk_sprint_count", "mwk_jump_fly_sprint_count", "Extra Sprints Before Jump-Fly",
                "6 lives Mavica is optional. The first few jumps after getting into the car will be changed to sprint jumps. 3 times are recommended; 0 means not to use.", visibleWhen: jumpFly),
            Define(HurryCategory, "mwk_disable_sprint", "mwk_disable_sprint_enabled", "Disable sprint while Mavuika is on her Flamestrider",
                "0 Life Mavica can be opened as appropriate to save night soul points.", visibleWhen: mavuika),

            // food
            Define(EatCategory, "auto_eat", "auto_eat_enabled", "Auto Consume", "Automatically use a portable nutrition bag when red blood is detected."),
            Define(EatCategory, "atk_dish", "auto_eat_config.DefaultAtkBoostingDishName", "Default attack type cuisine",
                "For JS to call by food type 1; fill in the name without prefixes such as 'delicious'."),
            Define(EatCategory, "adventurers_dish", "auto_eat_config.DefaultAdventurersDishName", "Default adventure cuisine",
                "For JS to call by food type 2."),
            Define(EatCategory, "def_dish", "auto_eat_config.DefaultDefBoostingDishName", "Default defense cuisine",
                "For JS to call by food type 3."),

            // Route CD
            Define(RouteCategory, "cooldown", PuloniaRouteCooldown.ParameterName, "Route CD",
                "Applicable to map tracking routes for collection, monsters, treasure chests, etc.: Skip routes still in the CD based on the refresh rules identified by the directory.",
                editor: PuloniaSettingEditorKind.RouteCooldown),

            // Recording Playback
            Define(KeyMouseCategory, "with_delay", "with_delay", "Press record delay playback", "When turned on, playback is based on the operating interval during recording; when turned off, playback is continued as quickly as possible."),

            // Shell
            Define(ShellCategory, "disabled", "shell_disabled", "Skip shell tasks", "When enabled, the Shell task is skipped directly."),
            Define(ShellCategory, "timeout_seconds", "shell_timeout_seconds", "Shell timeout",
                "End the process after the time is exceeded, 0 means no time limit; the timeout in the node execution policy is still valid.", unit: "Second"),
            Define(ShellCategory, "no_window", "shell_no_window", "Hide command window"),
            Define(ShellCategory, "output", "shell_output", "Log command output", "When the command is executed successfully and there is output, it is written to the log.")
        ];
    }

    /// <summary>
    /// Define a setting item; the value type and default value are taken from the host parameters, and are inferred by the option and value type when the editing prompt is not specified.
    /// </summary>
    private static PuloniaSettingDefinition Define(string category, string name, string path, string displayName,
        string description = "", bool advanced = false, PuloniaSettingEditorKind? editor = null,
        IReadOnlyList<PuloniaSettingChoice>? choices = null, string? unit = null,
        IReadOnlyList<PuloniaSettingCondition>? visibleWhen = null, IReadOnlyList<PuloniaSettingCondition>? enabledWhen = null,
        string? disabledReason = null)
    {
        var (schemaRoot, defaultsRoot) = category switch
        {
            ShellCategory => (ShellSchema, ShellDefaults),
            KeyMouseCategory => (KeyMouseSchema, KeyMouseDefaults),
            _ => (HostSchema, HostDefaults)
        };
        var schema = FindSchema(schemaRoot, path) ?? throw new InvalidOperationException($"The parameter path {path} of the setting item {category}.{name} does not exist.");
        var defaultValue = FindValue(defaultsRoot, path) ?? throw new InvalidOperationException($"Setting item {category}.{name} is missing a default value.");
        OrderCounters[category] = OrderCounters.GetValueOrDefault(category) + 1;
        return new PuloniaSettingDefinition
        {
            Key = category + "." + name,
            Category = category,
            Order = OrderCounters[category],
            DisplayName = displayName,
            Description = description,
            ParameterPath = path,
            ValueSchema = (JObject)schema.DeepClone(),
            DefaultValue = defaultValue.DeepClone(),
            IsAdvanced = advanced,
            Editor = editor ?? InferEditor(schema, choices),
            Choices = choices ?? [],
            Unit = unit,
            VisibleWhen = visibleWhen ?? [],
            EnabledWhen = enabledWhen ?? [],
            DisabledReason = disabledReason
        };
    }

    /// <summary>Infer editing prompts by option and value type. </summary>
    private static PuloniaSettingEditorKind InferEditor(JObject schema, IReadOnlyList<PuloniaSettingChoice>? choices)
    {
        if (choices is { Count: > 0 })
            return PuloniaSettingEditorKind.Choice;
        var types = schema["type"] is JArray array ? array.Values<string>().ToArray() : [schema.Value<string>("type")];
        return types.Contains("boolean") ? PuloniaSettingEditorKind.Boolean
            : types.Contains("integer") ? PuloniaSettingEditorKind.Integer
            : types.Contains("number") ? PuloniaSettingEditorKind.Number
            : PuloniaSettingEditorKind.Text;
    }

    /// <summary>Find the field Schema along the dotted path: the first segment is in the top-level properties, and subsequent segments are in the properties of the nested object. </summary>
    private static JObject? FindSchema(JObject properties, string path)
    {
        JObject? current = null;
        foreach (var segment in path.Split('.'))
        {
            var scope = current is null ? properties : current["properties"] as JObject;
            current = scope?[segment] as JObject;
            if (current is null)
                return null;
        }
        return current;
    }

    /// <summary>Find the default value along the dotted path. </summary>
    private static JToken? FindValue(JObject root, string path)
    {
        JToken? current = root;
        foreach (var segment in path.Split('.'))
        {
            current = (current as JObject)?[segment];
            if (current is null)
                return null;
        }
        return current;
    }

    /// <summary>Create host parameter Schema. </summary>
    private static JObject CreateHostSchema()
    {
        var properties = PuloniaTaskCommonSettings.CreateSchemaProperties("pathing");
        properties[PuloniaRouteCooldown.ParameterName] = PuloniaRouteCooldown.CreateSchema();
        return properties;
    }

    /// <summary>Condition: The setting item takes one of the given values. </summary>
    private static PuloniaSettingCondition When(string key, params JToken[] values) => new(key, values);

    /// <summary>Condition: The setting item does not take the given value. </summary>
    private static PuloniaSettingCondition Unless(string key, params JToken[] values) => new(key, values, true);
}
