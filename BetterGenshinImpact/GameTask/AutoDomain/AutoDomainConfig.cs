using BetterGenshinImpact.GameTask.Common.Resin;
using CommunityToolkit.Mvvm.ComponentModel;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using BetterGenshinImpact.GameTask.Common.Reward;
using BetterGenshinImpact.GameTask.AutoDomain.TrainingGuide;

namespace BetterGenshinImpact.GameTask.AutoDomain;

[Serializable]
public partial class AutoDomainConfig : ObservableObject
{
    /// <summary>Unify the resin settings; when empty, it will be migrated from the old field after reading the configuration. </summary>
    [ObservableProperty]
    private ResinUsage? _resinUsage;

    /// <summary>
    /// After the battle ends, delay for a few seconds before starting to search for the petrified ancient tree.
    /// </summary>
    [ObservableProperty]
    private double _fightEndDelay = 5;

    /// <summary>
    /// When looking for ancient trees, short distance movement is used to identify slow computers.
    /// </summary>
    [ObservableProperty]
    private bool _shortMovement = false;

    /// <summary>
    /// When looking for ancient trees, short distance movement is used to identify slow computers.
    /// </summary>
    [ObservableProperty]
    private bool _walkToF = true;

    /// <summary>
    /// The number of short distance moves when searching for ancient trees
    /// </summary>
    [ObservableProperty]
    private int _leftRightMoveTimes = 3;

    /// <summary>
    /// Auto Consume
    /// </summary>
    [ObservableProperty]
    private bool _autoEat = false;
    
    // The team name used to brush the copy
    [ObservableProperty]
    private string _partyName = string.Empty;

    // The name of the copy to be refreshed
    [ObservableProperty]
    private string _domainName = string.Empty;

    // Whether the holy relics will be automatically decomposed after the end
    [ObservableProperty]
    private bool _autoArtifactSalvage = false;
    
    // Sunday reward serial number
    [ObservableProperty]
    private string _sundaySelectedValue = string.Empty;
    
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
    // Use Original Resin (20) to obtain dungeons
    /// <summary>Only used to migrate old resin settings; the interface and execution layer use ResinUsage. </summary>
    [ObservableProperty]
    private int _originalResin20UseCount = 0;

    // Use original resin (40) to brush the number of copies
    /// <summary>Only used to migrate old resin settings; the interface and execution layer use ResinUsage. </summary>
    [ObservableProperty]
    private int _originalResin40UseCount = 0;
    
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

    // Number of retries after combat death
    [ObservableProperty]
    private int _reviveRetryCount = 3;

    /// <summary>
    /// Whether to enable reward name recognition. Off by default.
    /// After turning it on, ONNX icon matching + OCR material name will be used to identify the reward name and quantity when receiving rewards in each round, and a summary will be printed at the end of the secret realm.
    /// </summary>
    [ObservableProperty]
    private bool _rewardRecognitionEnabled = false;

    /// <summary>
    /// Material target list: Stop early by item name and quantity.
    /// </summary>
    [ObservableProperty]
    private ObservableCollection<TargetItem> _targetItems = [];

    /// <summary>
    /// Whether to automatically calculate the number of brushes today based on the training plan in the improvement guide.
    /// This is the master switch for training plan scanning, dynamic adjustment and alternative secret realm logic.
    /// </summary>
    [ObservableProperty]
    private bool _trainingGuideCalculateRunsEnabled = true;

    /// <summary>
    /// Cultivate plan brush preferences. 0: Reserve the synthetic talent income; 1: Do not rely on the synthetic talent income.
    /// </summary>
    [ObservableProperty]
    private int _trainingGuideRunPreference;

    /// <summary>
    /// The reserved synthetic talent income percentage, ranging from 0 to 20.
    /// </summary>
    [ObservableProperty]
    private int _trainingGuideCraftingBonusReservePercent = 7;

    partial void OnTrainingGuideRunPreferenceChanged(int value)
    {
        if (value is not (0 or 1))
        {
            TrainingGuideRunPreference = 0;
        }
    }

    partial void OnTrainingGuideCraftingBonusReservePercentChanged(int value)
    {
        var normalized = Math.Clamp(value, 0, TrainingGuideRunCalculator.MaxCraftingBonusReservePercent);
        if (value != normalized)
        {
            TrainingGuideCraftingBonusReservePercent = normalized;
        }
    }

    /// <summary>
    /// Whether to enable reward recognition when using the cultivation plan to farm. Enabled by default, used for subsequent dynamic adjustment of the number of brushes.
    /// Even if regular automatic secret realm reward recognition is turned off, training plan rewards will still be recognized when this option is turned on.
    /// </summary>
    [ObservableProperty]
    private bool _trainingGuideRewardRecognitionEnabled = true;

    /// <summary>Allow the current entrance to continue according to the original budget after the reward identification fails; it is closed by default, and the task ends if it fails. </summary>
    [ObservableProperty]
    private bool _trainingGuideRewardFailureBudgetEnabled;

    /// <summary>Cultivation detailed diagnosis switch, turned off by default; text records and diagnostic screenshots are saved uniformly. </summary>
    [ObservableProperty]
    private bool _trainingGuideDiagnosticsEnabled;

    /// <summary>Enable entry selection, unlock checks, and difficulty downgrades for training guide only; off by default. </summary>
    [ObservableProperty]
    private bool _trainingGuideLowARAdaptationEnabled;

    // Alternative secret realm to be used when the training plan is completed or there are no targets to obtain on that day.
    [ObservableProperty]
    private string _trainingGuideFallbackDomainName = string.Empty;

    // Reward selection numbers for alternative secret realms on Sundays or limited-time events
    [ObservableProperty]
    private string _trainingGuideFallbackSundaySelectedValue = string.Empty;

    /// <summary>Only migrate from the old field once if there is no unified setting yet; existing new settings always take precedence. </summary>
    public void MigrateLegacyResinUsage()
    {
        if (ResinUsage is not null) return;
        ResinUsage = ResinUsageLegacyMapper.FromDomain(SpecifyResinUse, OriginalResinUseCount, CondensedResinUseCount,
            TransientResinUseCount, FragileResinUseCount, OriginalResin20UseCount, OriginalResin40UseCount, out var warning);
        if (warning is not null) Serilog.Log.Warning("{Warning}", warning);
    }

    /// <summary> Ensure that old field migration is completed and the settings held by the configuration are returned; the parameter class must be cloned after reading. </summary>
    /// <returns>Configuration holds non-empty resin settings. </returns>
    public ResinUsage EnsureResinUsage()
    {
        MigrateLegacyResinUsage();
        return ResinUsage!;
    }
}
