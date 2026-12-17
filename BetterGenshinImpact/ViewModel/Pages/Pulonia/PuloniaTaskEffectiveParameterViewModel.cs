namespace BetterGenshinImpact.ViewModel.Pages.Pulonia;

/// <summary>
/// Displays the final JSON value of a valid parameter and its nearest source.
/// </summary>
public sealed class PuloniaTaskEffectiveParameterViewModel
{
    /// <summary>
    /// Parameter name.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Compact value text of JSON type without losing it.
    /// </summary>
    public string Value { get; }

    /// <summary>
    /// Finally override the position description of this parameter.
    /// </summary>
    public string Source { get; }

    /// <summary>
    /// Create a row of valid parameter previews.
    /// </summary>
    public PuloniaTaskEffectiveParameterViewModel(string name, string value, string source)
    {
        Name = name;
        Value = value;
        Source = source;
    }
}
