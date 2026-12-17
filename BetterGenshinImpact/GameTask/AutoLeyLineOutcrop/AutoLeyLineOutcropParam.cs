using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using System.Diagnostics.CodeAnalysis;
using BetterGenshinImpact.GameTask.Common.Resin;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.GameTask.Common.Reward;
using BetterGenshinImpact.GameTask.Model;
using BetterGenshinImpact.Service;

namespace BetterGenshinImpact.GameTask.AutoLeyLineOutcrop;

public class AutoLeyLineOutcropParam:BaseTaskParam
{
    /// <summary>Parameters hold independently of resin settings, with default values ​​derived from mission capabilities. </summary>
    private ResinUsage _resinUsage = ResinCapabilities.LeyLineOutcrop.Defaults;

    /// <summary>JS Assigned exhaustion switch; null means it has not been assigned or has been normalized. </summary>
    private bool? _legacyExhaustion;

    /// <summary>JS The assigned minimum value switch; null means it has not been assigned or has been normalized. </summary>
    private bool? _legacyMin;

    /// <summary>JS Number of assigned prizes; null means it has not been assigned or has been normalized. </summary>
    private int? _legacyCount;

    /// <summary>JS assigned instant switch; null means it has not been assigned or has been normalized. </summary>
    private bool? _legacyTransient;

    /// <summary>JS assigned fragile switch; null means it has not been assigned or has been normalized. </summary>
    private bool? _legacyFragile;

    /// <summary>Unify resin settings; JSON null will fall back to the task default value, and the overall replacement will clear the old fields to be normalized. </summary>
    [AllowNull]
    public ResinUsage ResinUsage
    {
        get => _resinUsage;
        set
        {
            _resinUsage = value ?? ResinCapabilities.LeyLineOutcrop.Defaults;
            _legacyExhaustion = null;
            _legacyMin = null;
            _legacyCount = null;
            _legacyTransient = null;
            _legacyFragile = null;
        }
    }


    /// <summary>
    /// Configure root. Parameter classes are directly new by scripts and interfaces. No creator can pass in the configuration and temporarily read the configuration root (see section 5 of task-context-removal.md)
    /// </summary>
    private static AllConfig Config => ConfigService.Config!;

    // Farm Count
    /// <summary>JS compatible attribute, read the temporary value when assigned, otherwise the projection is set uniformly, and normalized after calling ResolveResinUsage. </summary>
    [JsonIgnore]
    public int Count
    {
        get => _legacyCount ?? (ResinUsage.Mode == ResinUsageMode.PerType ? ResinKinds.InOrder.Sum(kind => ResinUsage.Counts[kind]) : ResinUsage.RunCount);
        set => _legacyCount = value;
    }
    // area
    public string Country { get; set; }
    //Ley Line Blossom Type
    public string LeyLineOutcropType { get; set; }
    // Turn on the minimum value mode
    /// <summary>JS compatible attribute, read the temporary value when assigned, otherwise the projection is set uniformly, and normalized after calling ResolveResinUsage. </summary>
    [JsonIgnore]
    public bool OpenModeCountMin
    {
        get => _legacyMin ?? (ResinUsageLegacyMapper.ToLeyLineOpenModeCountMin(ResinUsage));
        set => _legacyMin = value;
    }
    // Whether to enable resin depletion mode
    /// <summary>JS compatible attribute, read the temporary value when assigned, otherwise the projection is set uniformly, and normalized after calling ResolveResinUsage. </summary>
    [JsonIgnore]
    public bool IsResinExhaustionMode
    {
        get => _legacyExhaustion ?? (ResinUsageLegacyMapper.ToLeyLineIsResinExhaustionMode(ResinUsage));
        set => _legacyExhaustion = value;
    }
    //Friendship EXP Party Name
    public string FriendshipTeam { get; set; }
    //Battle team name
    public string Team { get; set; }
    //Combat timeout
    public int Timeout { get; set; }
    //Leyline Flower independent combat configuration
    public AutoLeyLineOutcropFightConfig FightConfig { get; set; } = new();
    //Whether to go to the synthesis station to synthesize concentrated resin
    /// <summary>JS compatible invalid attribute, retains read and write but does not affect execution. </summary>
    [JsonIgnore]
    public bool IsGoToSynthesizer { get; set; }
    //Whether to use fragile resin
    /// <summary>JS compatible attribute, read the temporary value when assigned, otherwise the projection is set uniformly, and normalized after calling ResolveResinUsage. </summary>
    [JsonIgnore]
    public bool UseFragileResin
    {
        get => _legacyFragile ?? (ResinUsage.Allowed.Fragile);
        set => _legacyFragile = value;
    }
    //Whether to use instant resin
    /// <summary>JS compatible attribute, read the temporary value when assigned, otherwise the projection is set uniformly, and normalized after calling ResolveResinUsage. </summary>
    [JsonIgnore]
    public bool UseTransientResin
    {
        get => _legacyTransient ?? (ResinUsage.Allowed.Transient);
        set => _legacyTransient = value;
    }
    /// <summary>
    /// Whether to scan the drop beam after receiving the reward.
    /// </summary>
    public bool ScanDropsAfterRewardEnabled { get; set; }

    /// <summary>
    /// The maximum time for scanning the light beam of dropped objects after receiving the reward, in seconds.
    /// </summary>
    public int ScanDropsAfterRewardSeconds { get; set; }

    /// <summary>
    /// Whether it is a dragon mode: when true, do not teleport to the Seven Heavens Statue before starting. Default is false (original task construction parameter oneDragonMode).
    /// </summary>
    public bool OneDragonMode { get; set; }

    /// <summary>
    /// Material target list: Stop early by item name and quantity.
    /// </summary>
    public List<TargetItem> TargetItems { get; set; } = [];
    
    /// <summary>Normalize JS assigned combined fields; unassigned modes, supplementary switches and new model-specific fields retain their original values. </summary>
    public void ResolveResinUsage()
    {
        if (_legacyExhaustion is null && _legacyMin is null && _legacyCount is null
            && _legacyTransient is null && _legacyFragile is null) return;
        var mapped = ResinUsageLegacyMapper.FromLeyLine(IsResinExhaustionMode, OpenModeCountMin, Count,
            UseTransientResin, UseFragileResin);
        var next = ResinUsage.Clone();
        // Only the old mode switch participates in mode conversion; setting the supplementary switch alone does not erase the PerType mode of the new model.
        if (_legacyExhaustion is not null || _legacyMin is not null)
        {
            // The old one-stop always writes two false; when Count is not explicitly specified, the separately specified targets of the new interface cannot be overridden.
            if (!(mapped.Mode == ResinUsageMode.RunCount && _legacyCount is null
                && ResinUsage.Mode == ResinUsageMode.PerType)) next.Mode = mapped.Mode;
        }
        if (_legacyCount is not null) next.RunCount = mapped.RunCount;
        if (_legacyTransient is not null) next.Allowed.Transient = mapped.Allowed.Transient;
        if (_legacyFragile is not null) next.Allowed.Fragile = mapped.Allowed.Fragile;
        ResinUsage = next;
    }

    public void SetDefault()
    {
        var config = Config.AutoLeyLineOutcropConfig;
        SetAutoLeyLineOutcropConfig(config);
    }

    public void SetAutoLeyLineOutcropConfig(AutoLeyLineOutcropConfig config)
    {
        ResinUsage = config.EnsureResinUsage().Clone();
        FriendshipTeam= config.FriendshipTeam;
        Team= config.Team;
        Timeout= config.Timeout;
        FightConfig = config.FightConfig ?? new AutoLeyLineOutcropFightConfig();
        ScanDropsAfterRewardEnabled = config.ScanDropsAfterRewardEnabled;
        ScanDropsAfterRewardSeconds = config.ScanDropsAfterRewardSeconds;
        Country = config.Country;
        LeyLineOutcropType = config.LeyLineOutcropType;
        TargetItems = TargetItem.CloneAll(config.TargetItems);
    }

    public AutoLeyLineOutcropParam() : base(null)
    {
        SetDefault();
    }

    /// <summary> Use snapshot configuration to create parameters to avoid reading the business configuration of independent task pages during construction. </summary>
    internal AutoLeyLineOutcropParam(AutoLeyLineOutcropConfig config) : base(null)
    {
        SetAutoLeyLineOutcropConfig(config);
    }
    
    public AutoLeyLineOutcropParam(int count, string country, string leyLineOutcropType) : base(null)
    {
        SetDefault();
        this.Count = count;
        this.Country = country;
        this.LeyLineOutcropType = leyLineOutcropType;
    }
}
