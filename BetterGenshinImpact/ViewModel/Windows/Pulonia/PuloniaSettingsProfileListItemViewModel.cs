namespace BetterGenshinImpact.ViewModel.Windows.Pulonia;

/// <summary>
/// An item in the list in the Project Management window.
/// </summary>
/// <param name="Id">Scheme ID. </param>
/// <param name="Name">Project name. </param>
/// <param name="SettingCount">The number of setting items included in the scheme. </param>
/// <param name="UsageCount">The number of nodes using it in the open plan. </param>
public sealed record PuloniaSettingsProfileListItemViewModel(string Id, string Name, int SettingCount, int UsageCount)
{
    /// <summary> Description of the second line of the list. </summary>
    public string Detail => $"{SettingCount} settings ·" + (UsageCount == 0 ? "Not used" : $"Used by {UsageCount} nodes");
}
