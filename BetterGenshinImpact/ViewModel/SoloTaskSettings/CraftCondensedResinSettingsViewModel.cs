using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using BetterGenshinImpact.GameTask.Common.Resin;
using BetterGenshinImpact.ViewModel.Resin;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.ViewModel.SoloTaskSettings;

/// <summary>Exclusive draft settings for the task of synthesizing concentrated resin; corresponding to the country parameter of craft_condensed_resin. </summary>
public partial class CraftCondensedResinSettingsViewModel : SoloTaskSettingsViewModel
{
    /// <inheritdoc />
    /// <remarks>craft_count is calculated by the physical plan according to the budget, and the interface does not provide editing; it is listed here so that it does not appear as a general card and keeps the original value. </remarks>
    public override string[] EditedParameterNames => ["country", "min_resin_to_keep", "craft_count"];

    /// <summary>The country options that can be synthesized correspond to the route file "Synthesis Station_{国家}.json". </summary>
    public static readonly string[] CountryChoices = ["Mond", "Liyue", "rice wife", "Fontaine"];

    /// <summary>Country snapshot on loading. </summary>
    private readonly string _originalCountry;

    /// <summary>The country where the synthesis station for synthetic concentrated resin is located. </summary>
    [ObservableProperty] private string _country;

    /// <summary>The amount of original resin retained after synthesis; when it is not greater than zero, it will be synthesized in the default way. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResinSummary))]
    private int _minResinToKeep;
    /// <summary> Optional pop-up service; only summary is displayed in isolation environment. </summary>
    private readonly IResinSettingsDialogs? _dialogs;
    /// <summary>Uniform synthesis summary of entry cards. </summary>
    public string ResinSummary => ResinUsageText.CraftSummary(MinResinToKeep);
    /// <summary>Whether it is possible to open the editor. </summary>
    public bool CanEditResin => _dialogs is not null;

    /// <summary>Read the country from the currently valid parameters. </summary>
    /// <param name="original">Snapshot of current valid parameters. </param>
    public CraftCondensedResinSettingsViewModel(JObject original) : this(original, null) { }

    /// <summary>Inject the optional resin pop-up service and retain the -1 representation in the snapshot to avoid no-operation modifications. </summary>
    [ActivatorUtilitiesConstructor]
    public CraftCondensedResinSettingsViewModel(JObject original, IResinSettingsDialogs? dialogs = null) : base(original)
    {
        _dialogs = dialogs;
        _originalCountry = ReadString(Original, "country");
        _country = _originalCountry;
        _minResinToKeep = ReadInt(Original, "min_resin_to_keep");
    }

    /// <summary>After confirmation, only the draft of this page will be updated. Cancellation will not change the value; submission is still the responsibility of the host. </summary>
    [RelayCommand(CanExecute = nameof(CanEditResin))]
    private void EditResin()
    {
        if (_dialogs?.EditCraftResin(MinResinToKeep) is { } value) MinResinToKeep = value;
    }

    /// <summary>Submit country when the country changes. </summary>
    /// <param name="changes">Receive the changed object. </param>
    public override void CollectChanges(JObject changes)
    {
        WriteString(changes, "country", _originalCountry, Country);
        WriteInt(changes, "min_resin_to_keep", ReadInt(Original, "min_resin_to_keep"), MinResinToKeep);
    }
}
