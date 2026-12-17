using System;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.ViewModel.SoloTaskSettings;

/// <summary>
/// Exclusive settings draft for the stamina plan: stamina usage, priority for synthesis and concentration, priority for satisfying activities, as well as switches and respective settings for the four resin consumption tasks.
/// Subtask settings are edited through a pop-up window, and the fields determined by the physical plan (resin usage, secret realm selection, etc.) are not displayed in the pop-up window;
/// The number of defeats of the leader follows the leader's own resin usage settings, which can be edited in the leader's settings pop-up window.
/// </summary>
public partial class ResinPlanSettingsViewModel : SoloTaskSettingsViewModel
{
    /// <inheritdoc />
    public override string[] EditedParameterNames =>
        ["max_resin", "craft_condensed_first", "event_priority", "event_strict_resin", "domain", "boss", "stygian", "ley_line", "craft"];

    /// <summary>The initial points when turning on the limited dosage is approximately equal to the resin that can be naturally recovered in one day. </summary>
    public const int DefaultResinLimit = 180;

    /// <summary>The amount of stamina used when loading; 0 means all. </summary>
    private readonly int _originalMaxResin;

    /// <summary> Priority synthesis switch when loading. </summary>
    private readonly bool _originalCraftFirst;

    /// <summary>The synthesis platform area when loading. </summary>
    private readonly string _originalCraftCountry;

    /// <summary> Prioritizes the activity switch when loading; when the parameter is missing, it is consistent with the task default value and is considered to be turned on. </summary>
    private readonly bool _originalEventPriority;

    /// <summary>Strict use of 60 resin switches when loading. </summary>
    private readonly bool _originalEventStrictResin;

    /// <summary>Whether priority is given to activities: priority is given to the use of resin during migration and disorder outbreak periods. </summary>
    [ObservableProperty] private bool _eventPriority;

    /// <summary>Whether the 20th level is strictly used for Yiyong collection: when it is turned on, the 20th level will be collected 3 times, and when it is closed, the 40th level will be collected 2 times. </summary>
    [ObservableProperty] private bool _eventStrictResin;

    /// <summary>Whether to limit the amount of physical energy used this time; when turned off, all the original and concentrated resin will be used up. </summary>
    [ObservableProperty] private bool _limitResin;

    /// <summary>The maximum number of points consumed this time when the usage is limited. </summary>
    [ObservableProperty] private int _resinLimit;

    /// <summary> Whether to synthesize concentrated resin before brushing. </summary>
    [ObservableProperty] private bool _craftCondensedFirst;

    /// <summary>The area where the synthetic platform is located. </summary>
    [ObservableProperty] private string _craftCountry;

    /// <summary>Synthesis station region option, consistent with the task of synthesizing concentrated resin. </summary>
    public static string[] CountryChoices => CraftCondensedResinSettingsViewModel.CountryChoices;

    /// <summary>Automatic secret card. </summary>
    public ResinPlanSubTaskEntryViewModel Domain { get; }

    /// <summary>Automatic boss defeat card. </summary>
    public ResinPlanSubTaskEntryViewModel Boss { get; }

    /// <summary>Automatic Netherworld War Card. </summary>
    public ResinPlanSubTaskEntryViewModel Stygian { get; }

    /// <summary>Automatic Leyline Flower card. </summary>
    public ResinPlanSubTaskEntryViewModel LeyLine { get; }

    /// <summary>Read physical plan settings from currently valid parameters. </summary>
    /// <param name="original">Snapshot of current valid parameters. </param>
    public ResinPlanSettingsViewModel(JObject original) : this(original, null) { }

    /// <summary>Inject optional subtask settings pop-up window; only a summary of subtasks is displayed in an isolated environment. </summary>
    /// <param name="original">Snapshot of current valid parameters. </param>
    /// <param name="dialogs">Subtask setting pop-up window. </param>
    [ActivatorUtilitiesConstructor]
    public ResinPlanSettingsViewModel(JObject original, IResinPlanSettingsDialogs? dialogs = null) : base(original)
    {
        // 1. Top-level settings
        _originalMaxResin = ReadInt(Original, "max_resin");
        _limitResin = _originalMaxResin > 0;
        _resinLimit = _originalMaxResin > 0 ? _originalMaxResin : DefaultResinLimit;
        _originalCraftFirst = ReadBool(Original, "craft_condensed_first");
        _craftCondensedFirst = _originalCraftFirst;
        _originalCraftCountry = Original["craft"] is JObject craft ? ReadString(craft, "country") : string.Empty;
        _craftCountry = _originalCraftCountry;
        _originalEventPriority = ReadBool(Original, "event_priority", true);
        _eventPriority = _originalEventPriority;
        _originalEventStrictResin = ReadBool(Original, "event_strict_resin");
        _eventStrictResin = _originalEventStrictResin;

        // 2. Subtask cards; boss battles are unstable and will not participate by default when parameters are missing.
        Domain = new(ResinPlanSubTaskSpec.Domain, Original, true, dialogs);
        Boss = new(ResinPlanSubTaskSpec.Boss, Original, false, dialogs);
        Stygian = new(ResinPlanSubTaskSpec.Stygian, Original, true, dialogs);
        LeyLine = new(ResinPlanSubTaskSpec.LeyLine, Original, true, dialogs);
        TrackEdits([Domain, Boss, Stygian, LeyLine]);
    }

    /// <summary>Only submit the fields that have changed relative to the snapshot; the subtask object is submitted as a whole. </summary>
    /// <param name="changes">Receive the changed object. </param>
    public override void CollectChanges(JObject changes)
    {
        WriteInt(changes, "max_resin", _originalMaxResin, LimitResin ? Math.Max(1, ResinLimit) : 0);
        WriteBool(changes, "craft_condensed_first", _originalCraftFirst, CraftCondensedFirst);
        WriteBool(changes, "event_priority", _originalEventPriority, EventPriority);
        WriteBool(changes, "event_strict_resin", _originalEventStrictResin, EventStrictResin);
        if (!string.Equals(_originalCraftCountry, CraftCountry, StringComparison.Ordinal))
        {
            // Other fields in the synthesis settings are determined by the physical plan at runtime. Only the region is changed here.
            var craft = Original["craft"] is JObject current ? (JObject)current.DeepClone() : new JObject();
            craft["country"] = CraftCountry;
            changes["craft"] = craft;
        }

        Domain.CollectChanges(changes);
        Boss.CollectChanges(changes);
        Stygian.CollectChanges(changes);
        LeyLine.CollectChanges(changes);
    }
}
