using System;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.Core.Config;

/// <summary>
/// Plug-in and pluggable capability configuration. The plug-in's own settings are not placed here.
/// Both collections and items are observable, and ConfigChangeTracker tracks additions, deletions, and modifications and saves them automatically.
/// </summary>
[Serializable]
public partial class PluginConfig : ObservableObject
{
    /// <summary>
    /// Enabled plug-in identifier, enable plug-ins according to this list at startup.
    /// </summary>
    public ObservableCollection<string> EnabledPlugins { get; set; } = [];

    /// <summary>
    /// The selected implementation for each pluggable capability. Undocumented pluggable capabilities use the default implementation.
    /// </summary>
    public ObservableCollection<PluggableSelection> Selections { get; set; } = [];

    /// <summary>
    /// User-added plug-in store feed. The built-in sources are written in the code and are not saved here, see Docs/design/plugin-store.md section 4.
    /// </summary>
    public ObservableCollection<PluginStoreSourceConfig> CustomStoreSources { get; set; } = [];

    /// <summary>
    /// The currently selected store source ID; if it is empty or cannot be found, select the built-in source according to the interface language.
    /// </summary>
    [ObservableProperty]
    private string _selectedStoreSourceId = string.Empty;

    /// <summary>
    /// Whether the user has closed the permission prompt bar of the plug-in page.
    /// </summary>
    [ObservableProperty]
    private bool _permissionTipDismissed;
}

/// <summary>
/// User-added plug-in store feed.
/// </summary>
[Serializable]
public partial class PluginStoreSourceConfig : ObservableObject
{
    /// <summary>
    /// Source ID, generated when added (custom_ plus short GUID).
    /// </summary>
    [ObservableProperty]
    private string _id = string.Empty;

    /// <summary>
    /// display name.
    /// </summary>
    [ObservableProperty]
    private string _name = string.Empty;

    /// <summary>
    /// Index the address of store.json.
    /// </summary>
    [ObservableProperty]
    private string _url = string.Empty;
}

/// <summary>
/// An option for pluggable capabilities.
/// </summary>
[Serializable]
public partial class PluggableSelection : ObservableObject
{
    /// <summary>
    /// Pluggable capability identifier, such as ocr.
    /// </summary>
    [ObservableProperty]
    private string _pluggableId = string.Empty;

    /// <summary>
    /// Implementation identifier, such as ppocr_v5.model.
    /// </summary>
    [ObservableProperty]
    private string _implementationId = string.Empty;
}
