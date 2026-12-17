using BetterGenshinImpact.GameTask.Common.Resin;
using CommunityToolkit.Mvvm.ComponentModel;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using BetterGenshinImpact.GameTask.Common.Reward;

namespace BetterGenshinImpact.GameTask.AutoLeyLineOutcrop;

[Serializable]
public partial class AutoLeyLineOutcropConfig : ObservableObject
{
    /// <summary>Unify the resin settings; when empty, it will be migrated from the old field after reading the configuration. </summary>
    [ObservableProperty]
    private ResinUsage? _resinUsage;

    public AutoLeyLineOutcropConfig()
    {
        AttachFightConfigEvents(_fightConfig);
    }

    [ObservableProperty]
    private string _leyLineOutcropType = "flower of revelation";

    [ObservableProperty]
    private string _country = "Mond";

    /// <summary>Only used to migrate old resin settings; the interface and execution layer use ResinUsage. </summary>
    [ObservableProperty]
    private bool _isResinExhaustionMode = false;

    /// <summary>Only used to migrate old resin settings; the interface and execution layer use ResinUsage. </summary>
    [ObservableProperty]
    private bool _openModeCountMin = false;

    /// <summary>Only used to migrate old resin settings; the interface and execution layer use ResinUsage. </summary>
    [ObservableProperty]
    private int _count = 6;

    /// <summary>Only used to migrate old resin settings; the interface and execution layer use ResinUsage. </summary>
    [ObservableProperty]
    private bool _useTransientResin = false;

    /// <summary>Only used to migrate old resin settings; the interface and execution layer use ResinUsage. </summary>
    [ObservableProperty]
    private bool _useFragileResin = false;

    [ObservableProperty]
    private string _team = string.Empty;

    [ObservableProperty]
    private string _friendshipTeam = string.Empty;

    [ObservableProperty]
    private int _timeout = 120;

    /// <summary>Only used to migrate old resin settings; the interface and execution layer use ResinUsage. </summary>
    [ObservableProperty]
    private bool _isGoToSynthesizer = false;

    /// <summary>
    /// Whether to scan the surrounding drop beams after receiving the Leyline Flower reward.
    /// </summary>
    [ObservableProperty]
    private bool _scanDropsAfterRewardEnabled = false;

    /// <summary>
    /// The maximum length of time to scan for dropped items after claiming the reward, in seconds.
    /// </summary>
    [ObservableProperty]
    private int _scanDropsAfterRewardSeconds = 12;

    /// <summary>
    /// Material target list: Stop early by item name and quantity.
    /// </summary>
    [ObservableProperty]
    private ObservableCollection<TargetItem> _targetItems = [];

    [ObservableProperty]
    private AutoLeyLineOutcropFightConfig _fightConfig = new();

    partial void OnFightConfigChanged(AutoLeyLineOutcropFightConfig value)
    {
        AttachFightConfigEvents(value);
        OnPropertyChanged(nameof(FightConfig));
    }

    private void AttachFightConfigEvents(AutoLeyLineOutcropFightConfig? config)
    {
        if (config == null)
        {
            return;
        }

        config.PropertyChanged -= OnFightConfigPropertyChanged;
        config.PropertyChanged += OnFightConfigPropertyChanged;
        config.FinishDetectConfig.PropertyChanged -= OnFightConfigPropertyChanged;
        config.FinishDetectConfig.PropertyChanged += OnFightConfigPropertyChanged;
    }

    private void OnFightConfigPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(FightConfig));
    }

    /// <summary>Only migrate from the old field once if there is no unified setting yet; existing new settings always take precedence. </summary>
    public void MigrateLegacyResinUsage()
    {
        if (ResinUsage is not null) return;
        ResinUsage = ResinUsageLegacyMapper.FromLeyLine(IsResinExhaustionMode, OpenModeCountMin, Count,
            UseTransientResin, UseFragileResin);
    }

    /// <summary> Ensure that old field migration is completed and the settings held by the configuration are returned; the parameter class must be cloned after reading. </summary>
    /// <returns>Configuration holds non-empty resin settings. </returns>
    public ResinUsage EnsureResinUsage()
    {
        MigrateLegacyResinUsage();
        return ResinUsage!;
    }
}
