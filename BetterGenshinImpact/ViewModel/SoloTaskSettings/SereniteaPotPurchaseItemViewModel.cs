using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel.SoloTaskSettings;

/// <summary>The check draft of Dongtian Baobao products is only used for the current Chensong Pot mission. </summary>
public partial class SereniteaPotPurchaseItemViewModel : ObservableObject
{
    /// <summary>Product name, consistent with task identification and purchase parameters. </summary>
    public string Name { get; }

    /// <summary>Whether to purchase this product. </summary>
    [ObservableProperty] private bool _isSelected;

    /// <summary>Create check options from the product name and current purchase configuration. </summary>
    /// <param name="name">Product name. </param>
    /// <param name="isSelected">Whether purchase is currently configured. </param>
    public SereniteaPotPurchaseItemViewModel(string name, bool isSelected)
    {
        Name = name;
        _isSelected = isSelected;
    }
}
