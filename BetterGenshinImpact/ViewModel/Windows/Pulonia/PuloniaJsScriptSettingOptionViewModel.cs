using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel.Windows.Pulonia;

/// <summary>
/// An optional option in JS script multi-select settings.
/// </summary>
public partial class PuloniaJsScriptSettingOptionViewModel : ObservableObject
{
    /// <summary>
    /// The options display text and the value ultimately written to the script setting.
    /// </summary>
    public string Value { get; }

    /// <summary>
    /// Whether the current option is selected.
    /// </summary>
    [ObservableProperty]
    private bool _isSelected;

    /// <summary>
    /// Create a JS script multi-select setting item.
    /// </summary>
    public PuloniaJsScriptSettingOptionViewModel(string value, bool isSelected)
    {
        Value = value;
        _isSelected = isSelected;
    }
}
