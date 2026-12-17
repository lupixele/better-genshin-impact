namespace BetterGenshinImpact.ViewModel.Pages.KeyMacro;

/// <summary>
/// Dropdown box options: value and display name
/// </summary>
/// <typeparam name="T">Option value type</typeparam>
/// <param name="Value">Option value</param>
/// <param name="Name">Display name</param>
public sealed record KeyMacroOption<T>(T Value, string Name);
