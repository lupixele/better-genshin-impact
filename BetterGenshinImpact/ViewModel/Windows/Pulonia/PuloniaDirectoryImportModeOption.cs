using BetterGenshinImpact.Pulonia.Models;

namespace BetterGenshinImpact.ViewModel.Windows.Pulonia;

/// <summary>
/// Create a way to add a directory in a pop-up window.
/// </summary>
public sealed class PuloniaDirectoryImportModeOption
{
    /// <summary>
    /// Stable mode key, passed directly to the creation service.
    /// </summary>
    public PuloniaTaskDirectoryImportMode Mode { get; }

    /// <summary>
    /// User visible name.
    /// </summary>
    public string DisplayName { get; }

    /// <summary>
    /// Description of saving and subsequent editing behavior.
    /// </summary>
    public string Description { get; }

    /// <summary>
    /// Create a way to add a directory.
    /// </summary>
    public PuloniaDirectoryImportModeOption(PuloniaTaskDirectoryImportMode mode, string displayName, string description)
    {
        Mode = mode;
        DisplayName = displayName;
        Description = description;
    }
}
