using BetterGenshinImpact.GameTask.AutoLeyLineOutcrop;
using BetterGenshinImpact.GameTask.Common.Resin;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.ViewModel.Resin;
using Microsoft.Extensions.DependencyInjection;
using CommunityToolkit.Mvvm.ComponentModel;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.ViewModel.SoloTaskSettings;

/// <summary>Exclusive draft settings for the automatic Leyline Flower task; corresponds to the common parameters of auto_ley_line_outcrop and follows the old one-stop card layout. </summary>
public partial class AutoLeyLineOutcropSettingsViewModel : SoloTaskSettingsViewModel
{
    /// <inheritdoc />
    public override string[] EditedParameterNames =>
    [
        "one_dragon_mode", "resin_usage"
    ];

    /// <summary>Skip preparation process snapshot when loading. </summary>
    private readonly bool _originalOneDragonMode;

    /// <summary>Whether to skip part of the preparation process (such as teleporting back to the Seven-Heaven Statue). </summary>
    [ObservableProperty] private bool _oneDragonMode;

    /// <summary>Read the Leyline Flower configuration from the currently valid parameters. </summary>
    /// <param name="original">Snapshot of current valid parameters. </param>
    public AutoLeyLineOutcropSettingsViewModel(JObject original) : this(original, null) { }

    /// <summary>Resin snapshot after initialization, used to collect changes by structure. </summary>
    private readonly ResinUsage _originalResin;
    /// <summary>Resin usage setting entrance. </summary>
    public ResinUsageEntryViewModel Resin { get; }

    /// <summary>Inject optional resin pop-up service without relying on application static container. </summary>
    [ActivatorUtilitiesConstructor]
    public AutoLeyLineOutcropSettingsViewModel(JObject original, IResinSettingsDialogs? dialogs = null) : base(original)
    {
        _originalResin = ResinUsageViewModelSupport.Read(Original["resin_usage"], AutoLeyLineOutcropTask.ResinCapability);
        Resin = new("Auto Ley Line Blossom", AutoLeyLineOutcropTask.ResinCapability, _originalResin, dialogs);
        TrackEdits([Resin]);
        _originalOneDragonMode = ReadBool(Original, "one_dragon_mode", true);
        _oneDragonMode = _originalOneDragonMode;
    }

    /// <summary>Collect real changes in the configuration of Leyline Flowers. </summary>
    /// <param name="changes">Receive the changed object. </param>
    public override void CollectChanges(JObject changes)
    {
        if (Resin.Value != _originalResin) changes["resin_usage"] = JObject.Parse(SoloTaskJson.Serialize(Resin.Value));
        WriteBool(changes, "one_dragon_mode", _originalOneDragonMode, OneDragonMode);
    }
}
