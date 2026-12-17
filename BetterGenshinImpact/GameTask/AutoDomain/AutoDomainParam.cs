using System;
using System.Text.Json.Serialization;
using System.Diagnostics.CodeAnalysis;
using BetterGenshinImpact.GameTask.Common.Resin;
using BetterGenshinImpact.GameTask.AutoFight.Strategy;
using System.Collections.Generic;
using BetterGenshinImpact.GameTask.AutoDomain.TrainingGuide;
using BetterGenshinImpact.GameTask.Model;
using BetterGenshinImpact.GameTask.AutoFight;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Service;
using BetterGenshinImpact.GameTask.Common.Reward;

namespace BetterGenshinImpact.GameTask.AutoDomain;

/// <summary>
/// Automatic secret mission parameters. It is also a JS host type. The existing constructors and properties are external contracts of community scripts and only new additions are allowed.
/// </summary>
public class AutoDomainParam : BaseTaskParam
{
    /// <summary>Parameters hold independently of resin settings, with default values ​​derived from mission capabilities. </summary>
    private ResinUsage _resinUsage = ResinCapabilities.Domain.Defaults;

    /// <summary>JS The original number of assigned values ​​regardless of gear; null means that it has not been assigned a value or has been normalized. </summary>
    private int? _legacyOriginal;

    /// <summary>JS The original number of assigned 20-point gears; null means it has not been assigned or has been normalized. </summary>
    private int? _legacyOriginal20;

    /// <summary>JS The original number of assigned 40-point gears; null means it has not been assigned or has been normalized. </summary>
    private int? _legacyOriginal40;

    /// <summary>Unify resin settings; JSON null will fall back to the task default value, and the overall replacement will clear the old fields to be normalized. </summary>
    [AllowNull]
    public ResinUsage ResinUsage
    {
        get => _resinUsage;
        set
        {
            _resinUsage = value ?? ResinCapabilities.Domain.Defaults;
            _legacyOriginal = null;
            _legacyOriginal20 = null;
            _legacyOriginal40 = null;
        }
    }


    /// <summary>
    /// Configure root. Parameter classes are directly new by scripts and interfaces. No creator can pass in the configuration and temporarily read the configuration root (see section 5 of task-context-removal.md)
    /// </summary>
    private static AllConfig Config => ConfigService.Config!;

    /// <summary>Only used for this run. null follows the game training plan; the JSON array elements are material and target (target inventory). </summary>
    public string? TrainingTargetsJson { get; set; }

    /// <summary>JS is passed in using JSON.stringify([{material: "材料完整名称", target: 28}]). </summary>
    /// <param name="json">Customize the training target JSON. If the format is incorrect, an exception will be thrown and the current value will not be modified. </param>
    public void SetTrainingTargets(string json)
    {
        TrainingGuideCustomTargets.Parse(json);
        TrainingTargetsJson = json;
    }

    /// <summary>The upper limit of additional rounds compatible with JS; the construction parameter 0 is converted to 9999 according to the original semantics and does not enter the resin settings. </summary>
    [JsonIgnore]
    public int DomainRoundNum { get; set; }

    public string CombatStrategyPath { get; set; }

    // The team name used to brush the copy
    public string PartyName { get; set; } = string.Empty;

    // The name of the copy to be refreshed
    public string DomainName { get; set; } = string.Empty;

    // The name of the copy to be refreshed
    public string SundaySelectedValue { get; set; } = string.Empty;

    // Whether the holy relics will be automatically decomposed after the end
    public bool AutoArtifactSalvage { get; set; } = false;

    // Maximum star rating for decomposing holy relics
    // 1~4
    public string MaxArtifactStar { get; set; } = "4";

    /// <summary>JS compatible switch, directly switches between separately specified and exhausted modes, without clearing hidden fields. </summary>
    [JsonIgnore]
    public bool SpecifyResinUse
    {
        get => ResinUsageLegacyMapper.ToSpecifyResinUse(ResinUsage);
        set => ResinUsage.Mode = value ? ResinUsageMode.PerType : ResinUsageMode.Exhaust;
    }

    // Use resin priority
    /// <summary>JS compatibility list, retains reading and writing but does not affect the fixed usage order, and is not shared with the global configuration. </summary>
    [JsonIgnore]
    public List<string> ResinPriorityList { get; set; } =
    [
        "Concentrated resin",
        "Original resin"
    ];
    // Use original resin to brush the number of copies
    /// <summary>JS compatible times, read the temporary value when assigned, otherwise project according to the current original gear; unified and merged by ResolveResinUsage. </summary>
    [JsonIgnore]
    public int OriginalResinUseCount
    {
        get => _legacyOriginal ?? (ResinUsage.OriginalTier == OriginalResinTier.Default ? ResinUsage.Counts.Original : 0);
        set => _legacyOriginal = value;
    }
    // Use Original Resin (20) to obtain dungeons
    /// <summary>JS compatible 20-point gear number. When assigned, the temporary value is read. Otherwise, the original target is projected according to the current gear. </summary>
    [JsonIgnore]
    public int OriginalResin20UseCount
    {
        get => _legacyOriginal20 ?? (ResinUsage.OriginalTier == OriginalResinTier.Only20 ? ResinUsage.Counts.Original : 0);
        set => _legacyOriginal20 = value;
    }

    // Use original resin (40) to brush the number of copies
    /// <summary>JS compatible 40-point gear number. When assigned, the temporary value is read. Otherwise, the original target is projected according to the current gear. </summary>
    [JsonIgnore]
    public int OriginalResin40UseCount
    {
        get => _legacyOriginal40 ?? (ResinUsage.OriginalTier == OriginalResinTier.Prefer40 ? ResinUsage.Counts.Original : 0);
        set => _legacyOriginal40 = value;
    }

    // Use concentrated resin to brush the number of copies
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

    /// <summary>
    /// Whether to enable reward name recognition. Off by default.
    /// </summary>
    public bool RewardRecognitionEnabled { get; set; } = false;

    /// <summary>
    /// After the battle ends, there will be a delay of a few seconds before searching for the petrified ancient tree. The unit is seconds. Corresponds to <see cref="AutoDomainConfig.FightEndDelay"/>.
    /// </summary>
    public double FightEndDelay { get; set; } = 5;

    /// <summary>
    /// Whether to only use short distance movement when looking for petrified ancient trees, used to identify slow computers. Corresponds to <see cref="AutoDomainConfig.ShortMovement"/>.
    /// </summary>
    public bool ShortMovement { get; set; } = false;

    /// <summary>
    /// Whether to walk instead of sprinting when walking towards a key or a petrified ancient tree. Corresponds to <see cref="AutoDomainConfig.WalkToF"/>.
    /// </summary>
    public bool WalkToF { get; set; } = true;

    /// <summary>
    /// When searching for petrified ancient trees, if the number of small steps back and forth reaches this value, it is considered to be aligned. Corresponds to <see cref="AutoDomainConfig.LeftRightMoveTimes"/>.
    /// </summary>
    public int LeftRightMoveTimes { get; set; } = 3;

    /// <summary>
    /// Whether to enable automatic medicine taking during this secret realm. Corresponds to <see cref="AutoDomainConfig.AutoEat"/>.
    /// </summary>
    public bool AutoEat { get; set; } = false;

    /// <summary>
    /// The number of times to resurrect and retry the secret realm after death in combat (also the maximum number of executions of the secret realm process). Corresponds to <see cref="AutoDomainConfig.ReviveRetryCount"/>.
    /// </summary>
    public int ReviveRetryCount { get; set; } = 3;

    /// <summary>
    /// Material target list.
    /// </summary>
    public List<TargetItem> TargetItems { get; set; } = [];

    /// <summary>
    /// Use the global secret realm configuration to create parameters, the number of rounds is unlimited (9999), and the combat strategy is the global automatic combat strategy.
    /// Behavior is consistent with the original <c>new AutoDomainParam()</c> (i.e. <c>AutoDomainParam(0)</c>) for use by ClearScript and task framework no-argument constructors.
    /// </summary>
    public AutoDomainParam() : this(0)
    {
    }

    /// <summary>Training guide options inherit task settings at construction; JS may override any subset for this run.</summary>
    public bool TrainingGuideCalculateRunsEnabled { get; set; }

    /// <summary>0: reserve crafting bonuses; 1: ignore crafting bonuses. Other values normalize to 0.</summary>
    public int TrainingGuideRunPreference
    {
        get => _trainingGuideRunPreference;
        set => _trainingGuideRunPreference = value is 0 or 1 ? value : 0;
    }

    /// <summary>The storage field of the cultivation plan brushing preference only saves 0 or 1. </summary>
    private int _trainingGuideRunPreference;

    /// <summary>Crafting bonus reserve percentage, clamped to 0 through 20.</summary>
    public int TrainingGuideCraftingBonusReservePercent
    {
        get => _trainingGuideCraftingBonusReservePercent;
        set => _trainingGuideCraftingBonusReservePercent = Math.Clamp(value, 0,
            TrainingGuideRunCalculator.MaxCraftingBonusReservePercent);
    }

    /// <summary>Storage field of synthetic revenue reserve percentage, range 0~20. </summary>
    private int _trainingGuideCraftingBonusReservePercent;

    /// <summary>Use recognized rewards to update the remaining training plan.</summary>
    public bool TrainingGuideRewardRecognitionEnabled { get; set; }

    /// <summary>Whether to continue according to the initial budget of the current entrance after the recognition of training rewards fails; when it is closed, the task ends if the recognition fails. </summary>
    public bool TrainingGuideRewardFailureBudgetEnabled { get; set; }

    /// <summary>Whether to save detailed diagnostic records and screenshots of the culture plan. </summary>
    public bool TrainingGuideDiagnosticsEnabled { get; set; }

    /// <summary>Whether to enable low world level adaptation: check the unlock status and automatically reduce the difficulty when selecting the entrance. </summary>
    public bool TrainingGuideLowARAdaptationEnabled { get; set; }

    /// <summary>Fallback domain after training targets are complete. Empty disables fallback.</summary>
    public string TrainingGuideFallbackDomainName { get; set; } = string.Empty;

    /// <summary>Sunday or limited-time reward selection for the fallback domain.</summary>
    public string TrainingGuideFallbackSundaySelectedValue { get; set; } = string.Empty;

    /// <summary>
    /// During the transfer of physical strength plan materials, you will receive double the mastery or martial arts secret realm; an empty string means following the training plan (select the secret realm according to the improvement guide).
    /// It only takes effect in the physical plan and is not read in ordinary automatic secret realms.
    /// </summary>
    public string MaterialOverflowDomainName { get; set; } = string.Empty;

    /// <summary>
    /// During the consecration transfer period of the physical strength plan, you will receive double the consecration secret realm; an empty string means following the training plan (the secret realm where the recommended holy relics are located in the character development guide in the improvement guide).
    /// It only takes effect in the physical plan and is not read in ordinary automatic secret realms.
    /// </summary>
    public string BlessingOverflowDomainName { get; set; } = string.Empty;

    /// <summary>
    /// Whether recognition of rewards is required for this run: regular reward recognition, material target or training plan reward recognition, any one needs to be identified.
    /// </summary>
    /// <returns>Return true when the reward needs to be identified. </returns>
    public bool ShouldRecognizeRewards() => RewardRecognitionEnabled || TargetItems.Count > 0 ||
        (TrainingTargetsJson != null && TrainingGuideRewardRecognitionEnabled) ||
        (DomainName == AutoDomainTask.TrainingGuideOption &&
         TrainingGuideCalculateRunsEnabled && TrainingGuideRewardRecognitionEnabled);

    public AutoDomainParam(int domainRoundNum, string path) : base(null)
    {
        DomainRoundNum = domainRoundNum;
        if (domainRoundNum == 0)
        {
            DomainRoundNum = 9999;
        }

        CombatStrategyPath = path;
        SetDefault();
    }

    /// <summary> Create parameters for Pulonia that do not read the global business configuration, and all configurations are filled in by running snapshots. </summary>
    internal AutoDomainParam(string path) : base(null)
    {
        DomainRoundNum = 9999;
        CombatStrategyPath = path;
    }

    public void SetDefault()
    {
        SetAutoDomainConfig(Config.AutoDomainConfig);
        MaxArtifactStar = Config.AutoArtifactSalvageConfig.MaxArtifactStar;
    }

    /// <summary>Copy parameters from the specified secret realm configuration, and the resin settings are held independently by the parameters after deep copying. </summary>
    /// <param name="config">Secret Realm business configuration. </param>
    public void SetAutoDomainConfig(AutoDomainConfig config)
    {
        PartyName = config.PartyName;
        DomainName = config.DomainName;
        SundaySelectedValue = config.SundaySelectedValue;
        AutoArtifactSalvage = config.AutoArtifactSalvage;
        ResinUsage = config.EnsureResinUsage().Clone();
        RewardRecognitionEnabled = config.RewardRecognitionEnabled;
        // The following business settings were originally read directly from AutoDomainConfig by the task, but are now passed in with the parameters.
        FightEndDelay = config.FightEndDelay;
        ShortMovement = config.ShortMovement;
        WalkToF = config.WalkToF;
        LeftRightMoveTimes = config.LeftRightMoveTimes;
        AutoEat = config.AutoEat;
        ReviveRetryCount = config.ReviveRetryCount;
        TargetItems = TargetItem.CloneAll(config.TargetItems);
        CopyTrainingGuideSettings(config);
    }

    /// <summary>Copy the training plan-related settings from the secret realm configuration; Pulonia also uses this method when importing old configurations. </summary>
    /// <param name="config">Secret Realm business configuration. </param>
    internal void CopyTrainingGuideSettings(AutoDomainConfig config)
    {
        TrainingGuideCalculateRunsEnabled = config.TrainingGuideCalculateRunsEnabled;
        TrainingGuideRunPreference = config.TrainingGuideRunPreference;
        TrainingGuideCraftingBonusReservePercent = config.TrainingGuideCraftingBonusReservePercent;
        TrainingGuideRewardRecognitionEnabled = config.TrainingGuideRewardRecognitionEnabled;
        TrainingGuideRewardFailureBudgetEnabled = config.TrainingGuideRewardFailureBudgetEnabled;
        TrainingGuideDiagnosticsEnabled = config.TrainingGuideDiagnosticsEnabled;
        TrainingGuideLowARAdaptationEnabled = config.TrainingGuideLowARAdaptationEnabled;
        TrainingGuideFallbackDomainName = config.TrainingGuideFallbackDomainName;
        TrainingGuideFallbackSundaySelectedValue = config.TrainingGuideFallbackSundaySelectedValue;
    }

    public AutoDomainParam(int domainRoundNum = 0) : base(null)
    {
        DomainRoundNum = domainRoundNum;
        if (domainRoundNum == 0)
        {
            DomainRoundNum = 9999;
        }

        CombatStrategyPath = SetCombatStrategyPath();
        SetDefault();
    }

    /// <summary>Normalize the original/20/40 times combination assigned by JS once, without covering other resins and usage methods. </summary>
    public void ResolveResinUsage()
    {
        if (_legacyOriginal is null && _legacyOriginal20 is null && _legacyOriginal40 is null) return;
        var mapped = ResinUsageLegacyMapper.FromDomain(SpecifyResinUse, OriginalResinUseCount,
            CondensedResinUseCount, TransientResinUseCount, FragileResinUseCount,
            OriginalResin20UseCount, OriginalResin40UseCount, out var warning);
        var next = ResinUsage.Clone();
        next.Counts.Original = mapped.Counts.Original;
        next.OriginalTier = mapped.OriginalTier;
        ResinUsage = next;
        if (warning is not null) Serilog.Log.Warning("{Warning}", warning);
    }

    /// <summary>  
    /// Set combat strategy path
    /// </summary>  
    /// <param name="strategyName">Policy Name</param>  
    public string SetCombatStrategyPath(string? strategyName = null)
    {
        if (string.IsNullOrEmpty(strategyName))
        {
            strategyName = Config.AutoFightConfig.StrategyName;
        }

        return CombatStrategyResolver.Parse(strategyName).Path;
    }

    /// <summary>JS compatible entrance; the order of resin usage is fixed, and the incoming priority will no longer take effect. </summary>
    /// <param name="priorities">The priority passed in by the old script. </param>
    [Obsolete("The order of resin usage is fixed, this method no longer takes effect")]
    public void SetResinPriorityList(params string[] priorities)
    {
        // Keep old methods for community script calls.
    }
}
