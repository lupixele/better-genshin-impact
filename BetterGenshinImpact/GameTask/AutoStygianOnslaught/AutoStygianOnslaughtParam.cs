using System;
using System.Text.Json.Serialization;
using System.Diagnostics.CodeAnalysis;
using BetterGenshinImpact.GameTask.Common.Resin;
using BetterGenshinImpact.GameTask.AutoFight.Strategy;
using System.Collections.Generic;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.Model;
using BetterGenshinImpact.Service;

namespace BetterGenshinImpact.GameTask.AutoStygianOnslaught;

public class AutoStygianOnslaughtParam:BaseTaskParam
{
    /// <summary>Parameters hold independently of resin settings, with default values ​​derived from mission capabilities. </summary>
    private ResinUsage _resinUsage = ResinCapabilities.StygianOnslaught.Defaults;

    /// <summary>Unify resin settings; JSON null will fall back to the task default value, and the overall replacement will clear the old fields to be normalized. </summary>
    [AllowNull]
    public ResinUsage ResinUsage
    {
        get => _resinUsage;
        set
        {
            _resinUsage = value ?? ResinCapabilities.StygianOnslaught.Defaults;
        }
    }


    /// <summary>
    /// Configure root. Parameter classes are directly new by scripts and interfaces. No creator can pass in the configuration and temporarily read the configuration root (see section 5 of task-context-removal.md)
    /// </summary>
    private static AllConfig Config => ConfigService.Config!;
   
    public int BossNum { get; set; }

    /// <summary>
    /// Dangerous war honor target: Stop when the honor reaches this value before receiving the award. The end reason is reaching the goal; 0 means no limit.
    /// The physical strength plan is passed in <see cref="StygianDirePrestigeReader.CommendationPrestige"/> during the disorder outbreak period.
    /// Xunwang recognition has not yet been implemented (<see cref="StygianDirePrestigeReader.ReadAsync"/> returns unrecognized), and it will not be stopped early due to this.
    /// </summary>
    public int DirePrestigeTarget { get; set; }

    // Whether the holy relics will be automatically decomposed after the end
    public bool AutoArtifactSalvage { get; set; }

    /// <summary>Pulonia Maximum star rating for decomposition in snapshots; inherits the old global setting when the original call is empty. </summary>
    public string? MaxArtifactStar { get; set; }
    
    // Specify the number of times the resin is used
    /// <summary>JS compatible switch, directly switches between separately specified and exhausted modes, without clearing hidden fields. </summary>
    [JsonIgnore]
    public bool SpecifyResinUse
    {
        get => ResinUsageLegacyMapper.ToSpecifyResinUse(ResinUsage);
        set => ResinUsage.Mode = value ? ResinUsageMode.PerType : ResinUsageMode.Exhaust;
    }
    
    // Customize usage resin priority
    /// <summary>JS compatibility list, retains reading and writing but does not affect the fixed usage order, and is not shared with the global configuration. </summary>
    [JsonIgnore]
    public List<string> ResinPriorityList{ get; set; }=["Concentrated resin","Original resin"];
    // Use original resin to brush the number of copies
    /// <summary>JS-compatible original times, directly read and write the number of times of receiving awards in the unified settings. </summary>
    [JsonIgnore]
    public int OriginalResinUseCount
    {
        get => ResinUsage.Counts.Original;
        set => ResinUsage.Counts.Original = value;
    }
    
    //Use concentrated resin to brush the number of copies
    /// <summary>JS compatible condensed times, directly read and write the number of prizes received in this category in the unified settings. </summary>
    [JsonIgnore]
    public int CondensedResinUseCount
    {
        get => ResinUsage.Counts.Condensed;
        set => ResinUsage.Counts.Condensed = value;
    }

    // Number of copies obtained using Moment Resin
    /// <summary>JS-compatible number of moments, directly read and write the number of prizes received in this category in the unified settings. </summary>
    [JsonIgnore]
    public int TransientResinUseCount
    {
        get => ResinUsage.Counts.Transient;
        set => ResinUsage.Counts.Transient = value;
    }
    
    // Number of copies obtained using Fragile Resin
    /// <summary>JS-compatible vulnerable times, directly read and write the number of times of receiving awards in the unified settings. </summary>
    [JsonIgnore]
    public int FragileResinUseCount
    {
        get => ResinUsage.Counts.Fragile;
        set => ResinUsage.Counts.Fragile = value;
    }
    // Combat Party
    public string FightTeamName { get; set; }
    // Combat script package path
    public string CombatScriptBagPath { get; set; }

    /// <summary>
    /// Combat strategy name (can be strategy name, path, or "automatically selected based on team").
    /// Only when <see cref="CombatScriptBagPath"/> is empty, the task will resolve the policy path according to this name; the task plan saves the name for cross-machine use.
    /// </summary>
    public string? StrategyName { get; set; }

    public void SetDefault()
    {
        var config = Config.AutoStygianOnslaughtConfig;
        SetAutoStygianOnslaughtConfig(config);
    }
    public void SetAutoStygianOnslaughtConfig(AutoStygianOnslaughtConfig config)
    {
        BossNum = config.BossNum;
        AutoArtifactSalvage = config.AutoArtifactSalvage;
        ResinUsage = config.EnsureResinUsage().Clone();
        FightTeamName = config.FightTeamName;
        // At the same time, the policy name is recorded. When the path is cleared, the task can be re-parsed by name.
        StrategyName = config.StrategyName;
        SetCombatStrategyPath(config.StrategyName);
    }
    public AutoStygianOnslaughtParam() : base(null)
    {
        SetDefault();
    }

    /// <summary>Use the independent configuration of this plan to create parameters, and do not load the global business default values. </summary>
    internal AutoStygianOnslaughtParam(AutoStygianOnslaughtConfig config) : base(null)
    {
        SetAutoStygianOnslaughtConfig(config);
    }
    public AutoStygianOnslaughtParam(string combatScriptBagPath) : base(null)
    {
        SetDefault();
        CombatScriptBagPath=combatScriptBagPath;
    }
    /// <summary>JS compatible entrance; the order of resin usage is fixed, and the incoming priority will no longer take effect. </summary>
    /// <param name="priorities">The priority passed in by the old script. </param>
    [Obsolete("The order of resin usage is fixed, this method no longer takes effect")]
    public void SetResinPriorityList(params string[] priorities)
    {
        // Keep old methods for community script calls.
    }
    
    
    /// <summary>  
    /// Set combat strategy path
    /// </summary>  
    /// <param name="strategyName">Policy Name</param>  
    public void SetCombatStrategyPath(string? strategyName = null)
    {
        if (string.IsNullOrEmpty(strategyName))
        {
            strategyName = Config.AutoFightConfig.StrategyName;
        }

        CombatScriptBagPath = CombatStrategyResolver.Parse(strategyName).Path;
    }
}
