using System;
using BetterGenshinImpact.GameTask.AutoDomain;
using BetterGenshinImpact.GameTask.AutoDomain.TrainingGuide;
using BetterGenshinImpact.GameTask.Common.Resin;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.ViewModel.Resin;
using Microsoft.Extensions.DependencyInjection;
using BetterGenshinImpact.ViewModel.Pages.Pulonia;
using BetterGenshinImpact.ViewModel.Pages.View;
using CommunityToolkit.Mvvm.ComponentModel;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.ViewModel.SoloTaskSettings;

/// <summary>
/// A draft of the exclusive settings for the automatic secret mission; corresponding to the common parameters of auto_domain, the old one-stop card layout is used.
/// The source of the secret realm is divided into "following the training plan" and "specified secret realm". The training plan settings are only displayed when following the training plan.
/// </summary>
public partial class AutoDomainSettingsViewModel : SoloTaskSettingsViewModel
{
    /// <inheritdoc />
    /// <remarks>
    /// The moving secret realm is only effective in the physical plan, and the interface does not provide editing; listing it here prevents it from being displayed as a general card in ordinary automatic secret realm nodes, and keeps the original value.
    /// The subtask setting pop-up window of the physical plan directly generates cards according to Schema and is not affected by this.
    /// Training plan settings (training_guide_*, custom training goals) are placed under the source of the secret realm and are no longer displayed as general cards.
    /// </remarks>
    public override string[] EditedParameterNames =>
    [
        "party_name", "domain_name", "sunday_selected_value", "combat_strategy_path", "auto_artifact_salvage", "max_artifact_star", "reward_recognition_enabled", "resin_usage",
        "material_overflow_domain_name", "blessing_overflow_domain_name",
        TrainingGuideCalculateRunsKey, TrainingGuideRunPreferenceKey, TrainingGuideReservePercentKey,
        TrainingGuideRewardRecognitionKey, TrainingGuideRewardFailureBudgetKey, TrainingGuideFallbackDomainKey,
        TrainingGuideFallbackSundayKey, TrainingGuideLowArKey, TrainingGuideDiagnosticsKey, TrainingTargetsJsonKey
    ];

    /// <summary>Reward serial number options for Sundays or limited-time secret realms; consistent with the old one-stop drop-down. </summary>
    public static readonly string[] SundayChoices = ["", "1", "2", "3"];
    /// <summary>The highest star option for decomposing holy relics. </summary>
    public static readonly string[] ArtifactStarChoices = ["4", "3", "2", "1"];

    /// <summary>Parameter key: Whether to automatically calculate the number of brushes today. </summary>
    private const string TrainingGuideCalculateRunsKey = "training_guide_calculate_runs_enabled";
    /// <summary>Parameter key: Swipe preference (0 for moderate amount, 1 for full). </summary>
    private const string TrainingGuideRunPreferenceKey = "training_guide_run_preference";
    /// <summary>Parameter key: Synthetic revenue reservation rate. </summary>
    private const string TrainingGuideReservePercentKey = "training_guide_crafting_bonus_reserve_percent";
    /// <summary>Parameter key: Update the development inventory according to the award results. </summary>
    private const string TrainingGuideRewardRecognitionKey = "training_guide_reward_recognition_enabled";
    /// <summary>Parameter key: Continue with a fixed budget when reward recognition fails. </summary>
    private const string TrainingGuideRewardFailureBudgetKey = "training_guide_reward_failure_budget_enabled";
    /// <summary>Parameter key: Alternative secret realm. </summary>
    private const string TrainingGuideFallbackDomainKey = "training_guide_fallback_domain_name";
    /// <summary>Parameter key: Sunday or limited-time reward serial number of the alternative secret realm. </summary>
    private const string TrainingGuideFallbackSundayKey = "training_guide_fallback_sunday_selected_value";
    /// <summary>Parameter key: low adventure level adaptation. </summary>
    private const string TrainingGuideLowArKey = "training_guide_low_ar_adaptation_enabled";
    /// <summary>Parameter key: Detailed diagnosis of culture plan. </summary>
    private const string TrainingGuideDiagnosticsKey = "training_guide_diagnostics_enabled";
    /// <summary>Parameter key: Custom training target JSON. </summary>
    private const string TrainingTargetsJsonKey = "training_targets_json";

    /// <summary>Snapshot of team name when loading; compare with current input to decide whether to submit. </summary>
    private readonly string _originalPartyName;
    /// <summary>Snapshot of the secret realm name when loading. </summary>
    private readonly string _originalDomainName;
    /// <summary>Snapshot of Sunday reward serial number when loading. </summary>
    private readonly string _originalSundayValue;
    /// <summary>Snapshot of combat strategy display name when loading (converted by combat_strategy_path). </summary>
    private readonly string _originalStrategyName;
    /// <summary>Relic star rating snapshot when loading. </summary>
    private readonly string _originalMaxArtifactStar;
    /// <summary>Auto-exploded snapshot on loading. </summary>
    private readonly bool _originalAutoArtifactSalvage;
    /// <summary>Snapshot of reward recognition on loading. </summary>
    private readonly bool _originalRewardRecognitionEnabled;
    /// <summary>Snapshot of "Automatically calculate the number of brushes today" when loading. </summary>
    private readonly bool _originalCalculateRuns;
    /// <summary>Snapshot of brush preferences on load, normalized to 0 or 1. </summary>
    private readonly int _originalRunPreference;
    /// <summary>The synthetic revenue reservation rate snapshot when loading has been limited to 0~20. </summary>
    private readonly int _originalReservePercent;
    /// <summary>Snapshot of "Update development inventory according to prize collection results" when loading. </summary>
    private readonly bool _originalGuideRewardRecognition;
    /// <summary>Snapshot of "Continue with fixed budget on recognition failure" when loading. </summary>
    private readonly bool _originalRewardFailureBudget;
    /// <summary>Alternative secret realm snapshot when loading. </summary>
    private readonly string _originalFallbackDomainName;
    /// <summary>A snapshot of the alternative secret realm reward serial number when loading. </summary>
    private readonly string _originalFallbackSundayValue;
    /// <summary> Low adventure level adaptation snapshot when loading. </summary>
    private readonly bool _originalLowArAdaptation;
    /// <summary>Detailed diagnostic snapshot of the culture plan upon loading. </summary>
    private readonly bool _originalDiagnostics;
    /// <summary>Custom culture target snapshot when loading; null displays empty text. </summary>
    private readonly string _originalTrainingTargetsJson;

    // The unified CombatStrategyPicker is responsible for the strategy directory and current value display.

    /// <summary>The name of the team to switch into the secret realm, leave it blank and not switch. </summary>
    [ObservableProperty] private string _partyName;
    /// <summary>The name of the secret realm to be brushed; when following the training plan, it is used to improve the guide option value. </summary>
    [ObservableProperty] private string _domainName;
    /// <summary>Reward serial number for Sunday or limited-time secret realm. </summary>
    [ObservableProperty] private string _sundayValue;
    /// <summary>The name of the combat strategy used in this mission; write combat_strategy_path when saving. </summary>
    [ObservableProperty] private string _strategyName;
    /// <summary>Whether the holy relics will be automatically decomposed after the end. </summary>
    [ObservableProperty] private bool _autoArtifactSalvage;
    /// <summary>The highest star rating for decomposing holy relics. </summary>
    [ObservableProperty] private string _maxArtifactStar;
    /// <summary>Whether to enable reward name recognition. </summary>
    [ObservableProperty] private bool _rewardRecognitionEnabled;

    /// <summary>Whether to automatically calculate the number of brushes today; when turned off, only the first secret realm in the upgrade guide will be brushed. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTrainingGuidePlanning))]
    private bool _trainingGuideCalculateRunsEnabled;
    /// <summary>Swipe preference: 0 for moderate swiping, 1 for full swiping. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTrainingGuideReservePercentEditable))]
    private int _trainingGuideRunPreference;
    /// <summary>Synthetic income reservation rate (%), range 0~20. </summary>
    [ObservableProperty] private int _trainingGuideCraftingBonusReservePercent;
    /// <summary>Whether to update the development inventory according to the award results. </summary>
    [ObservableProperty] private bool _trainingGuideRewardRecognitionEnabled;
    /// <summary>Whether to continue with a fixed budget when reward identification fails. </summary>
    [ObservableProperty] private bool _trainingGuideRewardFailureBudgetEnabled;
    /// <summary>An alternative secret realm to be obtained when the development requirements are completed or there is no secret realm to be refreshed; empty means not to refresh. </summary>
    [ObservableProperty] private string _trainingGuideFallbackDomainName;
    /// <summary>The Sunday or limited-time reward serial number of the alternative secret realm. </summary>
    [ObservableProperty] private string _trainingGuideFallbackSundayValue;
    /// <summary>Whether to enable low adventure level adaptation. </summary>
    [ObservableProperty] private bool _trainingGuideLowArAdaptationEnabled;
    /// <summary>Whether to save the detailed diagnosis of the culture plan. </summary>
    [ObservableProperty] private bool _trainingGuideDiagnosticsEnabled;
    /// <summary>Customized training target JSON; leaving blank indicates the need to use the in-game training plan. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTrainingGuidePlanning))]
    private string _trainingTargetsJson;

    /// <summary>A copy of the resin settings when loading. If the format is incorrect, the default value of the capability will be used as the basis for comparison. </summary>
    private readonly ResinUsage _originalResin;
    /// <summary>Only edit the resin entry of the current parameter draft. </summary>
    public ResinUsageEntryViewModel Resin { get; }

    /// <summary>Secret realm source: following the training plan or designated secret realm, reading and writing <see cref="DomainName"/>. </summary>
    public DomainSourceViewModel DomainSource { get; }

    /// <summary>
    /// Whether to plan the number of times according to the training plan: turn on automatic calculation, or fill in the custom training target (consistent with the planning conditions of the task).
    /// Refresh preferences, synthesis reservations, inventory updates, alternative secrets, and diagnostics only take effect during planning.
    /// </summary>
    public bool IsTrainingGuidePlanning => TrainingGuideCalculateRunsEnabled || !string.IsNullOrWhiteSpace(TrainingTargetsJson);

    /// <summary>Whether the synthetic income reservation rate is editable: when the task is fully refreshed, the task is calculated as 0%. </summary>
    public bool IsTrainingGuideReservePercentEditable => TrainingGuideRunPreference == 0;

    /// <summary>Read all fields from the currently valid parameters. </summary>
    /// <param name="original">Snapshot of current valid parameters. </param>
    public AutoDomainSettingsViewModel(JObject original) : this(original, null) { }

    /// <summary>Inject optional pop-up service through DI; drafts can still be displayed when the isolated container is not registered. </summary>
    [ActivatorUtilitiesConstructor]
    public AutoDomainSettingsViewModel(JObject original, IResinSettingsDialogs? dialogs = null) : base(original)
    {
        _originalResin = ResinUsageViewModelSupport.Read(Original["resin_usage"], AutoDomainTask.ResinCapability);
        Resin = new("Auto Domain", AutoDomainTask.ResinCapability, _originalResin, dialogs);
        TrackEdits([Resin]);
        _originalPartyName = ReadString(Original, "party_name");
        _originalDomainName = ReadString(Original, "domain_name");
        _originalSundayValue = ReadString(Original, "sunday_selected_value");
        // The strategy in the default parameters may be an absolute path, and the interface will uniformly display it as the strategy name.
        _originalStrategyName = ToStrategyName(ReadString(Original, "combat_strategy_path"));
        _originalMaxArtifactStar = ReadString(Original, "max_artifact_star");
        _originalAutoArtifactSalvage = ReadBool(Original, "auto_artifact_salvage");
        _originalRewardRecognitionEnabled = ReadBool(Original, "reward_recognition_enabled");
        _partyName = _originalPartyName;
        _domainName = _originalDomainName;
        _sundayValue = _originalSundayValue;
        _strategyName = _originalStrategyName;
        _maxArtifactStar = _originalMaxArtifactStar;
        _autoArtifactSalvage = _originalAutoArtifactSalvage;
        _rewardRecognitionEnabled = _originalRewardRecognitionEnabled;

        // Training plan settings: If missing, it will be displayed according to the default value of the independent task page, and the value range is consistent with the task parameters.
        _originalCalculateRuns = ReadBool(Original, TrainingGuideCalculateRunsKey, true);
        _originalRunPreference = ReadInt(Original, TrainingGuideRunPreferenceKey) == 1 ? 1 : 0;
        _originalReservePercent = Math.Clamp(ReadInt(Original, TrainingGuideReservePercentKey, 7), 0, 20);
        _originalGuideRewardRecognition = ReadBool(Original, TrainingGuideRewardRecognitionKey, true);
        _originalRewardFailureBudget = ReadBool(Original, TrainingGuideRewardFailureBudgetKey);
        _originalFallbackDomainName = ReadString(Original, TrainingGuideFallbackDomainKey);
        _originalFallbackSundayValue = ReadString(Original, TrainingGuideFallbackSundayKey);
        _originalLowArAdaptation = ReadBool(Original, TrainingGuideLowArKey);
        _originalDiagnostics = ReadBool(Original, TrainingGuideDiagnosticsKey);
        _originalTrainingTargetsJson = ReadString(Original, TrainingTargetsJsonKey);
        _trainingGuideCalculateRunsEnabled = _originalCalculateRuns;
        _trainingGuideRunPreference = _originalRunPreference;
        _trainingGuideCraftingBonusReservePercent = _originalReservePercent;
        _trainingGuideRewardRecognitionEnabled = _originalGuideRewardRecognition;
        _trainingGuideRewardFailureBudgetEnabled = _originalRewardFailureBudget;
        _trainingGuideFallbackDomainName = _originalFallbackDomainName;
        _trainingGuideFallbackSundayValue = _originalFallbackSundayValue;
        _trainingGuideLowArAdaptationEnabled = _originalLowArAdaptation;
        _trainingGuideDiagnosticsEnabled = _originalDiagnostics;
        _trainingTargetsJson = _originalTrainingTargetsJson;

        // The source of the secret realm only splits the interface options, and the following training plan is still saved as the improvement guide option value of domain_name
        DomainSource = new DomainSourceViewModel(() => DomainName, value => DomainName = value);
    }

    /// <summary>The source of the secret realm is refreshed after the secret realm name changes (select, clear or switch sources). </summary>
    /// <param name="value">New secret realm name. </param>
    partial void OnDomainNameChanged(string value) => DomainSource.Refresh();

    /// <summary>Collect the real changes of all card inputs. </summary>
    /// <param name="changes">Receive the changed object. </param>
    /// <exception cref="FormatException">Custom training goal is not a valid goal list. </exception>
    public override void CollectChanges(JObject changes)
    {
        if (Resin.Value != _originalResin) changes["resin_usage"] = JObject.Parse(SoloTaskJson.Serialize(Resin.Value));
        WriteString(changes, "party_name", _originalPartyName, PartyName);
        WriteString(changes, "domain_name", _originalDomainName, DomainName);
        WriteString(changes, "sunday_selected_value", _originalSundayValue, SundayValue);
        // The task accepts policy name or path; write the policy name when modifying to facilitate cross-machine use.
        WriteString(changes, "combat_strategy_path", _originalStrategyName, StrategyName);
        WriteBool(changes, "auto_artifact_salvage", _originalAutoArtifactSalvage, AutoArtifactSalvage);
        WriteString(changes, "max_artifact_star", _originalMaxArtifactStar, MaxArtifactStar);
        WriteBool(changes, "reward_recognition_enabled", _originalRewardRecognitionEnabled, RewardRecognitionEnabled);

        // Training plan settings
        WriteBool(changes, TrainingGuideCalculateRunsKey, _originalCalculateRuns, TrainingGuideCalculateRunsEnabled);
        WriteInt(changes, TrainingGuideRunPreferenceKey, _originalRunPreference, TrainingGuideRunPreference == 1 ? 1 : 0);
        WriteInt(changes, TrainingGuideReservePercentKey, _originalReservePercent, Math.Clamp(TrainingGuideCraftingBonusReservePercent, 0, 20));
        WriteBool(changes, TrainingGuideRewardRecognitionKey, _originalGuideRewardRecognition, TrainingGuideRewardRecognitionEnabled);
        WriteBool(changes, TrainingGuideRewardFailureBudgetKey, _originalRewardFailureBudget, TrainingGuideRewardFailureBudgetEnabled);
        WriteString(changes, TrainingGuideFallbackDomainKey, _originalFallbackDomainName, TrainingGuideFallbackDomainName);
        WriteString(changes, TrainingGuideFallbackSundayKey, _originalFallbackSundayValue, TrainingGuideFallbackSundayValue);
        WriteBool(changes, TrainingGuideLowArKey, _originalLowArAdaptation, TrainingGuideLowArAdaptationEnabled);
        WriteBool(changes, TrainingGuideDiagnosticsKey, _originalDiagnostics, TrainingGuideDiagnosticsEnabled);
        CollectTrainingTargets(changes);
    }

    /// <summary>
    /// Write when the custom training goal changes: leave it blank and save it as null (use the in-game development plan), otherwise save it after verification according to the task's parsing rules.
    /// </summary>
    /// <param name="changes">Receive the changed object. </param>
    /// <exception cref="FormatException">The target list format is wrong. </exception>
    private void CollectTrainingTargets(JObject changes)
    {
        var json = (TrainingTargetsJson ?? string.Empty).Trim();
        if (string.Equals(json, _originalTrainingTargetsJson.Trim(), StringComparison.Ordinal)) return;
        if (json.Length == 0)
        {
            changes[TrainingTargetsJsonKey] = JValue.CreateNull();
            return;
        }

        try
        {
            TrainingGuideCustomTargets.Parse(json);
        }
        catch (Exception e) when (e is ArgumentException or Newtonsoft.Json.JsonException)
        {
            throw new FormatException($"Invalid custom training goal: {e.Message}", e);
        }

        changes[TrainingTargetsJsonKey] = json;
    }
}
