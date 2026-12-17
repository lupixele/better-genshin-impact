using System.Text.Json.Serialization;
using System.Diagnostics.CodeAnalysis;
using BetterGenshinImpact.GameTask.Common.Resin;
using BetterGenshinImpact.GameTask.AutoFight.Strategy;
using System;
using System.Collections.Generic;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.AutoFight;
using BetterGenshinImpact.GameTask.Common.Reward;
using BetterGenshinImpact.GameTask.Model;
using BetterGenshinImpact.Service;

namespace BetterGenshinImpact.GameTask.AutoBoss;

/// <summary>
/// Automatic boss crusade task parameters are used to uniformly transfer configurations for independent tasks, dragons and JS calls.
/// </summary>
public class AutoBossParam : BaseTaskParam
{
    /// <summary>Parameters hold independently of resin settings, with default values ​​derived from mission capabilities. </summary>
    private ResinUsage _resinUsage = ResinCapabilities.Boss.Defaults;

    /// <summary>Unify resin settings; JSON null will fall back to the task default value, and the overall replacement will clear the old fields to be normalized. </summary>
    [AllowNull]
    public ResinUsage ResinUsage
    {
        get => _resinUsage;
        set
        {
            _resinUsage = value ?? ResinCapabilities.Boss.Defaults;
        }
    }


    private const string AutoStrategyName = "Automatic selection based on team";

    /// <summary>
    /// Configure root. Parameter classes are directly new by scripts and interfaces. No creator can pass in the configuration and temporarily read the configuration root (see section 5 of task-context-removal.md)
    /// </summary>
    private static AllConfig Config => ConfigService.Config!;

    private string _strategyName = AutoStrategyName;
    private string _combatStrategyPath = BuildCombatStrategyPath(AutoStrategyName);
    private bool _combatStrategyPathCustomized;

    /// <summary>
    /// The name of the boss that needs to be defeated.
    /// </summary>
    public string BossName { get; set; } = string.Empty;

    /// <summary>
    /// The battle strategy name selected in the UI; updated synchronously when there is no custom strategy path <see cref="CombatStrategyPath"/>.
    /// </summary>
    public string StrategyName
    {
        get => _strategyName;
        set
        {
            _strategyName = string.IsNullOrWhiteSpace(value) ? AutoStrategyName : value;
            if (!_combatStrategyPathCustomized)
            {
                _combatStrategyPath = BuildCombatStrategyPath(_strategyName);
            }
        }
    }

    /// <summary>
    /// The path actually used to parse the auto-combat script. JS can directly set this path to override UI selections.
    /// </summary>
    public string CombatStrategyPath
    {
        get => _combatStrategyPath;
        set
        {
            _combatStrategyPath = value;
            _combatStrategyPathCustomized = !string.IsNullOrWhiteSpace(value);
        }
    }

    /// <summary>
    /// The name of the team that needs to be switched to before the crusade; if it is empty, the current team will be kept.
    /// </summary>
    public string TeamName { get; set; } = string.Empty;

    /// <summary>
    /// Whether to enable the "specified number of crusade" mode; when turned off, farm until the original resin is exhausted.
    /// </summary>
    /// <summary>JS compatible attributes, directly read and write unified resin settings, does not participate in parameter JSON. </summary>
    [JsonIgnore]
    public bool SpecifyRunCount
    {
        get => ResinUsageLegacyMapper.ToBossSpecifyRunCount(ResinUsage);
        set => ResinUsage.Mode = value ? ResinUsageMode.RunCount : ResinUsageMode.Exhaust;
    }

    /// <summary>
    /// The target number of times to successfully claim rewards in the specified mode.
    /// </summary>
    /// <summary>JS compatible attributes, directly read and write unified resin settings, does not participate in parameter JSON. </summary>
    [JsonIgnore]
    public int RunCount
    {
        get => ResinUsage.RunCount;
        set => ResinUsage.RunCount = value;
    }

    /// <summary>
    /// In the specified number of expeditions mode, whether the use of temporary resin is allowed to be replenished when the original resin is insufficient.
    /// </summary>
    /// <summary>JS compatible attributes, directly read and write unified resin settings, does not participate in parameter JSON. </summary>
    [JsonIgnore]
    public bool UseTransientResin
    {
        get => ResinUsage.Allowed.Transient;
        set => ResinUsage.Allowed.Transient = value;
    }

    /// <summary>
    /// In the specified number of expeditions mode, whether the use of fragile resin is allowed to be replenished when the original resin is insufficient.
    /// </summary>
    /// <summary>JS compatible attributes, directly read and write unified resin settings, does not participate in parameter JSON. </summary>
    [JsonIgnore]
    public bool UseFragileResin
    {
        get => ResinUsage.Allowed.Fragile;
        set => ResinUsage.Allowed.Fragile = value;
    }

    /// <summary>
    /// After detecting the death of the character, return to the statue to recover and retry the maximum number of times for the current boss crusade.
    /// </summary>
    public int ReviveRetryCount { get; set; } = 3;

    /// <summary>
    /// After receiving the prize in each round, whether to return to the Seven-Heaven Statue first and then go to the boss again.
    /// </summary>
    public bool ReturnToStatueAfterEachRound { get; set; }

    /// <summary>
    /// Whether to enable reward name recognition. Off by default.
    /// </summary>
    public bool RewardRecognitionEnabled { get; set; }
    
    /// <summary>
    /// Combat timeout
    /// </summary>
    public int Timeout { get; set; } = 240;

    /// <summary>
    /// The automatic battle configuration used for this run (end of battle detection, etc.). When null, use global <see cref="AllConfig.AutoFightConfig"/>,
    /// Used for portals such as Pulonia to avoid re-reading global business settings.
    /// </summary>
    public AutoFightConfig? FightConfig { get; set; }

    /// <summary>
    /// Material target list: Stop early by item name and quantity.
    /// </summary>
    public List<TargetItem> TargetItems { get; set; } = [];

    /// <summary>
    /// The callback after each successful reward is only for one-stop persistence to accumulate the number of successes.
    /// </summary>
    internal Action? RewardClaimedCallback { get; set; }

    /// <summary>
    /// Use the current global AutoBoss configuration to create parameters, mainly used for JS parameterless construction and one-stop default startup.
    /// </summary>
    public AutoBossParam() : this(true)
    {
    }

    /// <summary>
    /// Create parameters using the current global AutoBoss configuration and overwrite the actual combat strategy path with the incoming path.
    /// </summary>
    /// <param name="combatStrategyPath">Auto combat strategy file or strategy directory path. </param>
    public AutoBossParam(string combatStrategyPath) : this(true)
    {
        CombatStrategyPath = combatStrategyPath;
    }

    private AutoBossParam(bool loadDefaultConfig) : base(null)
    {
        if (loadDefaultConfig)
        {
            SetDefault();
        }
    }

    internal static AutoBossParam CreateWithoutDefaultConfig(string combatStrategyPath)
    {
        return new AutoBossParam(false)
        {
            CombatStrategyPath = combatStrategyPath
        };
    }

    /// <summary>
    /// Populate default parameters from the current global AutoBoss configuration.
    /// </summary>
    public void SetDefault()
    {
        SetAutoBossConfig(Config.AutoBossConfig);
    }

    /// <summary>
    /// Copies configurable items from the specified AutoBoss configuration, without overwriting custom combat strategy paths that have been set via construction parameters or properties.
    /// </summary>
    /// <param name="config">Automatic boss crusade configuration. </param>
    public void SetAutoBossConfig(AutoBossConfig config)
    {
        BossName = config.BossName;
        StrategyName = config.StrategyName;
        TeamName = config.TeamName;
        ResinUsage = config.EnsureResinUsage().Clone();
        ReviveRetryCount = config.ReviveRetryCount;
        ReturnToStatueAfterEachRound = config.ReturnToStatueAfterEachRound;
        RewardRecognitionEnabled = config.RewardRecognitionEnabled;
        Timeout = config.Timeout;
        TargetItems = TargetItem.CloneAll(config.TargetItems);
    }

    /// <summary>
    /// Recalculate the actual strategy path based on the combat strategy name and clear the "Custom Path" flag.
    /// </summary>
    /// <param name="strategyName">Combat strategy name; when empty, the strategy name of the current global AutoBoss configuration is used. </param>
    public void SetCombatStrategyPath(string? strategyName = null)
    {
        if (string.IsNullOrWhiteSpace(strategyName))
        {
            strategyName = Config.AutoBossConfig.StrategyName;
        }

        _strategyName = string.IsNullOrWhiteSpace(strategyName) ? AutoStrategyName : strategyName;
        _combatStrategyPath = BuildCombatStrategyPath(_strategyName);
        _combatStrategyPathCustomized = false;
    }

    /// <summary>
    /// Converts the combat strategy name to an absolute path to an automated combat strategy file or directory.
    /// </summary>
    /// <param name="strategyName">Battle strategy name. </param>
    /// <returns>Strategy file path; "Automatic selection based on team" returns to the automatic combat strategy directory. </returns>
    private static string BuildCombatStrategyPath(string strategyName)
    {
        return CombatStrategyResolver.Parse(strategyName).Path;
    }
}
