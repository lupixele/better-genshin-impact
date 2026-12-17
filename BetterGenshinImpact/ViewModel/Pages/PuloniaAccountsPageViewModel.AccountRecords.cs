using BetterGenshinImpact.Service.AccountRecords;
using BetterGenshinImpact.View.Pages;
using CommunityToolkit.Mvvm.Input;
using Wpf.Ui;

namespace BetterGenshinImpact.ViewModel.Pages;

/// <summary>
/// "Kogaya" tab of the account page details (General Design 9.3): Jump to the Kogaya page and select the UID of the selected account.
/// This is the interface layer navigation: the account page relies on the Koga House page view model and page navigation, and the Pulonia service layer does not depend on the Koga House.
/// The button is not available when the account does not have a UID, the UID draft has not been saved, or the UID cannot be used for Komagaya, and the reason is stated.
/// </summary>
public partial class PuloniaAccountsPageViewModel
{
    /// <summary>The serial number of "Komaga House" on the details page is ranked after "Leader Receives Prize". </summary>
    internal const int AccountRecordsTabIndex = 4;

    /// <summary>Komagaya page view model; "Open Kogaya" Make a note of the UID to be selected before navigating. Empty when the test is constructed directly. </summary>
    private readonly AccountRecordsPageViewModel? _accountRecordsPage;

    /// <summary>Page navigation, used to jump to the Komaga House page; empty when testing direct construction. </summary>
    private readonly INavigationService? _navigation;

    /// <summary>
    /// Instructions for the "Kogaya" tab: If there is no UID, the UID is not saved, or cannot be used for Kogaya, it will prompt you to process it first; otherwise, it will explain which UID record will be opened.
    /// </summary>
    public string AccountRecordsHint
    {
        get
        {
            if (SelectedAccount is not { } account)
                return "";
            // 1. Jump according to the saved UID: Accounts without UID will not appear in Kogaya
            if (string.IsNullOrEmpty(account.Saved?.Uid))
                return "This account has no UID saved and will not appear in Komaharaya. Please fill in the UID in 'Profile' first and save it.";
            // 2. When the draft UID is different from the saved one, Kogaya still displays the old UID. Please save it first.
            if (account.Uid.Trim() != account.Saved.Uid)
                return "There are unsaved modifications to the UID, please save them first and then open Komaharaya.";
            // 3. Kogaya names the data directory according to UID. UIDs whose first digit is 0 cannot be used.
            if (!InventoryStore.IsValidUid(account.Saved.Uid))
                return $"The first bit of UID {account.Saved.Uid} is 0, and Komaharaya does not support this UID.";
            return $"Open Koga House and view the inventory record of UID {account.Saved.Uid}.";
        }
    }

    /// <summary>Ability to open Koga House: The selected account has saved available UIDs, the UID has not been modified in the draft, and can navigate to the Koga House page. </summary>
    private bool CanOpenAccountRecords() => CanEdit && _accountRecordsPage is not null && _navigation is not null
                                            && SelectedAccount is { Saved.Uid: { Length: > 0 } uid } account
                                            && account.Uid.Trim() == uid && InventoryStore.IsValidUid(uid);

    /// <summary> Jump to the Komakariya page and select the UID of the selected account; note the request before navigating, it will be applied when the Komakariya page loads. </summary>
    [RelayCommand(CanExecute = nameof(CanOpenAccountRecords))]
    private void OpenAccountRecords()
    {
        if (!CanOpenAccountRecords())
            return;
        _accountRecordsPage!.RequestSelectUid(SelectedAccount!.Saved!.Uid!);
        _navigation!.Navigate(typeof(AccountRecordsPage));
    }

    /// <summary>Update "Open Kogaya" and instructions after the selected account, UID draft or save status changes. </summary>
    private void NotifyAccountRecordsCommands()
    {
        OpenAccountRecordsCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(AccountRecordsHint));
    }
}
