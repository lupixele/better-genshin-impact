namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// The status file reads the results and explicitly marks whether a backup rollback has occurred.
/// </summary>
public sealed class PuloniaTaskStateLoadResult
{
    /// <summary>
    /// Status of successful read or first creation.
    /// </summary>
    public PuloniaTaskState State { get; }

    /// <summary>
    /// Whether to restore from backup due to official file corruption.
    /// </summary>
    public bool RecoveredFromBackup { get; }

    /// <summary>
    /// Build status reading results.
    /// </summary>
    public PuloniaTaskStateLoadResult(PuloniaTaskState state, bool recoveredFromBackup)
    {
        State = state;
        RecoveredFromBackup = recoveredFromBackup;
    }
}
