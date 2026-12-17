using System;
using BetterGenshinImpact.GameTask.AutoStygianOnslaught;
using BetterGenshinImpact.GameTask.Common.Resin;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.ViewModel.Resin;
using Microsoft.Extensions.DependencyInjection;
using BetterGenshinImpact.ViewModel.Pages.Pulonia;
using CommunityToolkit.Mvvm.ComponentModel;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.ViewModel.SoloTaskSettings;

/// <summary>A draft of the exclusive settings for the automatic Stygian mission; corresponding to the common parameters of auto_stygian_onslaught, designed in the style of old cards. </summary>
public partial class AutoStygianOnslaughtSettingsViewModel : SoloTaskSettingsViewModel
{
    /// <inheritdoc />
    public override string[] EditedParameterNames =>
    [
        "strategy_name", "combat_script_bag_path", "boss_num", "fight_team_name", "auto_artifact_salvage", "max_artifact_star", "resin_usage"
    ];

    /// <summary>The Netherworld leader serial number option; consistent with the 1-3 verification of the mission. </summary>
    public static readonly int[] BossNumChoices = [1, 2, 3];
    /// <summary>The highest star option for decomposing holy relics. </summary>
    public static readonly string[] ArtifactStarChoices = ["4", "3", "2", "1"];

    /// <summary>The original value of strategy_name when loading. </summary>
    private readonly string _originalStrategyNameValue;
    /// <summary>The original value of combat_script_bag_path when loading. </summary>
    private readonly string _originalCombatScriptBagPath;
    /// <summary>A snapshot of the battle strategy display name when loading (converted according to the actual strategy used in the mission). </summary>
    private readonly string _originalStrategyName;
    /// <summary>Snapshot of leader serial number when loading. </summary>
    private readonly int _originalBossNum;
    /// <summary>Snapshot of team name when loading. </summary>
    private readonly string _originalFightTeamName;
    /// <summary>Auto-exploded snapshot on loading. </summary>
    private readonly bool _originalAutoArtifactSalvage;
    /// <summary>Relic star rating snapshot when loading. </summary>
    private readonly string _originalMaxArtifactStar;

    // The unified CombatStrategyPicker is responsible for the strategy directory and current value display.

    /// <summary>The name of the combat strategy used in this mission; write strategy_name and clear combat_script_bag_path when saving. </summary>
    [ObservableProperty] private string _strategyName;
    /// <summary>Challenged Netherworld boss number. </summary>
    [ObservableProperty] private int _bossNum;
    /// <summary>The name of the assigned combat team. </summary>
    [ObservableProperty] private string _fightTeamName;
    /// <summary>Whether the holy relics will be automatically decomposed after the end. </summary>
    [ObservableProperty] private bool _autoArtifactSalvage;
    /// <summary>The highest star rating for decomposing holy relics; an empty string means the global settings will be used. </summary>
    [ObservableProperty] private string _maxArtifactStar;

    /// <summary>Read the Rift End configuration from the currently valid parameters. </summary>
    /// <param name="original">Snapshot of current valid parameters. </param>
    public AutoStygianOnslaughtSettingsViewModel(JObject original) : this(original, null) { }

    /// <summary>Original resin snapshot; compared with the entrance structure, the default value is not written due to opening the page. </summary>
    private readonly ResinUsage _originalResin;
    /// <summary>Resin usage draft entry. </summary>
    public ResinUsageEntryViewModel Resin { get; }

    /// <summary>Inject optional public resin pop-up service. </summary>
    [ActivatorUtilitiesConstructor]
    public AutoStygianOnslaughtSettingsViewModel(JObject original, IResinSettingsDialogs? dialogs = null) : base(original)
    {
        _originalResin = ResinUsageViewModelSupport.Read(Original["resin_usage"], AutoStygianOnslaughtTask.ResinCapability);
        Resin = new("Auto Stygian Onslaught", AutoStygianOnslaughtTask.ResinCapability, _originalResin, dialogs);
        TrackEdits([Resin]);
        _originalStrategyNameValue = ReadString(Original, "strategy_name");
        _originalCombatScriptBagPath = ReadString(Original, "combat_script_bag_path");
        // Tasks preferentially use non-empty combat_script_bag_path. When it is empty, it will be parsed according to strategy_name, and the display will be consistent with it.
        _originalStrategyName = ToStrategyName(string.IsNullOrWhiteSpace(_originalCombatScriptBagPath)
            ? _originalStrategyNameValue
            : _originalCombatScriptBagPath);
        _originalBossNum = ReadInt(Original, "boss_num", 1);
        _originalFightTeamName = ReadString(Original, "fight_team_name");
        _originalAutoArtifactSalvage = ReadBool(Original, "auto_artifact_salvage");
        _originalMaxArtifactStar = ReadString(Original, "max_artifact_star");
        _strategyName = _originalStrategyName;
        _bossNum = _originalBossNum;
        _fightTeamName = _originalFightTeamName;
        _autoArtifactSalvage = _originalAutoArtifactSalvage;
        _maxArtifactStar = _originalMaxArtifactStar;
    }

    /// <summary>Collect real changes of Riftland configuration, resin settings are submitted as complete objects. </summary>
    /// <param name="changes">Receive the changed object. </param>
    public override void CollectChanges(JObject changes)
    {
        if (Resin.Value != _originalResin) changes["resin_usage"] = JObject.Parse(SoloTaskJson.Serialize(Resin.Value));
        // When modifying the policy, write the policy name and clear the script package path. When the path is empty, the task will be resolved by the policy name.
        if (!string.Equals(_originalStrategyName, StrategyName, StringComparison.Ordinal))
        {
            WriteString(changes, "strategy_name", _originalStrategyNameValue, StrategyName);
            WriteString(changes, "combat_script_bag_path", _originalCombatScriptBagPath, string.Empty);
        }
        WriteInt(changes, "boss_num", _originalBossNum, BossNum);
        WriteString(changes, "fight_team_name", _originalFightTeamName, FightTeamName);
        WriteBool(changes, "auto_artifact_salvage", _originalAutoArtifactSalvage, AutoArtifactSalvage);
        WriteString(changes, "max_artifact_star", _originalMaxArtifactStar, MaxArtifactStar);
    }
}
