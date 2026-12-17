using System;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Pulonia.Models;

namespace BetterGenshinImpact.Pulonia.Services;

/// <summary>
/// Prepare, switch, and verify PC official accounts when the caller already holds a game input lease.
/// All methods use the running environment (<see cref="PuloniaGameTaskLease.Runtime"/>) in the lease and do not query the current binding.
/// </summary>
public interface IPuloniaGenshinAccountSwitcher
{
    /// <summary>
    /// Prepares the target account and returns the full verification UID; no additional input leases are held or created.
    /// First, return to the main interface to read the UID. If it is equal to the target UID, it will not switch; otherwise, it will switch according to the login information, and the target UID must be verified after switching.
    /// </summary>
    /// <param name="runtime">The running environment held by the caller’s lease</param>
    /// <param name="account">Target account, must fill in the complete UID</param>
    /// <param name="switchStarted"> Called once when you are about to leave the main interface to log out or log in; if it fails thereafter, the account logged in in the game will no longer be determined </param>
    /// <param name="ct">Cancel token</param>
    /// <returns>Verified complete UID</returns>
    Task<string> PrepareAsync(GameRuntime runtime, PuloniaGenshinAccountProfile account, Action switchStarted, CancellationToken ct);
    /// <summary>Only verify the current account. If it fails, it is prohibited to continue business operations. </summary>
    Task VerifyAsync(GameRuntime runtime, string expectedUid, CancellationToken ct);
    /// <summary>
    /// Only read the currently logged in UID: only take screenshots on the main interface for identification, no keys are pressed, up to about 3 seconds;
    /// Same as verification, only two consecutive new screenshots with the same complete UID will be used. Used to follow the current account's UID comparison and "read from current game".
    /// </summary>
    /// <param name="runtime">The running environment held by the caller’s lease</param>
    /// <param name="ct">Cancel token</param>
    /// <returns>Full UID; null</returns> when not in the main interface or recognition failure
    Task<string?> TryReadUidAsync(GameRuntime runtime, CancellationToken ct);
    /// <summary>Identify the current UID, create a new login ID picture for the specified account and return to the main interface; the picture will always be new and will not overwrite existing files. </summary>
    /// <param name="runtime">The running environment held by the caller’s lease</param>
    /// <param name="accountId">The account ID to which the picture belongs, used as the prefix of the new picture file name </param>
    /// <param name="ct">Cancel token</param>
    /// <returns>Verify UID and path of new image relative to User/Pulonia</returns>
    Task<(string Uid, string ImagePath)> CaptureCurrentAccountAsync(GameRuntime runtime, string accountId, CancellationToken ct);
}
