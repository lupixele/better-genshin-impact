namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>Add the source type identified by the entrance to the local warehouse to decide whether to register directly or import offline packages. </summary>
public enum PuloniaLocalRepositorySourceKind
{
    /// <summary> Directly references the root directory of the warehouse maintained by the user. </summary>
    Directory,
    /// <summary>Verify and extract the ZIP warehouse package to the shared Repos directory. </summary>
    Zip
}
