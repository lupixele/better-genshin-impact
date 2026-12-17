namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// The source of the running account, written as <c>account_source</c> of the running record (serialized as a snake_case string).
/// </summary>
public enum PuloniaTaskAccountSource
{
    /// <summary> is scheduled to follow the current account, and the running account is the current account of the instance (<c>instance_current</c>). </summary>
    InstanceCurrent,
    /// The <summary> plan specifies the account, switch and verify the UID (<c>specified</c>) if necessary. </summary>
    Specified
}

/// <summary>
/// Following the UID comparison result at the start of the run of the current account, write <c>uid_check</c> in the run record; the run of the specified account is not compared.
/// </summary>
public enum PuloniaTaskUidCheck
{
    /// <summary>The UID read in the game is consistent with the current account (<c>matched</c>). </summary>
    Matched,
    /// <summary>The UID read in the game is inconsistent with the current account, and the operation continues as usual (<c>mismatched</c>). </summary>
    Mismatched,
    /// <summary>The current account does not have a UID, the game is not on the main interface, or the recognition failed and has not been compared (<c>skipped</c>). </summary>
    Skipped
}
