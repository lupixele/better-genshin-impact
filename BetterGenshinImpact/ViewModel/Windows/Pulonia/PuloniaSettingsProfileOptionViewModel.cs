namespace BetterGenshinImpact.ViewModel.Windows.Pulonia;

/// <summary>
/// Set an item in the scheme drop-down box; an empty ID means no scheme is used.
/// </summary>
/// <param name="Id">Scheme ID. </param>
/// <param name="DisplayName">Display text. </param>
public sealed record PuloniaSettingsProfileOptionViewModel(string? Id, string DisplayName);
