using CommunityToolkit.Mvvm.ComponentModel;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.ViewModel.SoloTaskSettings;

/// <summary>Exclusive draft settings for claiming daily reward tasks; corresponding to the country and party_name of claim_daily_rewards. </summary>
public partial class ClaimDailyRewardsSettingsViewModel : SoloTaskSettingsViewModel
{
    /// <inheritdoc />
    public override string[] EditedParameterNames => ["country", "party_name"];

    /// <summary>The country option where the Adventurers Association is located corresponds to the route file "Adventurers Association_{国家}.json". </summary>
    public static readonly string[] CountryChoices = ["Mond", "Liyue", "rice wife", "Sumeru", "Fontaine", "nordekale"];

    /// <summary>Country snapshot on loading. </summary>
    private readonly string _originalCountry;
    /// <summary>Snapshot of team name when loading. </summary>
    private readonly string _originalPartyName;

    /// <summary>Go to the Adventurer’s Association country where you received the reward. </summary>
    [ObservableProperty] private string _country;
    /// <summary>The name of the in-game team switched before receiving. Leave blank to use the current team. </summary>
    [ObservableProperty] private string _partyName;

    /// <summary>Read the country and team names from the currently valid parameters. </summary>
    /// <param name="original">Snapshot of current valid parameters. </param>
    public ClaimDailyRewardsSettingsViewModel(JObject original) : base(original)
    {
        _originalCountry = ReadString(Original, "country");
        _originalPartyName = ReadString(Original, "party_name");
        _country = _originalCountry;
        _partyName = _originalPartyName;
    }

    /// <summary>Submit the corresponding parameters when the country or team name changes. </summary>
    /// <param name="changes">Receive the changed object. </param>
    public override void CollectChanges(JObject changes)
    {
        WriteString(changes, "country", _originalCountry, Country);
        WriteString(changes, "party_name", _originalPartyName, PartyName);
    }
}
