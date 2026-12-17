using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Helpers;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace BetterGenshinImpact.Service.ChildSession;

/// <summary>
/// The result of a repair.
/// </summary>
/// <param name="Success">Whether the repair is successful. </param>
/// <param name="Message">A one-sentence explanation for users. </param>
internal readonly record struct ChildSessionFixResult(bool Success, string Message);

/// <summary>
/// Automatic remediation of environmental issues.
///
/// Separate from <see cref="ChildSessionEnvironmentCheck"/>: there is only reading but no modification, here it is only modification but no judgment.
/// This way "see" and "modify" can be reviewed and tested independently.
///
/// Four hard constraints:
/// 1. Back up before changes and read back after changes - successful writing does not mean it takes effect;
/// 2. Before restarting the service, confirm that there are no clone sessions in use to avoid interrupting the screen the user is using;
/// 3. Dependent services are only added but not overwritten (the script for whole-key restoration flushes out Win11 dependencies here);
/// 4. If it can be repaired automatically, it must be really completed: if it involves file replacement, it must be re-verified with the same set of verification after the repair is completed.
///
/// Article 5 only applies to sfc: <b>never terminate a running sfc</b>.
/// The repair of sfc does not have the semantics of "cancel" - the process is killed, the replacement action is not lost, but is registered as
/// "Execute after restarting", the user will be stuck with "Update and shut down/restart" next time he boots up, and the problem will still occur if he runs sfc after that.
/// Asked to restart first. Therefore, when the timeout occurs or the user cancels, the wait is given up, and the process is left to run to completion on its own.
/// </summary>
internal static class ChildSessionEnvironmentFixer
{
    private static readonly ILogger Logger = ChildSessionDiagnosticsLog.Instance;

    /// <summary>The name of the service to be repaired. Desktop clones only deal with TermService. </summary>
    private const string TermServiceName = "TermService";

    /// <summary>
    /// Perform repairs by check item identification.
    /// </summary>
    /// <param name="issueId">The stability flag of the check item. </param>
    /// <param name="cancellationToken">Cancel token. </param>
    internal static ChildSessionFixResult Fix(string issueId, CancellationToken cancellationToken = default)
    {
        switch (issueId)
        {
            case "termservice-stopped":
                return FixTermServiceStopped();
            case "termservice-disabled":
                return FixTermServiceDisabled();
            case "rdp-disabled":
                return FixRdpDisabled(cancellationToken);
            case "rdp-wrapper":
                return FixServiceDll(cancellationToken);
            case "termservice-dll-type":
                return FixServiceDll(cancellationToken);
            case "termservice-key-broken":
                return FixServiceKey(cancellationToken);
            case "rdp-tool-persistence":
                return FixToolPersistence();
            case "termsrv-dll-tampered":
                return FixTermsrvDll(cancellationToken);
            default:
                return new ChildSessionFixResult(false, "There is no automatic fix for this issue, please follow the expanded instructions to fix it manually.");
        }
    }

    /// <summary>
    /// Start TermService.
    /// </summary>
    private static ChildSessionFixResult FixTermServiceStopped()
    {
        return ChildSessionServiceNativeMethods.TryStart("TermService", out var error)
            ? new ChildSessionFixResult(true, "Remote Desktop Service has started.")
            : new ChildSessionFixResult(false, error);
    }

    /// <summary>
    /// Change the disabled TermService back to "Manual" and start it.
    /// </summary>
    private static ChildSessionFixResult FixTermServiceDisabled()
    {
        if (!ChildSessionServiceNativeMethods.TrySetStartTypeToManual("TermService", out var configError))
        {
            return new ChildSessionFixResult(false, configError);
        }

        if (!ChildSessionServiceNativeMethods.TryStart("TermService", out var startError))
        {
            return new ChildSessionFixResult(false, $"The startup type has been changed to 'Manual', but {startError}");
        }

        return new ChildSessionFixResult(true, "The TermService startup type has been changed to 'Manual' and started.");
    }

    /// <summary>
    /// Open the remote desktop host: change fDenyTSConnections to 0, and then restart TermService to make the listener take effect.
    /// </summary>
    private static ChildSessionFixResult FixRdpDisabled(CancellationToken cancellationToken)
    {
        // It is meaningless to change the local value when group policy is delivered. Reject it directly to avoid the illusion that "it has been changed but it is useless".
        var policyValue = ChildSessionEnvironmentCheck.ReadInt(
            RegistryHive.LocalMachine,
            ChildSessionEnvironmentCheck.TerminalServerPolicyRegistryPath,
            "fDenyTSConnections");
        if (policyValue is not null)
        {
            return new ChildSessionFixResult(
                false,
                "This setting is issued by Group Policy and will be overwritten by changing the local registry. Please use gpedit.msc instead or contact your administrator.");
        }

        if (!TryWriteDword(
                ChildSessionEnvironmentCheck.TerminalServerRegistryPath,
                "fDenyTSConnections",
                0,
                out var writeError))
        {
            return new ChildSessionFixResult(false, writeError);
        }

        // Readback confirmation: Successful writing does not mean it takes effect.
        var after = ChildSessionEnvironmentCheck.ReadInt(
            RegistryHive.LocalMachine,
            ChildSessionEnvironmentCheck.TerminalServerRegistryPath,
            "fDenyTSConnections");
        if (after != 0)
        {
            return new ChildSessionFixResult(false, "The readback after writing to the registry is not 0, and the fix does not take effect.");
        }

        var restart = RestartTermService(cancellationToken);
        return restart.Success
            ? new ChildSessionFixResult(true, "Remote desktop has been enabled and the service has been restarted. If you are using a clone, you need to click 'Start' again.")
            : new ChildSessionFixResult(false, $"The registry has been changed back to 0, but {restart.Message}");
    }

    /// <summary>
    /// Write ServiceDll back to "native path + REG_EXPAND_SZ" and clean up the boot tasks that will cause it to be changed back.
    ///
    /// Covers two problems at the same time: the path is replaced by a third-party DLL, and the value itself is missing/wrong type.
    /// The revision methods of both are the same, the difference is only in the explanation copy.
    /// </summary>
    private static ChildSessionFixResult FixServiceDll(CancellationToken cancellationToken)
    {
        var entry = ChildSessionEnvironmentCheck.GetServiceDllEntry();

        // If you can't read the current value, you can't back it up, and you can't judge whether to repair it or not. At this time, hard writing is equivalent to blind modification.
        // It is better to directly tell the user that they need to escalate their rights than to give the illusion of "successful repair".
        if (entry.Unreadable)
        {
            return new ChildSessionFixResult(
                false,
                "Unable to read the Parameters key of TermService (insufficient permissions). Please run as administrator and try again.");
        }

        var hijacked = entry.Exists && ChildSessionEnvironmentCheck.IsServiceDllHijacked(entry.Value);
        var emptyValue = entry.Exists && string.IsNullOrWhiteSpace(entry.Value);
        var typeBroken = !entry.Exists || emptyValue
                         || entry.Kind != RegistryValueKind.ExpandString;

        if (!hijacked && !typeBroken)
        {
            return new ChildSessionFixResult(true, "ServiceDll already points to the native module and is of the correct type, no need to fix.");
        }

        var backupPath = WriteServiceDllBackup(entry);

        if (!TryWriteString(
                ChildSessionEnvironmentCheck.TermServiceParametersRegistryPath,
                "ServiceDll",
                ChildSessionEnvironmentCheck.GetNativeServiceDllPath(),
                RegistryValueKind.ExpandString,
                out var writeError))
        {
            return new ChildSessionFixResult(false, writeError);
        }

        var after = ChildSessionEnvironmentCheck.GetServiceDllEntry();
        if (!after.Exists || after.Kind != RegistryValueKind.ExpandString
            || string.IsNullOrWhiteSpace(after.Value)
            || ChildSessionEnvironmentCheck.IsServiceDllHijacked(after.Value))
        {
            return new ChildSessionFixResult(false, "After the registry is written, the readback still shows the old value, and the repair does not take effect.");
        }

        // Disable persistence first and then restart the service: the startup task of this type of tool will write back the DLL at the next startup.
        // Without cleaning them, this time the fix appears to be successful and the user reboots and it's broken again.
        var persistence = FixToolPersistence();
        var restart = RestartTermService(cancellationToken);

        if (!restart.Success)
        {
            return new ChildSessionFixResult(false, $"ServiceDll restored but {restart.Message}");
        }

        var message = "Restored to native termsrv.dll and restarted Remote Desktop Services."
                      + "Note: The ability for multiple users to perform concurrent remote desktops is no longer available.";
        if (backupPath is not null)
        {
            message += $"The original value has been backed up to {backupPath}.";
        }

        // If the boot items are not cleared, it will not be considered an overall success: if the task is still there, the patch will be written back next time the computer is booted.
        // The merging logic is handed over to AppendNote, keeping the same rules as FixTermsrvDll.
        return AppendNote(new ChildSessionFixResult(true, message), persistence);
    }

    /// <summary>
    /// Restores TermService service key fields that were overridden by integer keys.
    /// </summary>
    private static ChildSessionFixResult FixServiceKey(CancellationToken cancellationToken)
    {
        var deviations = ChildSessionEnvironmentCheck.GetServiceKeyDeviations();
        if (deviations.Count == 0)
        {
            return new ChildSessionFixResult(true, "The service key fields are all fine and no need to be fixed.");
        }

        var backupPath = WriteServiceKeyBackup(deviations);
        var failures = new List<string>();

        // When written through the registry, the old configuration is still in the SCM memory, and the system must be restarted to read it again.
        // Make a note of whether you have reached this retreat, and tell the user truthfully at the end.
        var needsReboot = false;

        foreach (var deviation in deviations)
        {
            var ok = deviation.Field switch
            {
                "ImagePath" => TrySetImagePath(ref needsReboot),
                "ObjectName" => TrySetObjectName(ref needsReboot),
                "DependOnService" => TrySetDependencies(ref needsReboot),
                _ => true
            };

            if (!ok)
            {
                failures.Add(deviation.Field);
            }
        }

        if (failures.Count > 0)
        {
            return new ChildSessionFixResult(
                false,
                $"Recovery failed for the following fields: {string.Join('、', failures)}.");
        }

        var restart = RestartTermService(cancellationToken);
        if (!restart.Success)
        {
            return new ChildSessionFixResult(false, $"Service key restored but {restart.Message}");
        }

        var message = "The TermService service key has been restored to its default value (dependencies are only appended).";
        if (needsReboot)
        {
            message += "Some of the fields are written through the registry, and the computer needs to be restarted before the service can read the new configuration.";
        }

        if (backupPath is not null)
        {
            message += $"The original value has been backed up to {backupPath}.";
        }

        return new ChildSessionFixResult(true, message);
    }

    /// <summary>
    /// Change the executable image of TermService.
    ///
    /// Go to <c>ChangeServiceConfig</c> first: SCM will use the new configuration immediately. When writing directly to the registry
    /// The old value is still in the SCM memory, but the new value is the new value when reading back the registry - "repair successful" but the service still cannot be started.
    /// </summary>
    private static bool TrySetImagePath(ref bool needsReboot)
    {
        var systemDirectory = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var imagePath = Path.Combine(systemDirectory, "svchost.exe") + " -k NetworkService";

        if (ChildSessionServiceNativeMethods.TryChangeServiceConfig(
                TermServiceName, imagePath, null, null, out _))
        {
            return true;
        }

        if (!TryWriteString(
                ChildSessionEnvironmentCheck.TermServiceKeyPath,
                "ImagePath",
                @"%SystemRoot%\System32\svchost.exe -k NetworkService",
                RegistryValueKind.ExpandString,
                out _))
        {
            return false;
        }

        needsReboot = true;
        return true;
    }

    /// <summary>
    /// Change the running account of TermService. Go to SCM first, and return to the registry if it fails.
    /// </summary>
    private static bool TrySetObjectName(ref bool needsReboot)
    {
        if (ChildSessionServiceNativeMethods.TryChangeServiceConfig(
                TermServiceName, null, @"NT AUTHORITY\NetworkService", null, out _))
        {
            return true;
        }

        if (!TryWriteString(
                ChildSessionEnvironmentCheck.TermServiceKeyPath,
                "ObjectName",
                @"NT AUTHORITY\NetworkService",
                RegistryValueKind.ExpandString,
                out _))
        {
            return false;
        }

        needsReboot = true;
        return true;
    }

    /// <summary>
    /// Complete the missing service dependencies (only add, do not delete other dependencies that already exist on the machine).
    /// </summary>
    private static bool TrySetDependencies(ref bool needsReboot)
    {
        var merged = MergeServiceDependencies();
        if (merged is { Length: > 0 }
            && ChildSessionServiceNativeMethods.TryChangeServiceConfig(
                TermServiceName, null, null, merged, out _))
        {
            return true;
        }

        if (!TryAppendServiceDependencies(out _))
        {
            return false;
        }

        needsReboot = true;
        return true;
    }

    /// <summary>
    /// Current dependencies + RPCSS (Added StateRepository on Win11), maintaining the original order.
    /// </summary>
    private static string[]? MergeServiceDependencies()
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var serviceKey = baseKey.OpenSubKey(ChildSessionEnvironmentCheck.TermServiceKeyPath);
            if (serviceKey is null)
            {
                return null;
            }

            var current = serviceKey.GetValue("DependOnService") as string[] ?? [];
            var merged = new List<string>(current);

            // The dependency list of ChangeServiceConfig is to replace the entire table. Only sending the service name will cause DependOnGroup
            // Erase them all together. Group dependencies are represented by "+group name" in the list and are brought back as they are.
            foreach (var group in serviceKey.GetValue("DependOnGroup") as string[] ?? [])
            {
                var entry = "+" + group.TrimStart('+');
                if (!merged.Exists(x => string.Equals(x, entry, StringComparison.OrdinalIgnoreCase)))
                {
                    merged.Add(entry);
                }
            }

            void Ensure(string name)
            {
                if (!merged.Exists(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase)))
                {
                    merged.Add(name);
                }
            }

            Ensure("RPCSS");

            // The same criterion as the inspection side: Win10’s TermService only relies on RPCSS when shipped from the factory.
            // Adding StateRepository will write a dependency that the system does not have (this class can only be added, not deleted, and cannot be restored).
            // Once the user sets StateRepository to disabled, TermService will 1075 fail to get up.
            if (OsVersionHelper.IsWindows11_OrGreater)
            {
                Ensure("StateRepository");
            }

            return merged.ToArray();
        }
        catch (Exception exception) when (exception is SecurityException
                                              or UnauthorizedAccessException
                                              or IOException)
        {
            return null;
        }
    }

    /// <summary>
    /// Clean up the persistent items of the RDP cracking tool: delete the XML after the scheduled task exports, and delete the value after backing up the auto-start items.
    /// </summary>
    private static ChildSessionFixResult FixToolPersistence()
    {
        var hits = ChildSessionEnvironmentCheck.GetToolPersistenceHits();
        if (hits.Count == 0)
        {
            // When the scan is incomplete, "no hit" does not mean "none": when the task is hidden in a directory that cannot be read,
            // Reporting "No startup items that need to be cleaned were found" will make users think that it has been cleaned.
            return ChildSessionEnvironmentCheck.IsTaskScanIncomplete()
                ? new ChildSessionFixResult(
                    false,
                    "The system denies access to some task directories, the scan is incomplete, and it is impossible to confirm whether there are any remaining ones."
                    + "Please recheck as an administrator and try again.")
                : new ChildSessionFixResult(true, "No startup items that need to be cleaned were found.");
        }

        var backupDirectory = CreateToolBackupDirectory();
        var removedTasks = 0;
        var removedValues = 0;
        var failures = new List<string>();

        foreach (var hit in hits)
        {
            if (hit.Kind == "task")
            {
                if (RemoveScheduledTask(hit.TaskPath, backupDirectory))
                {
                    removedTasks++;
                }
                else
                {
                    failures.Add(hit.Target);
                }

                continue;
            }

            if (RemoveRunValue(hit, backupDirectory))
            {
                removedValues++;
            }
            else
            {
                failures.Add(hit.Target);
            }
        }

        ChildSessionEnvironmentCheck.InvalidateScanCache();

        if (failures.Count > 0)
        {
            return new ChildSessionFixResult(
                false,
                $"Failed to clean up some boot items: {string.Join('；', failures)}");
        }

        return new ChildSessionFixResult(
            true,
            $"{removedTasks} scheduled tasks and {removedValues} self-started items have been cleared, and the backup is in {backupDirectory}.");
    }

    /// <summary>
    /// Fix directly patched (or missing) termsrv.dll.
    ///
    /// Use sfc /verifyfile for judgment, so the same ruler is used for repair acceptance: after copying, it must be reviewed and passed to be considered successful.
    /// Otherwise, roll back the original file and move on to the next step - don't declare it repaired just because "it looks like the copy was successful".
    ///
    /// Repair sequence: Tool backup and restore → sfc /scanfile → sfc /scannow (independent window).
    /// The first two steps are run in the window where TermService is stopped and rechecked on the spot: the file is not mapped and sfc can be replaced on the spot.
    /// The fix takes effect immediately, no need to restart. Only when a single file cannot be repaired can you retreat to a full scan.
    /// </summary>
    private static ChildSessionFixResult FixTermsrvDll(CancellationToken cancellationToken)
    {
        // This must be verified once, and the cache cannot be read. When the cache expires or the background verification has not been completed,
        // GetTermsrvState() returns the "unverified" state with Verified=false, which the guard cannot stop.
        // The subsequent process will still stop the service, overwrite the system DLL, and may even run all the way to sfc /scannow.
        // It's not worthwhile to pay these prices for an otherwise intact document, so get an authoritative conclusion first before taking action.
        var state = ChildSessionEnvironmentCheck.VerifyTermsrvNow();
        if (state.Exists && state.Verified && state.Intact)
        {
            return new ChildSessionFixResult(true, "termsrv.dll is consistent with the system component library and does not need to be repaired.");
        }

        if (state.Exists && !state.Verified)
        {
            // sfc will definitely fail when privileges are not raised. Treat "failed to verify" as "modified" to fix system files that may have been accidentally damaged.
            return new ChildSessionFixResult(
                false,
                "Unable to verify termsrv.dll (usually not running as administrator). To avoid accidentally modifying system files, no modifications have been made this time. Please elevate your rights and try again.");
        }

        // If the file has been modified, clear the boot task of "write the patch back" together, otherwise the changes will be reverted after the restore and restart.
        // Must be retrieved before restoration: after the files are consistent, the condition of "whether to deep scan" will no longer hold.
        // Tasks hidden in the system subtree will be missed.
        var persistence = ChildSessionEnvironmentCheck.GetToolPersistenceHits().Count > 0
            ? FixToolPersistence()
            : (ChildSessionFixResult?)null;

        var system32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var termsrvPath = Path.Combine(system32, "termsrv.dll");

        // 1) Use the tool's own backup to restore, but it must be reviewed and passed.
        string? backupStopFailure = null;
        foreach (var backupName in state.Backups)
        {
            var backupPath = Path.Combine(system32, backupName);
            if (!File.Exists(backupPath))
            {
                continue;
            }

            var restore = TryRestoreTermsrvFromBackup(
                termsrvPath, backupPath, cancellationToken, out var restoreStopError);
            backupStopFailure ??= restoreStopError;

            if (restore is not null)
            {
                return AppendNote(restore.Value, persistence);
            }

            // When the service cannot be stopped, replacing the next backup will lead to the same outcome: the DLL is still mapped, and the copy will inevitably fail.
            // Break out of the loop and leave it to the sfc below to give a conclusion - the service must also be stopped there, and the reason for the failure is more specific.
            if (restoreStopError is not null)
            {
                break;
            }
        }

        // 2) Use sfc /scanfile to repair in place: only this one file will be verified, which will take a few seconds to tens of seconds.
        //    The key is that it runs in the window where the service is stopped - the file is not mapped, and the repair can be done on the spot.
        //    It is not occupied like /scannow and can only be registered after restart.
        cancellationToken.ThrowIfCancellationRequested();

        var scanfileRepair = TryRepairTermsrvWithSfcScanfile(
            termsrvPath, cancellationToken, out var scanfileStopError);
        if (scanfileRepair is not null)
        {
            return AppendNote(scanfileRepair.Value, persistence);
        }

        // 3) Digging in: Return the complete scan, but do not wait in this process.
        //    The progress and conclusion are returned to sfc's own console, and we don't need to parse its output.
        //    It will not be killed because of timeout - if it is killed, the replacement will be registered as "execution after restart".
        //    The user is forced to "update and restart" the next time they turn on the computer, which is much worse than waiting a few more minutes.
        var launch = LaunchSfcScannowInConsole();

        var launchResult = launch switch
            {
                SfcLaunch.Launched => new ChildSessionFixResult(
                    false,
                    "已在新窗口启动完整的 sfc /scannow（通常 5~15 分钟）。请不要关闭该窗口——"
                    + "If the repair of sfc is interrupted, it will be converted to 'execute after restarting', and it will be forcibly repaired next time it is booted."
                    + "After the conclusion appears in the window, retest; if prompted to restart, please restart and test again."),

                // Last time /scannow was still running. Opening another one will cause two sfcs to grab the same file.
                // And they will all register pending and execute them together after restarting.
                SfcLaunch.AlreadyRunning => new ChildSessionFixResult(
                    false,
                    "There is already an sfc running and it is not started again this time. Just wait until it's over and retest."),

                _ => new ChildSessionFixResult(
                    false,
                    "无法自动启动 sfc /scannow，请以管理员身份打开命令行，手动执行 sfc /scannow。")
            };

        if (backupStopFailure is not null || scanfileStopError is not null)
        {
            // The root cause should be shown to the user along with the conclusion: only left in the log, the user will only see "sfc ran but it is still inconsistent."
            // Let’s talk about the two steps separately - the backup failed to stop the service, and the in-place repair stopped. This situation cannot be confused into one sentence: "none of them were carried out."
            launchResult = launchResult with
            {
                Message = (backupStopFailure is not null
                              ? $"Unable to stop Remote Desktop Service ({backupStopFailure}) during backup and restore."
                              : string.Empty)
                          + (scanfileStopError is not null
                              ? $"Unable to stop Remote Desktop Services during in-place repair ({scanfileStopError})."
                              : string.Empty)
                          + launchResult.Message
            };
        }

        return AppendNote(launchResult, persistence);
    }

    /// <summary>
    /// Incorporate the conclusion of "cleaning up persistent items by the way" into the main result to prevent users from only seeing "repaired" but not knowing that the task has been paid off.
    /// </summary>
    private static ChildSessionFixResult AppendNote(
        ChildSessionFixResult result,
        ChildSessionFixResult? persistence)
    {
        if (persistence is not { } note || string.IsNullOrWhiteSpace(note.Message))
        {
            return result;
        }

        return result with
        {
            // If the startup items are not cleared, it cannot be considered an overall success: the files have been restored, the tasks are still there, and the patches will still be written back next time the computer is started.
            Success = result.Success && note.Success,
            Message = result.Message + " " + note.Message
        };
    }

    /// <summary>
    /// Use backup to overwrite termsrv.dll, then use sfc to review after overwriting. If the review fails, it will be rolled back and null will be returned, allowing the caller to continue with sfc.
    /// </summary>
    private static ChildSessionFixResult? TryRestoreTermsrvFromBackup(
        string termsrvPath,
        string backupPath,
        CancellationToken cancellationToken,
        out string? stopFailure)
    {
        stopFailure = null;

        if (HasActiveChildSession())
        {
            // Overriding a DLL being used by a service will stop the service; prefer not to do so while there is an active session.
            return new ChildSessionFixResult(
                false,
                "A running desktop clone session was detected. Please close the clone first and try again."
                + "Otherwise, restarting the service will shut down the programs inside it.");
        }

        var safetyCopy = Path.Combine(
            GetDataDirectory(),
            "termsrv.dll.replaced-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));

        var stoppedDependents = new List<string>();
        var termServiceStopped = false;
        // When the rollback fails, a DLL that fails the verification will be left on the disk, and the service cannot be started at this time.
        var restoreSafeToStart = true;

        try
        {
            if (File.Exists(termsrvPath))
            {
                File.Copy(termsrvPath, safetyCopy, overwrite: true);
            }

            // SCM will refuse to stop TermService when the dependent service is running (error 1051), and must be stopped first:
            // If a DLL being loaded is overwritten without stopping the service, the copy will fail and the time-consuming sfc /scannow will be returned in vain.
            //
            // The flag must be set in advance: TryStop is waiting for the state to converge after issuing a stop request, and will return false when the wait times out.
            // The service may have been stopped or is being stopped at this moment. Skipping TryStart at this time is equivalent to turning off the remote desktop without returning it.
            // TryStart directly returns success to the running service, and calling it multiple times has no side effects.
            termServiceStopped = true;
            if (!TryStopTermService(stoppedDependents, out var stopError, cancellationToken))
            {
                // Returning null lets the caller continue with sfc, but with the reason out:
                // If you only write logs, the user will only see "sfc has been run and it is still inconsistent."
                Logger.LogWarning("Failed to stop TermService, skipping backup and restore: {Error}", stopError);
                stopFailure = stopError;
                return null;
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Copy(backupPath, termsrvPath, overwrite: true);

            // The verification only looks at the file hash, and can be done even when the service is stopped. Check it first and then decide whether to restart.
            // Avoid having to toss the service one more time for rollback.
            var after = ChildSessionEnvironmentCheck.VerifyTermsrvNow();
            if (after.Exists && after.Verified && after.Intact)
            {
                return new ChildSessionFixResult(
                    true,
                    $"Termsrv.dll has been restored using {Path.GetFileName(backupPath)} (the original file is backed up in {safetyCopy}).");
            }

            // This backup is not the original: roll back, don't leave the system in a worse state.
            // The service is still stopped at the moment, just cover it back without stopping again.
            if (File.Exists(safetyCopy))
            {
                try
                {
                    File.Copy(safetyCopy, termsrvPath, overwrite: true);
                }
                catch (Exception rollbackException) when (rollbackException is IOException
                                                              or UnauthorizedAccessException
                                                              or SecurityException)
                {
                    // The rollback also failed: the unqualified DLL is still on disk, leave it to finally and remember not to restart the service.
                    restoreSafeToStart = false;
                    Logger.LogError(
                        rollbackException,
                        "回滚 termsrv.dll 失败，当前文件未通过校验，远程桌面服务将保持停止状态，请运行 sfc /scannow 修复后重启电脑。");
                }
            }

            if (!restoreSafeToStart)
            {
                // Rollback failed: What remains on the disk is the unqualified DLL we just replaced.
                // At this time, you cannot hand over null to the caller and continue with sfc /scanfile - that step will stop the service again.
                // Restarting unconditionally at the end is equivalent to reloading this untrusted file, which just bypasses the finally guard.
                // So far, let’s explain “manual full scan + restart” clearly.
                return new ChildSessionFixResult(
                    false,
                    "The backup and restore failed, and the rollback failed to write back the original files. To prevent Remote Desktop Services from loading an untrusted file,"
                    + "服务已保持停止状态。请以管理员身份运行 sfc /scannow 修复，然后重启电脑。");
            }

            Logger.LogWarning("Backup {Backup} failed sfc verification and has been rolled back.", Path.GetFileName(backupPath));
            return null;
        }
        catch (Exception exception) when (exception is IOException
                                              or UnauthorizedAccessException
                                              or SecurityException)
        {
            Logger.LogWarning(exception, "Restoring termsrv.dll from backup failed.");
            return null;
        }
        finally
        {
            // When the rollback fails, files that fail the verification are left on the disk: at this time, TermService cannot be restarted.
            // Dependent services cannot be restored either - when SCM starts a service such as UmRdpService, it will
            // If TermService is pulled together, the bad DLL will also be loaded. So skip the whole block and wait until sfc is completed.
            //
            // In all other cases, the service must be pulled back, otherwise the user will be left with a parked remote desktop service.
            if (restoreSafeToStart)
            {
                if (termServiceStopped
                    && !ChildSessionServiceNativeMethods.TryStart(TermServiceName, out var startError))
                {
                    Logger.LogWarning("Failed to restart TermService after the restore process: {Error}", startError);
                }

                RestoreDependents(stoppedDependents);
            }
        }
    }

    /// <summary>
    /// Use <c>sfc /scanfile=</c> to repair termsrv.dll in place when TermService is stopped.
    ///
    /// Two advantages compared to /scannow:
    /// 1. Only one file is verified, which takes a few seconds to tens of seconds. The user does not have to wait for a complete scan;
    /// 2. The service is stopped and the file is not mapped. sfc can be replaced on the spot without waiting for restart to take effect.
    /// </summary>
    /// <returns>The result will be returned if it is repaired; if it is not repaired, it will return null and the caller will hand over the details. </returns>
    private static ChildSessionFixResult? TryRepairTermsrvWithSfcScanfile(
        string termsrvPath,
        CancellationToken cancellationToken,
        out string? stopFailure)
    {
        stopFailure = null;

        if (HasActiveChildSession())
        {
            return new ChildSessionFixResult(
                false,
                "A running desktop clone session was detected. Please close the clone first and try again."
                + "Otherwise, restarting the service will shut down the programs inside it.");
        }

        var stoppedDependents = new List<string>();
        var termServiceStopped = false;

        try
        {
            // The flag bit is set in advance: TryStop is waiting for state convergence, and will return false when waiting for timeout.
            // But the service may have stopped at this moment. Skipping TryStart is equivalent to turning off the remote desktop without returning it.
            termServiceStopped = true;
            if (!TryStopTermService(stoppedDependents, out var stopError, cancellationToken))
            {
                Logger.LogWarning("停止 TermService 失败，跳过 sfc /scanfile 修复：{Error}", stopError);
                stopFailure = stopError;
                return null;
            }

            cancellationToken.ThrowIfCancellationRequested();

            var outcome = RunSfcScanfile(termsrvPath);
            Logger.LogInformation("sfc /scanfile 结果：{Description}", outcome.Description);

            if (outcome.Deferred)
            {
                // There is already sfc running, or it has timed out and is still running. At this time, you can neither kill nor raise another one.
                // /scannow tells the truth - if two sfcs change the same file at the same time, CBS will fight with each other.
                return new ChildSessionFixResult(
                    false,
                    $"{outcome.Description}, please check again later (repair may still be in progress in the background).");
            }

            // Only the file itself is recognized, and the exit code is not guessed: sfc returns 0, which may be "inherently consistent".
            // It may be "fixed", or it may be "registered to be repaired after restarting", the three are inseparable.
            var after = ChildSessionEnvironmentCheck.VerifyTermsrvNow();
            if (after.Exists && after.Verified && after.Intact)
            {
                return new ChildSessionFixResult(
                    true,
                    $"Termsrv.dll ({outcome.Description}) has been fixed in-place without restarting.");
            }

            Logger.LogWarning(
                "sfc /scanfile 未能修复 termsrv.dll（{Description}），转入完整扫描。", outcome.Description);
            return null;
        }
        finally
        {
            // Even if the repair fails, the service must be brought back: users cannot lose their remote desktop because of a failed repair.
            // sfc uses transactional replacement, which will not leave half-written files, so there is no need to roll back the backup here.
            // Worried that restarting the service will load the bad DLL.
            if (termServiceStopped
                && !ChildSessionServiceNativeMethods.TryStart(TermServiceName, out var startError))
            {
                Logger.LogWarning("sfc /scanfile 结束后重启 TermService 失败：{Error}", startError);
            }

            RestoreDependents(stoppedDependents);
        }
    }

    /// <summary>
    /// Results of a single file scan.
    /// </summary>
    /// <param name="ExitCode">sfc exit code; -1 when not running. </param>
    /// <param name="Description">A sentence for users to read. </param>
    /// <param name="Deferred">No conclusion was reached this time: either sfc is already running, or it has timed out and is still running. </param>
    private readonly record struct SfcOutcome(int ExitCode, string Description, bool Deferred = false);

    /// <summary>
    /// Run <c>sfc /scanfile=</c> and wait for it to finish.
    ///
    /// Two "never"s:
    /// 1. <b>Never kill the process </b> - if the repair of sfc is interrupted, it will only become pending, and it will be forced to run again next time you boot;
    /// 2. <b>Never afford a second sfc</b> - if two sfcs modify the same file at the same time, CBS will fight with each other.
    ///    Therefore, when there is already sfc running, or the timeout has not ended yet, a Deferred is returned to let the caller stop.
    /// </summary>
    private static SfcOutcome RunSfcScanfile(string path)
    {
        var gate = ChildSessionEnvironmentCheck.SfcGate;

        // It shares the same gate with background verification: background verifyfile only takes a few seconds, and it is more cost-effective to wait for a while than to crash.
        if (!gate.Wait(TimeSpan.FromSeconds(30)))
        {
            return new SfcOutcome(-1, "There is already sfc running, but this repair has not started.", Deferred: true);
        }

        var gateHandedOver = false;
        Process? process = null;
        try
        {
            var sfc = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.System),
                "sfc.exe");

            if (!File.Exists(sfc))
            {
                return new SfcOutcome(-1, "sfc.exe not found");
            }

            // No need for using: when timeout occurs, the ownership of the process along with the gate must be handed over to the background.
            // Dispose in advance here will cause the background WaitForExit to lose its handle.
            process = Process.Start(new ProcessStartInfo
            {
                FileName = sfc,
                Arguments = $"/scanfile={path}",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,

                // sfc output is UTF-16LE. It is not assumed that what this line reads is a bunch of \0 garbled characters.
                StandardOutputEncoding = Encoding.Unicode
            });

            if (process is null)
            {
                return new SfcOutcome(-1, "sfc failed to start");
            }

            // You must first suspend reading and then wait to exit: when the output exceeds the pipe buffer, the child process will be stuck in writing, and both parties will wait to die together.
            var outputTask = process.StandardOutput.ReadToEndAsync();
            var started = process;

            var deadline = DateTime.UtcNow + TimeSpan.FromMinutes(2);
            while (!started.WaitForExit(500))
            {
                if (DateTime.UtcNow > deadline)
                {
                    // As long as the process is still alive, let it run to completion: you can neither kill nor start another one here.
                    // The gate cannot be placed on the spot - placing it is equivalent to allowing the next sfc to come in and grab the same file as the still alive one.
                    // The ownership is handed over to the backend, and it can be released after it actually exits.
                    HandOverGateUntilExit(started, gate);
                    gateHandedOver = true;
                    process = null;
                    return new SfcOutcome(-1, "sfc /scanfile 超过 2 分钟仍在运行", Deferred: true);
                }
            }

            var text = outputTask.GetAwaiter().GetResult();
            return new SfcOutcome(started.ExitCode, DescribeSfcOutput(text, started.ExitCode));
        }
        catch (Exception exception) when (exception is InvalidOperationException
                                              or System.ComponentModel.Win32Exception
                                              or IOException)
        {
            Logger.LogWarning(exception, "运行 sfc /scanfile 失败。");
            return new SfcOutcome(-1, "sfc /scanfile 运行失败");
        }
        finally
        {
            process?.Dispose();
            if (!gateHandedOver)
            {
                gate.Release();
            }
        }
    }

    /// <summary>
    /// Give ownership of the gate to the sfc process: wait until it actually exits before releasing it.
    ///
    /// The process is still alive during the timeout, and releasing in place is equivalent to allowing a second sfc to come in and modify the same file - CBS will fight with each other,
    /// And we either couldn't reach a conclusion or corrupted the document. Hanging in the background and waiting for the process to exit is the only honest thing to do.
    /// </summary>
    private static void HandOverGateUntilExit(Process process, SemaphoreSlim gate)
    {
        _ = Task.Run(() =>
        {
            try
            {
                process.WaitForExit();
            }
            catch (Exception exception) when (exception is InvalidOperationException
                                                  or System.ComponentModel.Win32Exception)
            {
                Logger.LogWarning(exception, "等待超时的 sfc /scanfile 退出失败。");
            }
            finally
            {
                process.Dispose();
                gate.Release();
            }
        });
    }

    /// <summary>
    /// Compress the Chinese output of sfc into a sentence that can be put into the UI.
    /// If no match is found, the exit code will be returned - the text changes with the system language and cannot be used as a basis for judgment.
    /// The judgment will always be based on the retest result of <see cref="ChildSessionEnvironmentCheck.VerifyTermsrvNow"/>.
    /// </summary>
    private static string DescribeSfcOutput(string output, int exitCode)
    {
        if (output.Contains("No integrity violations found", StringComparison.Ordinal))
        {
            return "The verification passed and no damage was found.";
        }

        if (output.Contains("cannot be repaired", StringComparison.Ordinal))
        {
            return "Corruption found but sfc could not repair";
        }

        if (output.Contains("Successfully repaired", StringComparison.Ordinal))
        {
            return "Corrupted files repaired";
        }

        if (output.Contains("Restart", StringComparison.Ordinal)
            || output.Contains("Restart", StringComparison.Ordinal))
        {
            return "sfc requires a restart to complete";
        }

        return $"sfc returns {exitCode}";
    }

    /// <summary>
    /// The start-up result of the scan.
    /// </summary>
    private enum SfcLaunch
    {
        Launched,
        AlreadyRunning,
        Failed
    }

    /// <summary>
    /// An independent command line window pops up and runs <c>sfc /scannow</c>, and returns the progress and conclusions to sfc itself.
    ///
    /// Deliberately not waiting, redirecting, or killing the process:
    /// 1. It is a guarantee. It is normal to run for a few minutes. There is no point in leaving the main program stuck there;
    /// 2. The repair of sfc cannot be truly interrupted - being killed will only register the replacement action to the next boot.
    ///    The user will be pushed into "Update and shut down/restart", and then run sfc and will be asked to restart first.
    ///    Instead of risking termination, let it run its course.
    ///
    /// When we get here, TermService has resumed running, and termsrv.dll is in the mapped state again.
    /// Therefore, this scan will probably register pending and then replace it after restarting - this is expected behavior.
    /// The caller will write "restart may be required" into the user's words.
    /// </summary>
    private static SfcLaunch LaunchSfcScannowInConsole()
    {
        // SfcGate is not supported here: this scan will take several minutes, and occupying the gate will block all background reviews.
        // Change to check process - it can block "sfc opened by the user" and "window left last time" at the same time.
        if (IsSfcRunning())
        {
            Logger.LogInformation("The sfc process is already running, skipping the scan.");
            return SfcLaunch.AlreadyRunning;
        }

        try
        {
            var sfc = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.System),
                "sfc.exe");

            if (!File.Exists(sfc))
            {
                Logger.LogWarning("sfc.exe cannot be found and the scan cannot be started.");
                return SfcLaunch.Failed;
            }

            // The outer cmd uses start to explicitly open a new console, and the inner /k leaves the window open.
            // The user can see the output of sfc and the final conclusion.
            // Start cmd directly without CreateNoWindow=false: if the parent process already has a console
            // (For example, when this program is started from the terminal), the child process will be attached to the same window and it will look like it is stuck.
            // Do not include Chinese in the command line: parameters can easily become garbled after being converted by the cmd code page, so the prompt should be placed in the UI copy.
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                Arguments = "/c start \"\" cmd.exe /k sfc /scannow",
                UseShellExecute = false,
                CreateNoWindow = true
            });

            if (process is null)
            {
                return SfcLaunch.Failed;
            }

            Logger.LogInformation("已在独立命令行窗口启动 sfc /scannow。");
            return SfcLaunch.Launched;
        }
        catch (Exception exception) when (exception is InvalidOperationException
                                              or System.ComponentModel.Win32Exception
                                              or IOException)
        {
            Logger.LogWarning(exception, "启动 sfc /scannow 窗口失败。");
            return SfcLaunch.Failed;
        }
    }

    /// <summary>
    /// Is there already sfc running?
    ///
    /// Check by process name instead of checking our gate: the gate only cares about this process, and sfc is something that users can also open by themselves.
    /// If it cannot be found (insufficient permissions, etc.), it will be treated as if it is not there - it would be better to start it one more time than to completely invalidate the cover.
    /// </summary>
    private static bool IsSfcRunning()
    {
        Process[] processes;
        try
        {
            processes = Process.GetProcessesByName("sfc");
        }
        catch (Exception exception) when (exception is InvalidOperationException
                                              or System.ComponentModel.Win32Exception)
        {
            Logger.LogWarning(exception, "The sfc process cannot be enumerated and is treated as 'not running'.");
            return false;
        }

        try
        {
            return processes.Length > 0;
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }
    }

    // ---------------- Auxiliary ----------------

    /// <summary>
    /// Restart TermService. First make sure there are no active clone sessions to avoid interrupting the current user.
    /// </summary>
    private static ChildSessionFixResult RestartTermService(CancellationToken cancellationToken)
    {
        if (HasActiveChildSession())
        {
            return new ChildSessionFixResult(
                false,
                "A running desktop clone session was detected. Please close the clone first and try again."
                + "Otherwise, restarting the service will shut down the programs inside it.");
        }

        // TermService usually runs with dependencies (UmRdpService depends on it). There are dependencies at runtime
        // SCM will simply refuse to stop (error 1051), so stop them first, restart them and then bring them back as they were.
        var stoppedDependents = new List<string>();

        try
        {
            if (!TryStopTermService(stoppedDependents, out var stopError, cancellationToken))
            {
                // The most common reason is that the dependency is not stopped. Let’s make it clear here and don’t let users guess at 1051.
                return new ChildSessionFixResult(
                    false,
                    $"{stopError}If it fails repeatedly, restart your computer and try again.");
            }

            cancellationToken.ThrowIfCancellationRequested();

            if (!ChildSessionServiceNativeMethods.TryStart(TermServiceName, out var startError))
            {
                return new ChildSessionFixResult(false, $"Service stopped but failed to restart: {startError}");
            }
        }
        finally
        {
            RestoreDependents(stoppedDependents);
        }

        return new ChildSessionFixResult(true, "Remote Desktop Services has been restarted.");
    }

    /// <summary>
    /// Stop TermService together with running dependent services.
    ///
    /// SCM will refuse to stop the main service when dependent services are running (error 1051), so stop them one by one first.
    /// The stopped service name is written into <paramref name="stoppedDependents"/>, when the caller finishes
    /// Hand it over to <see cref="RestoreDependents"/> and pull it back in reverse order.
    /// </summary>
    private static bool TryStopTermService(
        List<string> stoppedDependents,
        out string error,
        CancellationToken cancellationToken)
    {
        foreach (var dependent in ChildSessionServiceNativeMethods.GetRunningDependents(TermServiceName))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (ChildSessionServiceNativeMethods.TryStop(dependent, out _))
            {
                stoppedDependents.Add(dependent);
            }
        }

        return ChildSessionServiceNativeMethods.TryStop(TermServiceName, out error);
    }

    /// <summary>
    /// Pull back the dependent services that were stopped just to stop the service.
    ///
    /// The order is reversed: the service that is stopped last is usually the outer service. Only log if startup fails——
    /// These are all services that are started on demand. The system will start them when they are really needed. There is no need to judge the repair failure because of this.
    /// </summary>
    private static void RestoreDependents(IReadOnlyList<string> dependents)
    {
        for (var index = dependents.Count - 1; index >= 0; index--)
        {
            if (!ChildSessionServiceNativeMethods.TryStart(dependents[index], out var error))
            {
                Logger.LogWarning("Restoring dependent services {Service} failed: {Error}", dependents[index], error);
            }
        }
    }

    /// <summary>
    /// Whether there is a running clone session. Refuse to restart the Remote Desktop service if present.
    /// </summary>
    private static bool HasActiveChildSession() => ChildSessionNativeMethods.TryGetChildSessionId() is not null;

    /// <summary>
    /// Add missing service dependencies (RPCSS; StateRepository on Win11), and retain other dependencies that already exist on the machine.
    /// </summary>
    private static bool TryAppendServiceDependencies(out string error)
    {
        error = string.Empty;

        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = baseKey.OpenSubKey(ChildSessionEnvironmentCheck.TermServiceKeyPath, writable: true);
            if (key is null)
            {
                error = $"Unable to open registry key HKLM\\{ChildSessionEnvironmentCheck.TermServiceKeyPath} (insufficient permissions or path does not exist).";
                return false;
            }

            var current = key.GetValue("DependOnService") as string[] ?? [];
            var wanted = new List<string>(current);

            void Ensure(string name)
            {
                foreach (var existing in wanted)
                {
                    if (string.Equals(existing, name, StringComparison.OrdinalIgnoreCase))
                    {
                        return;
                    }
                }

                wanted.Add(name);
            }

            Ensure("RPCSS");

            // Keep the same criteria as MergeServiceDependencies and check side, and don’t create dependencies out of thin air on Win10.
            if (OsVersionHelper.IsWindows11_OrGreater)
            {
                Ensure("StateRepository");
            }

            if (wanted.Count == current.Length)
            {
                return true;
            }

            key.SetValue("DependOnService", wanted.ToArray(), RegistryValueKind.MultiString);
            return true;
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException
                                              or SecurityException
                                              or IOException)
        {
            error = $"Failed to write to registry: {exception.Message}";
            return false;
        }
    }

    /// <summary>
    /// Write DWORD value. The reason returned to the user in case of failure.
    /// </summary>
    private static bool TryWriteDword(string path, string name, int value, out string error)
    {
        error = string.Empty;

        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = baseKey.OpenSubKey(path, writable: true);
            if (key is null)
            {
                error = $"Unable to open registry key HKLM\\{path} (insufficient permissions or path does not exist).";
                return false;
            }

            key.SetValue(name, value, RegistryValueKind.DWord);
            return true;
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException
                                              or SecurityException
                                              or IOException)
        {
            error = $"Failed to write to registry: {exception.Message}";
            return false;
        }
    }

    /// <summary>
    /// Writes a string value (specifiable type, for REG_EXPAND_SZ).
    /// </summary>
    private static bool TryWriteString(
        string path,
        string name,
        string value,
        RegistryValueKind kind,
        out string error)
    {
        error = string.Empty;

        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);

            // Use CreateSubKey instead of OpenSubKey: When the Parameters subkey is deleted by the whole key,
            // OpenSubKey will only return null, and the repair will fail with "path does not exist" - which is exactly when writing back is most needed.
            using var key = baseKey.CreateSubKey(path, writable: true);
            if (key is null)
            {
                error = $"Unable to open registry key HKLM\\{path} (insufficient permissions or path does not exist).";
                return false;
            }

            key.SetValue(name, value, kind);
            return true;
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException
                                              or SecurityException
                                              or IOException)
        {
            error = $"Failed to write to registry: {exception.Message}";
            return false;
        }
    }

    /// <summary>
    /// Back up the value and type of the current ServiceDll and return the backup file path.
    /// </summary>
    private static string? WriteServiceDllBackup(ChildSessionEnvironmentCheck.ServiceDllEntry entry)
    {
        try
        {
            var path = Path.Combine(GetDataDirectory(), "child-session-service-dll-backup.txt");
            File.WriteAllText(
                path,
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}{Environment.NewLine}"
                + (entry.Exists
                    ? $"Value={entry.Value}{Environment.NewLine}Kind={entry.Kind}"
                    : "<值不存在>"),
                Encoding.UTF8);
            return path;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Logger.LogWarning(exception, "Failed to backup ServiceDll state.");
            return null;
        }
    }

    /// <summary>
    /// Export the exception field of the service key as text to facilitate manual rollback.
    /// </summary>
    private static string? WriteServiceKeyBackup(
        IReadOnlyList<ChildSessionEnvironmentCheck.ServiceKeyDeviation> deviations)
    {
        try
        {
            var path = Path.Combine(GetDataDirectory(), "child-session-termservice-key-backup.txt");
            var builder = new StringBuilder();
            builder.AppendLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            foreach (var deviation in deviations)
            {
                builder.AppendLine($"{deviation.Field}: {deviation.Current}  ->  {deviation.Expect}");
            }

            File.WriteAllText(path, builder.ToString(), Encoding.UTF8);
            return path;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Logger.LogWarning(exception, "Failed to back up TermService service key.");
            return null;
        }
    }

    /// <summary>
    /// Data directory: It is at the same level as BetterGI's User directory, making it easy to back up along with the configuration.
    /// </summary>
    private static string GetDataDirectory()
    {
        var directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "BetterGenshinImpact",
            "ChildSessionBackup");
        Directory.CreateDirectory(directory);
        return directory;
    }

    /// <summary>
    /// Create a backup directory for this cleanup.
    /// </summary>
    private static string CreateToolBackupDirectory()
    {
        var directory = Path.Combine(
            GetDataDirectory(),
            "rdp-tool-backup",
            DateTime.Now.ToString("yyyyMMdd-HHmmss"));

        try
        {
            Directory.CreateDirectory(directory);
            return directory;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Logger.LogWarning(exception, "Failed to create clean backup directory, using temporary directory instead.");
            return Path.GetTempPath();
        }
    }

    /// <summary>
    /// Export a copy of the task XML and delete the task.
    /// </summary>
    private static bool RemoveScheduledTask(string taskPath, string backupDirectory)
    {
        if (string.IsNullOrWhiteSpace(taskPath))
        {
            return false;
        }

        var schtasks = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            "schtasks.exe");

        if (!File.Exists(schtasks))
        {
            return false;
        }

        try
        {
            var query = RunProcess(schtasks, $"/Query /TN \"{taskPath}\" /XML");
            if (query.Output is not null)
            {
                // The backup must be able to directly feed back `schtasks /Create /XML`, so the encoding must be the same as the one in the file.
                // The statement is consistent: the XML header output by schtasks is written in UTF-16, but the bytes are in the local code page.
                // If you save it in UTF-8, it will not be correct (the Chinese task name and description will be garbled).
                // File names also need to be truncated: tasks can be hidden in very deep subtrees, and the spelled out path will be too long.
                var fileName = MakeSafeFileName(taskPath.Trim('\\')) + ".xml";
                File.WriteAllText(Path.Combine(backupDirectory, fileName), query.Output, Encoding.Unicode);
            }

            // You must check the exit code when deleting: if you don't check it, it will report "Cleaned" if the deletion fails. The problem still exists after the panel is refreshed.
            var delete = RunProcess(schtasks, $"/Delete /TN \"{taskPath}\" /F");
            return delete.ExitCode == 0;
        }
        catch (Exception exception) when (exception is InvalidOperationException
                                              or System.ComponentModel.Win32Exception
                                              or IOException
                                              or UnauthorizedAccessException)
        {
            Logger.LogWarning(exception, "Failed to delete scheduled task {Task}.", taskPath);
            return false;
        }
    }

    /// <summary>
    /// Back up and delete a self-starting item.
    /// </summary>
    private static bool RemoveRunValue(
        ChildSessionEnvironmentCheck.ToolPersistenceHit hit,
        string backupDirectory)
    {
        try
        {
            var root = hit.RegistryRoot switch
            {
                "HKCU" => Registry.CurrentUser,
                "HKU" => Registry.Users,
                _ => Registry.LocalMachine
            };

            using var key = root.OpenSubKey(hit.RegistryPath, writable: true);
            if (key is null)
            {
                return false;
            }

            var data = key.GetValue(hit.ValueName) as string ?? string.Empty;

            // Keep a copy of the original text so that if you delete it by mistake, you can add it back manually.
            var fileName = MakeSafeFileName(hit.Target) + ".txt";
            File.WriteAllText(
                Path.Combine(backupDirectory, fileName),
                hit.Target + Environment.NewLine + data + Environment.NewLine,
                Encoding.UTF8);

            key.DeleteValue(hit.ValueName, throwOnMissingValue: false);
            return true;
        }
        catch (Exception exception) when (exception is SecurityException
                                              or UnauthorizedAccessException
                                              or IOException)
        {
            Logger.LogWarning(exception, "Failed to delete auto-start item {Target}.", hit.Target);
            return false;
        }
    }

    /// <summary>
    /// Convert display text with illegal characters into safe file names.
    ///
    /// The length must be limited: the display text of the auto-start item is "Registry Location → Value Name", and the value name can be very long.
    /// Once the spelled file name exceeds the file system limit, the backup cannot be written - and "the backup will not be deleted if it fails"
    /// It means this can never be repaired.
    ///
    /// The hash must be calculated according to the **original text** and spelled out unconditionally: illegal characters are first replaced with <c>_</c>,
    /// When hashing only the replaced text, <c>rdpwrap:a</c> and <c>rdpwrap?a</c> will get the same name,
    /// The second backup directly overwrites the first, and both items will be deleted - equivalent to losing a backup.
    /// The complete content is still written in the main text of the document, and the name is only used for distinction and comparison.
    /// </summary>
    private static string MakeSafeFileName(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            builder.Append(Array.IndexOf(Path.GetInvalidFileNameChars(), ch) >= 0 ? '_' : ch);
        }

        var suffix = "_" + StableSuffix(text);
        var limit = MaxBackupNameLength - suffix.Length;
        var safe = builder.ToString();

        return string.Concat(safe.AsSpan(0, Math.Min(safe.Length, limit)), suffix);
    }

    /// <summary>The maximum length of the text part in the backup file name, leaving room for the directory path. </summary>
    private const int MaxBackupNameLength = 80;

    /// <summary>
    /// Deterministic short hashing (FNV-1a). Using string.GetHashCode will not work: each process is different.
    /// After restarting, there will be an additional file with the same name in the backup directory.
    /// </summary>
    private static string StableSuffix(string text)
    {
        unchecked
        {
            var hash = 2166136261u;
            foreach (var ch in text)
            {
                hash = (hash ^ ch) * 16777619u;
            }

            return hash.ToString("x8");
        }
    }

    /// <summary>
    /// Run an external command and return (standard output, exit code). If it fails to run or times out, exit code -1 will be returned.
    /// </summary>
    private static (string? Output, int ExitCode) RunProcess(string fileName, string arguments)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true
            });

            if (process is null)
            {
                return (null, -1);
            }

            var output = process.StandardOutput.ReadToEnd();
            if (!process.WaitForExit(30_000))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (Exception exception) when (exception is InvalidOperationException
                                                      or System.ComponentModel.Win32Exception)
                {
                    // The process just exited.
                }

                return (output, -1);
            }

            return (output, process.ExitCode);
        }
        catch (Exception exception) when (exception is InvalidOperationException
                                              or System.ComponentModel.Win32Exception
                                              or IOException)
        {
            Logger.LogWarning(exception, "Run {File} failed.", Path.GetFileName(fileName));
            return (null, -1);
        }
    }
}
