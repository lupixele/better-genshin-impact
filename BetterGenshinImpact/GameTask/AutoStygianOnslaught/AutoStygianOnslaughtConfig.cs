using BetterGenshinImpact.GameTask.Common.Resin;
using System;
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.GameTask.AutoStygianOnslaught;

[Serializable]
public partial class AutoStygianOnslaughtConfig : ObservableObject
{
    /// <summary>Unify the resin settings; when empty, it will be migrated from the old field after reading the configuration. </summary>
    [ObservableProperty]
    private ResinUsage? _resinUsage;

    [ObservableProperty] 
    private string _strategyName = "";
    
    // boss name 1~3
    [ObservableProperty]
    private int _bossNum = 1;
    
    // Whether the holy relics will be automatically decomposed after the end
    [ObservableProperty]
    private bool _autoArtifactSalvage = false;
    
    // Specify the number of times the resin is used
    /// <summary>Only used to migrate old resin settings; the interface and execution layer use ResinUsage. </summary>
    [ObservableProperty]
    private bool _specifyResinUse = false;
    
    // Customize usage resin priority
    /// <summary>Only used to migrate old resin settings; the interface and execution layer use ResinUsage. </summary>
    [ObservableProperty]
    private List<string> _resinPriorityList =
    [
        "Concentrated resin",
        "Original resin"
    ];
    
    // Use original resin to brush the number of copies
    /// <summary>Only used to migrate old resin settings; the interface and execution layer use ResinUsage. </summary>
    [ObservableProperty]
    private int _originalResinUseCount = 0;
    
    //Use concentrated resin to brush the number of copies
    /// <summary>Only used to migrate old resin settings; the interface and execution layer use ResinUsage. </summary>
    [ObservableProperty]
    private int _condensedResinUseCount = 0;

    // Number of copies obtained using Moment Resin
    /// <summary>Only used to migrate old resin settings; the interface and execution layer use ResinUsage. </summary>
    [ObservableProperty]
    private int _transientResinUseCount = 0;
    
    // Number of copies obtained using Fragile Resin
    /// <summary>Only used to migrate old resin settings; the interface and execution layer use ResinUsage. </summary>
    [ObservableProperty]
    private int _fragileResinUseCount = 0;
    
    // Combat Party
    [ObservableProperty]
    private string _fightTeamName = "";

    /// <summary>Only migrate from the old field once if there is no unified setting yet; existing new settings always take precedence. </summary>
    public void MigrateLegacyResinUsage()
    {
        if (ResinUsage is not null) return;
        ResinUsage = ResinUsageLegacyMapper.FromStygian(SpecifyResinUse, OriginalResinUseCount, CondensedResinUseCount,
            TransientResinUseCount, FragileResinUseCount);
    }

    /// <summary> Ensure that old field migration is completed and the settings held by the configuration are returned; the parameter class must be cloned after reading. </summary>
    /// <returns>Configuration holds non-empty resin settings. </returns>
    public ResinUsage EnsureResinUsage()
    {
        MigrateLegacyResinUsage();
        return ResinUsage!;
    }
}