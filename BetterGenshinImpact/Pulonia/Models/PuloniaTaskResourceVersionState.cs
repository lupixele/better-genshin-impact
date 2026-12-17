namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// The local warehouse status obtained from a resource check; the declared version is only for display, and the content fingerprint still determines whether there are updates.
/// </summary>
public sealed class PuloniaTaskResourceVersionState
{
    /// <summary>The content fingerprint of the current resource in the local warehouse; null when the pure task has no external resources. </summary>
    public string? CurrentContentVersion { get; }

    /// <summary>The current Git commit or file source version of the local repository; the old path resource is null. </summary>
    public string? CurrentRepositoryRevision { get; }

    /// <summary>Task usage version The version number declared in the resource body; null if it cannot be read or is not declared. </summary>
    public string? ApprovedDeclaredVersion { get; }

    /// <summary>The version number of the current resource in the local warehouse declared in the text; it is null when it cannot be read or is not declared. </summary>
    public string? CurrentDeclaredVersion { get; }

    /// <summary>Create an immutable resource check result. </summary>
    public PuloniaTaskResourceVersionState(string? currentContentVersion, string? currentRepositoryRevision,
        string? approvedDeclaredVersion, string? currentDeclaredVersion)
    {
        CurrentContentVersion = currentContentVersion;
        CurrentRepositoryRevision = currentRepositoryRevision;
        ApprovedDeclaredVersion = approvedDeclaredVersion;
        CurrentDeclaredVersion = currentDeclaredVersion;
    }
}
