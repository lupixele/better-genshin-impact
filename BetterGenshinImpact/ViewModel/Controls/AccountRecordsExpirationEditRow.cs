using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel.Controls;

/// <summary>An expiration batch in the inventory editing pop-up window, the input text is uniformly verified when saving. </summary>
public partial class AccountRecordsExpirationEditRow : ObservableObject
{
    /// <summary>The positive integer quantity of this batch. </summary>
    [ObservableProperty] private string _quantityText = "";
    /// <summary>Explicit expiration time with time zone. </summary>
    [ObservableProperty] private string _expiresAtText = "";
}
