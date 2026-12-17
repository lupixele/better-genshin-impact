using BetterGenshinImpact.GameTask.Common.Resin;
using CommunityToolkit.Mvvm.ComponentModel;
using System;
using System.Collections.ObjectModel;
using BetterGenshinImpact.GameTask.Common.Reward;

namespace BetterGenshinImpact.GameTask.AutoBoss;

/// <summary>
/// The persistent configuration of the automatic boss crusade is used by the independent task page.
/// </summary>
[Serializable]
public partial class AutoBossConfig : ObservableObject
{
    /// <summary>Unify the resin settings; when empty, it will be migrated from the old field after reading the configuration. </summary>
    [ObservableProperty]
    private ResinUsage? _resinUsage;

    [ObservableProperty]
    private string _bossName = string.Empty;

    [ObservableProperty]
    private string _strategyName = "Automatic selection based on team";

    [ObservableProperty]
    private string _teamName = string.Empty;

    /// <summary>Only used to migrate old resin settings; the interface and execution layer use ResinUsage. </summary>
    [ObservableProperty]
    private bool _specifyRunCount = false;

    /// <summary>Only used to migrate old resin settings; the interface and execution layer use ResinUsage. </summary>
    [ObservableProperty]
    private int _runCount = 1;

    /// <summary>Only used to migrate old resin settings; the interface and execution layer use ResinUsage. </summary>
    [ObservableProperty]
    private bool _useTransientResin = false;

    /// <summary>Only used to migrate old resin settings; the interface and execution layer use ResinUsage. </summary>
    [ObservableProperty]
    private bool _useFragileResin = false;

    [ObservableProperty]
    private int _reviveRetryCount = 3;

    [ObservableProperty]
    private bool _returnToStatueAfterEachRound = false;

    /// <summary>
    /// Whether to enable reward name recognition. Off by default.
    /// </summary>
    [ObservableProperty]
    private bool _rewardRecognitionEnabled = false;
    
    /// <summary>
    /// Combat timeout
    /// </summary>
    [ObservableProperty]
    private int _timeout  = 240;

    /// <summary>
    /// Material target list: Stop early by item name and quantity.
    /// </summary>
    [ObservableProperty]
    private ObservableCollection<TargetItem> _targetItems = [];

    // The replenishment switch will no longer be cleared when the specified number of expeditions is turned off, and replenishment will be allowed even if the system is exhausted.

    partial void OnRunCountChanged(int value)
    {
        if (value < 1)
        {
            RunCount = 1;
        }
    }

    partial void OnReviveRetryCountChanged(int value)
    {
        if (value < 0)
        {
            ReviveRetryCount = 0;
        }
    }

    /// <summary>Only migrate from the old field once if there is no unified setting yet; existing new settings always take precedence. </summary>
    public void MigrateLegacyResinUsage()
    {
        if (ResinUsage is not null) return;
        ResinUsage = ResinUsageLegacyMapper.FromBoss(SpecifyRunCount, RunCount, UseTransientResin, UseFragileResin);
    }

    /// <summary> Ensure that old field migration is completed and the settings held by the configuration are returned; the parameter class must be cloned after reading. </summary>
    /// <returns>Configuration holds non-empty resin settings. </returns>
    public ResinUsage EnsureResinUsage()
    {
        MigrateLegacyResinUsage();
        return ResinUsage!;
    }
}
