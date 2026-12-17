using System.Windows.Input;
using BetterGenshinImpact.Pulonia.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>
/// An account that can be selected as "Instance Current Account": shared at the top of the account page, the account logo in the title bar, the sub-instance menu of the main instance, and the new Yuanyuanshin instance window.
/// </summary>
public sealed partial class PuloniaAccountChoiceViewModel : ObservableObject
{
    /// <summary>Account ID. </summary>
    public string Id { get; }

    /// <summary>Account name. </summary>
    public string Name { get; }

    /// <summary>The display text in the drop-down box and menu: name plus UID suffix. </summary>
    public string DisplayText { get; }

    /// Whether <summary> is the current account of the instance to which it belongs, the menu displays a check accordingly. </summary>
    [ObservableProperty] private bool _isCurrent;

    /// <summary>Select the command for this account; only used for display (drop-down box) is null. </summary>
    public ICommand? SelectCommand { get; }

    /// <summary>
    /// Options created from account information.
    /// </summary>
    /// <param name="account">Saved account information</param>
    /// Is <param name="isCurrent"> the current account of the instance? </param>
    /// <param name="selectCommand">Select the command for this account, the parameter is this option </param>
    public PuloniaAccountChoiceViewModel(PuloniaGenshinAccountProfile account, bool isCurrent = false, ICommand? selectCommand = null)
    {
        Id = account.Id;
        Name = account.Name;
        DisplayText = Describe(account);
        _isCurrent = isCurrent;
        SelectCommand = selectCommand;
    }

    /// <summary>
    /// The display text of the account: "B (UID tail number 1234)"; when there is no UID, only the name is displayed.
    /// </summary>
    /// <param name="account">Account Information</param>
    public static string Describe(PuloniaGenshinAccountProfile account)
        => account.Uid is { Length: > 0 } uid ? $"{account.Name} (UID tail number {UidTail(uid)})" : account.Name;

    /// <summary>UID tail number (last 4 digits). </summary>
    /// <param name="uid">Full UID</param>
    public static string UidTail(string uid) => uid.Length <= 4 ? uid : uid[^4..];
}
