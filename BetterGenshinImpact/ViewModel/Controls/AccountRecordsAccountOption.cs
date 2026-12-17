using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel.Controls;

/// <summary>An item in the UID drop-down box of Kogaya: The account with UID filled in in the Pulonia account directory is displayed as "Name (UID)", and the selected value is UID. </summary>
public sealed partial class AccountRecordsAccountOption : ObservableObject
{
    /// <summary>Account ID; after the UID of the account is modified, continue to select the same account accordingly. </summary>
    public string AccountId { get; }

    /// <summary>The complete UID, which is also the name of the Komaugaya data directory. </summary>
    public string Uid { get; }

    /// <summary>Account name; update in place after renaming on the account page, no rebuild option. </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayText))]
    private string _name;

    /// <summary>Create an account option. </summary>
    /// <param name="accountId">Account ID</param>
    /// <param name="name">Account Name</param>
    /// <param name="uid">Full UID</param>
    public AccountRecordsAccountOption(string accountId, string name, string uid)
    {
        AccountId = accountId;
        Uid = uid;
        _name = name;
    }

    /// <summary>The text displayed in the drop-down box. </summary>
    public string DisplayText => $"{Name}（{Uid}）";

    /// <summary>The "Name (UID)" is also displayed when no template is displayed. </summary>
    public override string ToString() => DisplayText;
}
