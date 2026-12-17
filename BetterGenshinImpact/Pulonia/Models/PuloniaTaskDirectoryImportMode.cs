namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// When adding a task, select the method of adding the route or recording directory.
/// </summary>
public enum PuloniaTaskDirectoryImportMode
{
    /// <summary>Saves directory references to fixed directory versions, and the resource list is expanded during run preparation. </summary>
    Reference,

    /// <summary>Expand the current file list into a task tree and create groups by subdirectories. </summary>
    Structured,

    /// <summary>Expand the current file list into the same group without retaining the subdirectory level. </summary>
    Flat
}
