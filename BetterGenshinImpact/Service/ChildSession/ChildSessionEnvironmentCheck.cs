using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Helpers;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;

namespace BetterGenshinImpact.Service.ChildSession;

/// <summary>
/// The severity of a check conclusion.
/// </summary>
public enum ChildSessionIssueSeverity
{
    /// <summary> will block or significantly affect the establishment of sessions by desktop clones. </summary>
    Warning,

    /// <summary>Does not block startup, but will affect subsequent use or render the repair ineffective. </summary>
    Notice,

    /// <summary>Not triggered. Only available in All Checks view. </summary>
    Normal
}

/// <summary>
/// The Windows environment check of the desktop clone is performed by the user after actively opening the diagnostic panel.
///
/// The desktop clone completely relies on Windows' own RDP / Child Session capabilities (WTSEnableChildSessions +
/// RDP ActiveX's ConnectToChildSession), BetterGI just evokes this functionality.
/// When the system lacks preconditions, RDP ActiveX will only report "an internal error occurred" and an unlocatable disconnect reason.
/// Neither the user nor the logs can determine the true cause, so readable environmental conclusions are collected when the user requests diagnostics.
///
/// In addition to "whether the session can be established", it also covers the traces left by RDP cracking tools (RDP Wrapper / SuperRDP, etc.):
/// They will replace the ServiceDll of TermService with their own DLL. If the uninstallation is not clean, the desktop clone will continue to fail;
/// Moreover, if you only repair the DLL and do not understand the boot tasks, the system will be broken again after the user restarts.
/// </summary>
internal static class ChildSessionEnvironmentCheck
{
    /// <summary>
    /// The path to the configuration related to Windows Hello passwordless login is only used to display the original value.
    /// The value of DevicePasswordLessBuildVersion is not found in Microsoft’s official documentation and cannot be determined just by being 2
    /// It is assumed that the password credentials are not available; existing Windows 22H2 environments will still be able to use the clone normally when the value is 2.
    /// </summary>
    internal const string PasswordLessRegistryPath =
        @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\PasswordLess\Device";

    /// <summary>
    /// The path to the remote desktop host's native settings.
    /// </summary>
    internal const string TerminalServerRegistryPath =
        @"SYSTEM\CurrentControlSet\Control\Terminal Server";

    /// <summary>
    /// Group Policy path for Remote Desktop switch. This key overrides native settings when present.
    /// </summary>
    internal const string TerminalServerPolicyRegistryPath =
        @"SOFTWARE\Policies\Microsoft\Windows NT\Terminal Services";

    /// <summary>
    /// The TermService service key itself (not the Parameters subkey).
    /// </summary>
    internal const string TermServiceKeyPath = @"SYSTEM\CurrentControlSet\Services\TermService";

    /// <summary>
    /// The Parameters subkey of TermService, ServiceDll is written here.
    /// </summary>
    internal const string TermServiceParametersRegistryPath =
        @"SYSTEM\CurrentControlSet\Services\TermService\Parameters";

    /// <summary>
    /// Characteristic keywords of the cracking tool (task name, task content, self-start command line).
    ///
    /// Just recognizing the name "RDP Wrapper Autoupdate" is not enough: renamed versions, SuperRDP, and EndpWrap all exist.
    ///
    /// autoupdate.bat looks generic, but is actually the special script name of RDP Wrapper Autoupdate - it is registered
    /// The task is <c>cmd.exe /C "...\autoupdate.bat" -log</c>, and the renamed task name no longer contains
    /// rdp, only the file name in the content can be recognized. Retrieving this filename will only hit RDP crack related projects.
    /// I have never seen other software use it to create automatic update tasks. Even if there is a misjudgment, the price will only be that other people's update tasks will be deleted.
    /// The program itself will still actively update when it is opened, which does not affect use.
    /// </summary>
    private static readonly string[] ToolKeywords =
    [
        "rdpwrap",
        "rdp wrapper",
        "rdp-wrapper",
        "rdp_wrapper",
        "rdpwrapper",
        "superrdp",
        "termwrap",
        "umwrap",
        "endpwrap",
        "rdpwinst",
        "rdpwupdater",
        "rdp_cnc",
        "rdp-cnc",
        "autoupdate.bat",
        "rdpwrap.ini"
    ];

    /// <summary>
    /// Tools that directly modify termsrv.dll will leave a backup file.
    /// </summary>
    private static readonly string[] TermsrvBackupNames =
    [
        ".termsrv.dll",
        "termsrv.dll.bak",
        "termsrv.dll.orig",
        "termsrv.dll.rdpwrap",
        "termsrv.dll.uninstall_bak",
        "termsrv.dll.old"
    ];

    /// <summary>Diagnosis-related logs use this category to facilitate filtering out the logs. </summary>
    private static readonly ILogger Logger = ChildSessionDiagnosticsLog.Instance;

    /// <summary>The status of the ServiceDll value itself. </summary>
    /// Whether the <param name="Exists"> value exists. </param>
    /// <param name="Kind">Value type. </param>
    /// <param name="Value">Original string value (only available for REG_SZ / REG_EXPAND_SZ). </param>
    /// <param name="Unreadable">The read itself failed (Permissions/I/O), unable to determine whether the value exists. </param>
    internal readonly record struct ServiceDllEntry(
        bool Exists,
        RegistryValueKind Kind,
        string? Value,
        bool Unreadable = false);

    /// <summary>TermService The fields in the service key are inconsistent with the system default. </summary>
    internal sealed record ServiceKeyDeviation(string Field, string Current, string Expect);

    /// <summary>A persistence item for an RDP cracking tool. </summary>
    /// <param name="Kind"> "task" or "run". </param>
    /// <param name="Target">Display: full path of the task, or "registry location → value name". </param>
    /// The reason for the <param name="Reason"> hit is shown to the user. </param>
    /// <param name="TaskPath">The full path of the scheduled task (Kind=task). </param>
    /// <param name="RegistryRoot">Registry root: HKCU/HKU/HKLM (Kind=run). </param>
    /// <param name="RegistryPath">Registry subkey path (Kind=run; HKU includes SID). </param>
    /// <param name="ValueName">Value name (Kind=run). </param>
    internal sealed record ToolPersistenceHit(
        string Kind,
        string Target,
        string Reason,
        string TaskPath = "",
        string RegistryRoot = "",
        string RegistryPath = "",
        string ValueName = "");

    /// <summary>Integrity status of termsrv.dll. </summary>
    /// <param name="Exists">Does the file exist? </param>
    /// <param name="Intact">Is it consistent with the system component library? Only meaningful if <paramref name="Verified"/> is true. </param>
    /// <param name="Verified"> Whether the verification was successfully completed. </param>
    /// <param name="Backups">Suspected backup file name in the same directory. </param>
    internal sealed record TermsrvFileState(
        bool Exists,
        bool Intact,
        bool Verified,
        IReadOnlyList<string> Backups);

    /// <summary>An environmental inspection conclusion. </summary>
    /// <param name="Id">A stable identifier upon which repair actions are distributed. </param>
    /// <param name="Title">Title. </param>
    /// <param name="Summary">A one-sentence conclusion is displayed directly in the list. </param>
    /// <param name="Detail">Full instructions and manual steps after expansion. </param>
    /// <param name="Severity">Severity. </param>
    /// <param name="CanAutoFix">Whether one-click repair is provided. </param>
    internal sealed record Issue(
        string Id,
        string Title,
        string Summary,
        string Detail,
        ChildSessionIssueSeverity Severity,
        bool CanAutoFix);

    /// <summary>
    /// Collect conclusions that the current system needs to process (only Warning/Notice).
    /// If the read fails (the key or value does not exist, or there is no permission), this item will be skipped and no exception will be thrown.
    /// </summary>
    internal static IReadOnlyList<Issue> Collect()
    {
        var issues = new List<Issue>();
        CollectChildSessionApiIssue(issues);
        CollectTermServiceIssue(issues);
        CollectRdpHostIssue(issues);
        CollectRdpWrapperIssue(issues);
        CollectServiceDllTypeIssue(issues);
        CollectServiceKeyIssue(issues);
        CollectToolPersistenceIssue(issues);
        CollectTermsrvIssue(issues);
        return issues;
    }

    /// <summary>
    /// Collect all check items: those that have been triggered are returned as they are, and those that have not been triggered are filled with <see cref="ChildSessionIssueSeverity.Normal"/>.
    /// Attached is the actual value just read to facilitate the distinction between "no problem here" and "no check here".
    /// </summary>
    internal static IReadOnlyList<Issue> CollectAll()
    {
        var triggered = Collect().ToDictionary(issue => issue.Id, StringComparer.Ordinal);
        var all = new List<Issue>();

        foreach (var spec in BuildSpecs())
        {
            if (triggered.TryGetValue(spec.Id, out var found))
            {
                all.Add(found);
                continue;
            }

            all.Add(new Issue(
                spec.Id,
                spec.Title,
                $"Not triggered · {spec.NormalSummary()}",
                spec.NormalDetail(),
                ChildSessionIssueSeverity.Normal,
                CanAutoFix: false));
        }

        return all;
    }

    /// <summary>
    /// Format the conclusion into text that can be displayed directly to the user.
    /// </summary>
    internal static string BuildSummary(IReadOnlyList<Issue> issues)
    {
        if (issues.Count == 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        foreach (var issue in issues)
        {
            if (builder.Length > 0)
            {
                builder.AppendLine().AppendLine();
            }

            builder.Append('【').Append(issue.Title).Append('】').AppendLine();
            builder.Append(issue.Summary);
        }

        return builder.ToString();
    }

    /// <summary>
    /// Checklist: title, default severity, and current value displayed if not triggered.
    /// Repair actions are distributed by Id, so the Id should not be changed once published.
    /// </summary>
    private static IReadOnlyList<IssueSpec> BuildSpecs()
    {
        return
        [
            new IssueSpec(
                "child-session-api-missing",
                "System version is too low",
                () => "The system provides the Child Session interface",
                () => "Check: Whether wtsapi32 exports WTSEnableChildSessions (available since Windows 10 1803)."),
            new IssueSpec(
                "termservice-disabled",
                "Remote Desktop Services has been disabled",
                () => $"Startup type: {QueryTermService().StartType}",
                () => "Check item: Whether the startup type of TermService is 'Disabled'."),
            new IssueSpec(
                "termservice-stopped",
                "Remote Desktop Services is not running",
                () => $"Running status: {QueryTermService().State}",
                () => "Check item: Whether TermService is running."),
            new IssueSpec(
                "rdp-disabled",
                "Remote desktop host is down",
                () => $"fDenyTSConnections：{DescribeRdpDenyValue()}",
                () => "Check item: Whether the registry fDenyTSConnections is 1 (turn off remote desktop)."),
            new IssueSpec(
                "hello-only",
                "Windows Hello login configuration",
                () => $"DevicePasswordLessBuildVersion: {DescribePasswordLessValue()} (for reference only)",
                () => "Only the original value of DevicePasswordLessBuildVersion is displayed and cannot be used to determine whether the desktop clone is available."
                      + "Environments with a value of 2 may also connect normally without modifying the settings."
                      + "If you actually encounter password login failure, you can go to 'Settings → Account → Login Options' to verify the Windows Hello login settings."),
            new IssueSpec(
                "rdp-wrapper",
                "Remote Desktop Services was taken over by a third-party patch",
                () => $"ServiceDll：{Path.GetFileName(ReadServiceDll() ?? string.Empty)}",
                () => $"Check item: Whether ServiceDll points to native termsrv.dll (currently:{ReadServiceDll() ?? "Read failed"}）。"),
            new IssueSpec(
                "termservice-dll-type",
                "The value of ServiceDll is corrupted",
                () => $"Value type: {DescribeServiceDllKind()}",
                () => "Check item: Whether ServiceDll exists and the type is REG_EXPAND_SZ."),
            new IssueSpec(
                "termservice-key-broken",
                "The service registry key is completely overwritten",
                () => $"Exception field: {DescribeServiceKeyDeviationCount()}",
                () => "检查项：ImagePath / ObjectName / 依赖服务是否与系统默认一致。"),
            new IssueSpec(
                "rdp-tool-persistence",
                "There is a startup item for cracking tools",
                () => DescribeToolPersistenceSummary(),
                () => "Check items: Whether there are RDP cracking tools in the scheduled tasks and Run startup items"
                      + "(Scheduled tasks require administrator rights to read)."),
            new IssueSpec(
                "termsrv-dll-tampered",
                "termsrv.dll is inconsistent with the system component library",
                () => DescribeTermsrvState(GetTermsrvState()),
                () => "检查项：termsrv.dll 与系统组件库是否一致（sfc /verifyfile）。")
        ];
    }

    /// <summary>Check item statement. </summary>
    /// <param name="Id">Stable logo. </param>
    /// <param name="Title">Title. </param>
    /// <param name="NormalSummary">The actual value of a sentence when it is not triggered. </param>
    /// <param name="NormalDetail">Explanation of the inspection content displayed when it is not triggered. </param>
    private sealed record IssueSpec(
        string Id,
        string Title,
        Func<string> NormalSummary,
        Func<string> NormalDetail);

    // ---------------- Various inspections ----------------

    /// <summary>
    /// Check if the Child Session API exists. This export was not available before Windows 10 1803.
    /// </summary>
    private static void CollectChildSessionApiIssue(List<Issue> issues)
    {
        try
        {
            _ = ChildSessionNativeMethods.IsChildSessionsEnabled();
        }
        catch (EntryPointNotFoundException)
        {
            issues.Add(new Issue(
                "child-session-api-missing",
                "System version is too low",
                "The current system does not support Child Session, and desktop clones cannot be used.",
                "Desktop clones rely on the Child Session interface provided by Windows 10 1803 onwards"
                + "(WTSEnableChildSessions for wtsapi32). Older systems do not have this export and cannot be enabled through any settings."
                + Environment.NewLine + Environment.NewLine
                + "Resolution: Upgrade to Windows 10 1803 or newer.",
                ChildSessionIssueSeverity.Warning,
                CanAutoFix: false));
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception
                                              or InvalidOperationException)
        {
            // Other failures will be reported in the subsequent connection process and will not be stopped here.
            Logger.LogWarning(exception, "Exception while checking Child Session API.");
        }
    }

    /// <summary>
    /// Check whether TermService is running and whether the startup type is disabled.
    /// </summary>
    private static void CollectTermServiceIssue(List<Issue> issues)
    {
        var (state, startType) = QueryTermService();

        if (startType == "Disabled")
        {
            issues.Add(new Issue(
                "termservice-disabled",
                "Remote Desktop Services has been disabled",
                "The startup type of TermService is 'disabled' and the clone cannot establish a session.",
                "After the Remote Desktop Service (TermService) is set to 'Disabled', the system will not start it."
                + "The RDP listener does not exist, and the desktop clone must fail to connect."
                + Environment.NewLine + Environment.NewLine
                + "Solution: Change the startup type back to 'Manual' and start the service. The diagnostic panel can be repaired directly.",
                ChildSessionIssueSeverity.Warning,
                CanAutoFix: true));
            return;
        }

        if (state == "Stopped")
        {
            issues.Add(new Issue(
                "termservice-stopped",
                "Remote Desktop Services is not running",
                "TermService is in stopped state and the clone cannot establish a session.",
                "Remote Desktop Service (TermService) is not currently running. It is usually started on demand,"
                + "But if the startup fails, the desktop clone cannot establish a session."
                + Environment.NewLine + Environment.NewLine
                + "Treatment: Start the service; if it stops immediately after starting, check the TermService error in the system log.",
                ChildSessionIssueSeverity.Warning,
                CanAutoFix: true));
        }
    }

    /// <summary>
    /// Check whether the remote desktop host is shut down. Values ​​in Group Policy override local settings, so Group Policy is read first.
    /// </summary>
    private static void CollectRdpHostIssue(List<Issue> issues)
    {
        var policyValue = ReadInt(
            RegistryHive.LocalMachine,
            TerminalServerPolicyRegistryPath,
            "fDenyTSConnections");
        var localValue = policyValue is null
            ? ReadInt(RegistryHive.LocalMachine, TerminalServerRegistryPath, "fDenyTSConnections")
            : null;
        var denyTsConnections = policyValue ?? localValue;
        if (denyTsConnections != 1)
        {
            return;
        }

        var byPolicy = policyValue is not null;
        var detail = byPolicy
            ? "Registry fDenyTSConnections = 1 and from Group Policy. The native RDP listener will not start and the desktop clone may not be able to establish a session."
              + Environment.NewLine + Environment.NewLine
              + "Processing: This value is issued by Group Policy and will be overwritten if you modify the local registry. Please check the gpedit.msc"
              + "'Computer Configuration - Administrative Templates - Windows Components - Remote Desktop Services - Remote Desktop Session Host - Connections'"
              + "Enable 'Allow users to connect remotely by using Remote Desktop Services' or contact your domain administrator."
            : "With registry fDenyTSConnections = 1, the native RDP listener will not start and the desktop clone may not be able to establish a session."
              + Environment.NewLine + Environment.NewLine
              + "Solution: The diagnostic panel can be directly repaired (change back to 0 and restart Remote Desktop Services).";

        issues.Add(new Issue(
            "rdp-disabled",
            "Remote desktop host is down",
            $"Registry fDenyTSConnections = 1({(byPolicy ? "group policy" : "Local settings")}）。",
            detail,
            ChildSessionIssueSeverity.Warning,

            // It is meaningless to change the local value when group policy is delivered, and there is no repair button.
            CanAutoFix: !byPolicy));
    }

    /// <summary>
    /// Check whether TermService is hijacked by third-party patches.
    /// </summary>
    private static void CollectRdpWrapperIssue(List<Issue> issues)
    {
        var serviceDll = ReadServiceDll();
        if (!IsServiceDllHijacked(serviceDll))
        {
            return;
        }

        issues.Add(new Issue(
            "rdp-wrapper",
            "Remote Desktop Services was taken over by a third-party patch",
            $"ServiceDll points to{Path.GetFileName(serviceDll ?? string.Empty)}, not the original version of the system.",
            $"The ServiceDll of TermService is currently {serviceDll}, which is not the system’s termsrv.dll."
            + "这通常是 RDP Wrapper / SuperRDP 之类的多用户补丁留下的：它们替换了服务加载的模块，"
            + "The desktop clone also relies on the same service, and the two will interfere with each other."
            + Environment.NewLine + Environment.NewLine
            + "Processing: The diagnostic panel can restore the native module and clean up related startup tasks."
            + "Note that the ability to concurrently access remote desktops (multiple sessions with the same account) will be disabled after restoration.",
            ChildSessionIssueSeverity.Warning,
            CanAutoFix: true));
    }

    /// <summary>
    /// ServiceDll itself is broken: the value is missing, or the type is not REG_EXPAND_SZ.
    /// </summary>
    private static void CollectServiceDllTypeIssue(List<Issue> issues)
    {
        var entry = GetServiceDllEntry();

        // Don't draw conclusions if you can't read it: You can neither say "value is missing", nor should you give a repair button that also cannot read the registry.
        if (entry.Unreadable)
        {
            return;
        }

        // If the path points to a third-party DLL, leave it to rdp-wrapper: it will also be REG_EXPAND_SZ after repair there.
        if (entry.Exists && IsServiceDllHijacked(entry.Value))
        {
            return;
        }

        // Empty values ​​are also bad: when the type pair and value are empty strings, the service still doesn't know which module to load.
        var emptyValue = entry.Exists && string.IsNullOrWhiteSpace(entry.Value);
        if (entry.Exists && !emptyValue && entry.Kind == RegistryValueKind.ExpandString)
        {
            return;
        }

        var detail = !entry.Exists
            ? "There is no ServiceDll value in the Parameters subkey of TermService, and the service does not know which module to load."
            : emptyValue
                ? "The value of ServiceDll is the empty string. Although the type is REG_EXPAND_SZ, the service gets an empty path when loading the module."
                  + "The performance is also 'unable to serve'."
                : $"The value of ServiceDll is {entry.Value} but the type is {entry.Kind}."
                  + "When written as REG_SZ, %SystemRoot% will not be expanded. When the service loads the module, it will get the literal path and fail."
                  + "The only manifestation is that 'the service cannot be started', and the DLL name looks completely normal.";

        issues.Add(new Issue(
            "termservice-dll-type",
            "The value of ServiceDll is corrupted",
            !entry.Exists
                ? "ServiceDll value is missing."
                : emptyValue
                    ? "The value of ServiceDll is the empty string."
                    : $"ServiceDll is of type {entry.Kind} and should be REG_EXPAND_SZ.",
            detail + Environment.NewLine + Environment.NewLine
                     + "Solution: The diagnostic panel can write back the native path and correct type, and then restart the service.",
            ChildSessionIssueSeverity.Warning,
            CanAutoFix: true));
    }

    /// <summary>
    /// TermService service key overwritten by whole key: wrong executable image, run-as or dependent service.
    /// </summary>
    private static void CollectServiceKeyIssue(List<Issue> issues)
    {
        var deviations = GetServiceKeyDeviations();
        if (deviations.Count == 0)
        {
            return;
        }

        var builder = new StringBuilder();
        foreach (var deviation in deviations)
        {
            if (builder.Length > 0)
            {
                builder.AppendLine();
            }

            builder.Append($"· {deviation.Field}: {deviation.Current} (should be {deviation.Expect})");
        }

        issues.Add(new Issue(
            "termservice-key-broken",
            "The service registry key is completely overwritten",
            $"{deviations.Count} fields are inconsistent with the system default.",
            "After the service key of TermService is completely overwritten, the service may not even be able to find the executable image."
            + "This type of override is common in scripts that use .reg files to perform bulk restores."
            + Environment.NewLine + Environment.NewLine + builder
            + Environment.NewLine + Environment.NewLine
            + "Processing: The diagnostic panel can restore the default value (dependencies are only added, existing dependencies on the machine will not be deleted).",
            ChildSessionIssueSeverity.Warning,
            CanAutoFix: true));
    }

    /// <summary>
    /// Discovered the persistent items (boot tasks/self-starting items) left by the RDP cracking tool.
    /// </summary>
    private static void CollectToolPersistenceIssue(List<Issue> issues)
    {
        var hits = GetToolPersistenceHits();
        if (hits.Count == 0)
        {
            return;
        }

        var builder = new StringBuilder();
        foreach (var hit in hits)
        {
            builder.Append("· ").Append(hit.Target).Append(" — ").AppendLine(hit.Reason);
        }

        issues.Add(new Issue(
            "rdp-tool-persistence",
            "There is a startup item for cracking tools",
            DescribeHitCount(hits.Count),
            "These tasks will write the patch back to the system on boot. Only restore ServiceDll without cleaning them,"
            + "The problem will reappear after the user restarts, and it will look like 'the fix didn't work.'"
            + Environment.NewLine + Environment.NewLine + builder
            + Environment.NewLine + "Workaround: The diagnostic panel can delete these items after exporting the backup.",
            ChildSessionIssueSeverity.Notice,
            CanAutoFix: true));
    }

    /// <summary>
    /// termsrv.dll has been directly patched, or the file simply does not exist.
    /// </summary>
    private static void CollectTermsrvIssue(List<Issue> issues)
    {
        var state = GetTermsrvState();

        // Don’t draw conclusions when it’s not verified (no rights raised, sfc can’t run): it’s better to miss a negative than to give a false positive.
        if (state.Exists && (!state.Verified || state.Intact))
        {
            return;
        }

        var backups = state.Backups.Count == 0
            ? "Backup file not found"
            : string.Join("、", state.Backups);

        issues.Add(new Issue(
            "termsrv-dll-tampered",
            "termsrv.dll is inconsistent with the system component library",
            state.Exists ? "The sfc check found that the file was directly modified." : "termsrv.dll does not exist.",
            "A few revisions do not take the path of 'replacing ServiceDll', but directly apply binary patches to termsrv.dll."
            + "In this case, it is useless to point ServiceDll to the native DLL, because the native DLL itself has been modified."
            + Environment.NewLine + Environment.NewLine
            + $"Suspected backup file: {backups}"
            + Environment.NewLine + Environment.NewLine
            + "Determination method: Use sfc to compare with the system component library copy of the file (termsrv.dll only has a directory signature,"
            + "Digital signature verification is not reliable here)."
            + Environment.NewLine
            + "Processing: Just click 'Repair' - it first uses the backup left by the tool to restore (review after restoration, without automatic rollback),"
            + "If it cannot be restored, it will continue to be processed by itself without your intervention."
            + "如果要手动修，以管理员身份运行 sfc /scannow（通常 5~15 分钟），"
            + "Retest after completion; if prompted to restart, test again after restarting.",
            ChildSessionIssueSeverity.Warning,
            CanAutoFix: true));
    }

    // ---------------- Registry and system status reading ----------------

    /// <summary>
    /// Read ServiceDll value (including type).
    /// </summary>
    internal static ServiceDllEntry GetServiceDllEntry()
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = baseKey.OpenSubKey(TermServiceParametersRegistryPath);
            if (key is null)
            {
                return new ServiceDllEntry(false, RegistryValueKind.Unknown, null);
            }

            foreach (var name in key.GetValueNames())
            {
                if (!string.Equals(name, "ServiceDll", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                return new ServiceDllEntry(
                    true,
                    key.GetValueKind(name),
                    key.GetValue(name) as string);
            }

            return new ServiceDllEntry(false, RegistryValueKind.Unknown, null);
        }
        catch (Exception exception) when (exception is SecurityException
                                              or UnauthorizedAccessException
                                              or IOException)
        {
            // Unable to read and "no such value" are two different things: the former cannot report "missing value",
            // Otherwise non-administrators opening the panel will see a fake issue and a doomed fix.
            return new ServiceDllEntry(
                false, RegistryValueKind.Unknown, null, Unreadable: true);
        }
    }

    /// <summary>
    /// Read the ServiceDll of TermService. Returns null if not read.
    /// </summary>
    internal static string? ReadServiceDll() => ReadString(
        RegistryHive.LocalMachine,
        TermServiceParametersRegistryPath,
        "ServiceDll");

    /// <summary>
    /// The full path to the native termsrv.dll.
    /// </summary>
    internal static string GetNativeServiceDllPath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.System),
        "termsrv.dll");

    /// <summary>
    /// Determine whether ServiceDll is hijacked by a third-party DLL.
    ///
    /// It cannot only match rdpwrap.dll: the actual patches also include superrdp.dll, RDPWrappers.dll, etc.
    /// Different tools and different versions use different names. The correct judgment is "it is abnormal if it is not equal to the native termsrv.dll".
    /// </summary>
    /// <param name="serviceDll">The ServiceDll value read. </param>
    internal static bool IsServiceDllHijacked(string? serviceDll)
    {
        if (string.IsNullOrWhiteSpace(serviceDll))
        {
            return false;
        }

        try
        {
            var expanded = Environment.ExpandEnvironmentVariables(serviceDll);
            return !string.Equals(
                Path.GetFullPath(expanded),
                Path.GetFullPath(GetNativeServiceDllPath()),
                StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is ArgumentException
                                              or NotSupportedException
                                              or PathTooLongException)
        {
            // If the path is abnormal, it will be treated as suspicious and will not be released silently.
            return true;
        }
    }

    /// <summary>
    /// List the fields in the TermService service key that do not match the system default.
    ///
    /// Only check three categories that will really prevent the service from starting: executable images, running identities, and dependent services.
    /// FailureActions will never move: the system exists by default with restart action.
    /// Some early restore scripts deleted it, causing the service to no longer heal itself after a crash.
    /// </summary>
    internal static IReadOnlyList<ServiceKeyDeviation> GetServiceKeyDeviations()
    {
        var deviations = new List<ServiceKeyDeviation>();

        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var serviceKey = baseKey.OpenSubKey(TermServiceKeyPath);
            if (serviceKey is null)
            {
                // The service key is completely missing. This is a more serious problem. Leave it to the conclusion "Service is not running".
                return deviations;
            }

            var imagePath = serviceKey.GetValue("ImagePath") as string;
            if (string.IsNullOrWhiteSpace(imagePath))
            {
                // Missing values ​​are also bad: the service has no executable image, and SCM cannot even start it.
                // And "Skip null values" will make the entire check display normally.
                deviations.Add(new ServiceKeyDeviation(
                    "ImagePath",
                    "(missing)",
                    @"%SystemRoot%\System32\svchost.exe -k NetworkService"));
            }
            else if (!LooksLikeSvchostNetworkService(imagePath))
            {
                deviations.Add(new ServiceKeyDeviation(
                    "ImagePath",
                    imagePath,
                    @"%SystemRoot%\System32\svchost.exe -k NetworkService"));
            }

            var objectName = serviceKey.GetValue("ObjectName") as string;
            if (string.IsNullOrWhiteSpace(objectName))
            {
                deviations.Add(new ServiceKeyDeviation(
                    "ObjectName",
                    "(missing)",
                    @"NT AUTHORITY\NetworkService"));
            }
            else if (!IsNetworkServiceAccount(objectName))
            {
                deviations.Add(new ServiceKeyDeviation(
                    "ObjectName",
                    objectName,
                    @"NT AUTHORITY\NetworkService"));
            }

            var dependencies = serviceKey.GetValue("DependOnService") as string[] ?? [];

            // The dependency set is divided according to system version: the entire series of TermService in Win10 only relies on RPCSS.
            // StateRepository was added only in Win11. You cannot use "StateRepository service key exists" as a version proxy——
            // That key has existed since Win10 1507, and will cause healthy Win10 to be judged as abnormal, and a repair will be written.
            // Dependencies that are not included in the system before leaving the factory (this category can only be added but not deleted, and once written in, it can never be returned).
            var expectsStateRepository = OsVersionHelper.IsWindows11_OrGreater;
            var expectedDependencies = expectsStateRepository ? "RPCSS,StateRepository" : "RPCSS";

            if (dependencies.Length == 0)
            {
                // It is not bad if the value is deleted entirely: SCM will not replace the dependency of the service, and the service will no longer heal itself if it crashes.
                // "Skip null values" will cause the entire check to display "Exception field: None" and not even a repair button.
                deviations.Add(new ServiceKeyDeviation(
                    "DependOnService",
                    "(missing)",
                    expectedDependencies));
            }
            else if (!Contains(dependencies, "RPCSS")
                     || (expectsStateRepository && !Contains(dependencies, "StateRepository")))
            {
                deviations.Add(new ServiceKeyDeviation(
                    "DependOnService",
                    string.Join(",", dependencies),
                    expectedDependencies));
            }
        }
        catch (Exception exception) when (exception is SecurityException
                                              or UnauthorizedAccessException
                                              or IOException)
        {
            Logger.LogWarning(exception, "Failed to read TermService service key.");
        }

        return deviations;
    }

    /// <summary>
    /// Query the running status and startup type of TermService. The query fails and returns ("Unknown", "Unknown").
    /// </summary>
    internal static (string State, string StartType) QueryTermService()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(TermServiceKeyPath);
            var start = key?.GetValue("Start") as int?;
            var startType = start switch
            {
                2 => "Automatic",
                3 => "Manual",
                4 => "Disabled",
                _ => "Unknown"
            };

            var state = ChildSessionServiceNativeMethods.TryQueryState("TermService", out var currentState)
                ? currentState switch
                {
                    1 => "Stopped",
                    2 => "StartPending",
                    3 => "StopPending",
                    4 => "Running",
                    _ => "Unknown"
                }
                : "Unknown";

            return (state, startType);
        }
        catch (Exception exception) when (exception is SecurityException
                                              or UnauthorizedAccessException
                                              or IOException)
        {
            return ("Unknown", "Unknown");
        }
    }

    // ---------------- Persistence item scanning ----------------

    private static readonly object ScanGate = new();
    private static DateTime _taskScanAt = DateTime.MinValue;
    private static IReadOnlyList<ToolPersistenceHit> _taskScanCache = [];

    /// <summary>Whether the current cache is the result of deep scan (including the task content of Microsoft subtree). </summary>
    private static bool _taskScanDeep;

    /// <summary>
    /// This scan checks whether any directories are denied access by the system.
    ///
    /// After directory-by-directory try/catch, a certain subdirectory cannot be read and is just skipped. The hit list looks like "checked, indeed not found"
    /// Exactly the same. Leave a mark so that the panel can tell that this trip did not scan everything.
    /// </summary>
    private static bool _taskScanIncomplete;

    /// <summary>
    /// Once it is confirmed that termsrv.dll has been tampered with, stick to the "deep scan" until it is completely cleared by the deep scan.
    ///
    /// There are two pitfalls in judging whether it is currently tampered with: the integrity cache has just expired during repair and will be downgraded to a light scan.
    /// Tasks in the system subtree are missed; the conditions are no longer true after the file is restored, and tasks that were not deleted during repair are no longer
    /// If the report cannot be reported, the user thinks it has been cleared.
    /// </summary>
    private static bool _persistenceDeepScanSticky;

    /// <summary>Cache task scan results for 30 seconds: The panel cannot read hundreds of XML every time it is refreshed. </summary>
    private static readonly TimeSpan TaskScanTtl = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Can the scheduled task directory be read?
    ///
    /// When non-administrator, <c>%SystemRoot%\System32\Tasks</c> directly denies access, and the scan will silently return empty.
    /// The panel becomes "Hit items: 0" - it looks like it has been checked. This item must be able to distinguish between "not checked" and "whether checked"
    /// To distinguish between them, only select one directory item to try reading, and the cost can be ignored.
    /// </summary>
    internal static bool IsTaskScanReadable()
    {
        try
        {
            var tasksRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.System),
                "Tasks");

            using var entries = Directory.EnumerateFileSystemEntries(tasksRoot).GetEnumerator();
            _ = entries.MoveNext();
            return true;
        }
        catch (Exception exception) when (exception is IOException
                                              or UnauthorizedAccessException
                                              or SecurityException)
        {
            return false;
        }
    }

    /// <summary>
    /// Did the system deny access to any directories during the last scheduled task scan?
    ///
    /// The tag is cached together with the scan results, so the hit item (<see cref="GetToolPersistenceHits"/>) needs to be fetched first.
    /// Read it again, otherwise you may still get the same status as the previous round.
    /// </summary>
    internal static bool IsTaskScanIncomplete()
    {
        lock (ScanGate)
        {
            return _taskScanIncomplete;
        }
    }

    /// <summary>
    /// Scan for persistence items left behind by RDP cracking tools.
    /// </summary>
    internal static IReadOnlyList<ToolPersistenceHit> GetToolPersistenceHits()
    {
        var hits = new List<ToolPersistenceHit>(GetCachedTaskHits(ShouldDeepScanPersistence()));
        hits.AddRange(GetRunKeyHits());
        ReleaseStickyDeepScanIfClean(hits);
        return hits;
    }

    /// <summary>
    /// Do you need to read the content together with the tasks in the Microsoft subtree?
    ///
    /// The criterion is that termsrv.dll is judged by sfc as "inconsistent with the component library": this type of tool is the only way to write back the patch.
    /// The method is the startup task. Only when the file has been modified is it worth reading more than a thousand system tasks for it (every time the panel is opened
    /// will run again). If it has not been modified, the deep scan will just wait in vain, and the cracking tool will not be hidden in the system subtree for no reason.
    ///
    /// Detection and repair share this judgment: before repair, the hit item will be taken again, naturally with the same depth.
    /// </summary>
    private static bool ShouldDeepScanPersistence()
    {
        var state = GetTermsrvState();
        if (state.Exists && state.Verified && !state.Intact)
        {
            // Confirmed to have been tampered with: Deep scan from now on until the deep scan confirms all clear.
            _persistenceDeepScanSticky = true;
        }

        return _persistenceDeepScanSticky;
    }

    /// <summary>
    /// Only when the file has been restored and no hits are found in a deep scan can it be returned to the light scan.
    ///
    /// As long as there are still hit items (such as the task that cannot be deleted during repair), continue deep scanning - otherwise the prompt will follow
    /// The file disappears after being restored, and the task will write the patch back the next time it is powered on.
    /// </summary>
    private static void ReleaseStickyDeepScanIfClean(IReadOnlyList<ToolPersistenceHit> hits)
    {
        if (!_persistenceDeepScanSticky || hits.Count > 0)
        {
            return;
        }

        var state = GetTermsrvState();
        if (state.Exists && state.Verified && state.Intact)
        {
            _persistenceDeepScanSticky = false;
        }
    }

    /// <summary>
    /// Clear the scan cache. Called after the repair action is completed to prevent the panel from still displaying the old conclusion.
    /// </summary>
    internal static void InvalidateScanCache()
    {
        lock (ScanGate)
        {
            _taskScanAt = DateTime.MinValue;
            _taskScanDeep = false;
            _taskScanIncomplete = false;
        }

        InvalidateTermsrvCache();
    }

    /// <summary>
    /// Get scheduled task hits (with 30 seconds cache).
    /// </summary>
    private static IReadOnlyList<ToolPersistenceHit> GetCachedTaskHits(bool deep)
    {
        lock (ScanGate)
        {
            // The cache of light scan cannot be used to answer deep scan: that is the scenario of "the file has been modified but the task is hidden in the system subtree".
            if (DateTime.UtcNow - _taskScanAt < TaskScanTtl && (!deep || _taskScanDeep))
            {
                return _taskScanCache;
            }

            _taskScanCache = ScanScheduledTasks(deep, out var incomplete);
            _taskScanIncomplete = incomplete;
            _taskScanAt = DateTime.UtcNow;
            _taskScanDeep = deep;
            return _taskScanCache;
        }
    }

    /// <summary>
    /// Scan scheduled tasks.
    ///
    /// The task definition is the XML file under <c>%SystemRoot%\System32\Tasks</c>. Reading the file directly is faster than parsing it.
    /// The localized output of schtasks is reliable. Two hit rules:
    /// 1. The task name contains keywords;
    /// 2. The task XML content contains keywords (covering the situation of "renamed but still pointing to autoupdate.bat").
    ///
    /// The content is read-only by default for files outside the Microsoft subtree: The system comes with more than a thousand tasks, and reading the entire set will be significantly slower.
    /// But when <paramref name="includeMicrosoftSubtree"/> is true, it will be read together - only termsrv.dll
    /// Do this only when tampering is confirmed. Only then is it worth paying the price for the "restoration task hidden in the system subtree".
    /// </summary>
    private static IReadOnlyList<ToolPersistenceHit> ScanScheduledTasks(
        bool includeMicrosoftSubtree,
        out bool incomplete)
    {
        var hits = new List<ToolPersistenceHit>();
        incomplete = false;

        var tasksRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            "Tasks");

        if (!Directory.Exists(tasksRoot))
        {
            return hits;
        }

        // Traverse directory by directory without EnumerateFiles(AllDirectories): the latter is in the first unprivileged
        // The whole subdirectory is thrown out, all subsequent tasks are missed, and only the sentence "Scan failed" is seen outside.
        var pending = new Stack<string>();
        pending.Push(tasksRoot);

        while (pending.Count > 0)
        {
            var directory = pending.Pop();

            string[] files;
            string[] subdirectories;
            try
            {
                files = Directory.GetFiles(directory);
                subdirectories = Directory.GetDirectories(directory);
            }
            catch (Exception exception) when (exception is IOException
                                                  or UnauthorizedAccessException
                                                  or SecurityException)
            {
                // Skip this directory, but make a note of "not scanned all": otherwise the result will be the same as "scanned, indeed nothing".
                incomplete = true;
                Logger.LogDebug(exception, "Skipping unreadable task directory {Directory}.", directory);
                continue;
            }

            foreach (var subdirectory in subdirectories)
            {
                pending.Push(subdirectory);
            }

            foreach (var file in files)
            {
                var relative = Path.GetRelativePath(tasksRoot, file);
                var taskName = Path.GetFileName(file);
                var taskPath = @"\" + relative.Replace('/', '\\');

                if (ContainsKeyword(taskName))
                {
                    hits.Add(new ToolPersistenceHit(
                        "task",
                        taskPath,
                        "The task name contains cracking tool characteristics",
                        TaskPath: taskPath));
                    continue;
                }

                if (!includeMicrosoftSubtree
                    && relative.StartsWith(
                        "Microsoft" + Path.DirectorySeparatorChar,
                        StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var content = TryReadTextFile(file);
                if (content is null || !ContainsKeyword(content))
                {
                    continue;
                }

                hits.Add(new ToolPersistenceHit(
                    "task",
                    taskPath,
                    "The task content points to the cracking tool",
                    TaskPath: taskPath));
            }
        }

        return hits;
    }

    /// <summary>
    /// Scan auto-start items (Run / RunOnce / Policy Run, including HKCU of other loaded users).
    /// </summary>
    private static IReadOnlyList<ToolPersistenceHit> GetRunKeyHits()
    {
        var hits = new List<ToolPersistenceHit>();

        var locations = new List<(RegistryKey Root, string Path, string Label)>
        {
            (Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "HKLM"),
            (Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce", "HKLM"),
            (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", "HKLM"),
            (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\RunOnce", "HKLM"),
            (Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "HKCU"),
            (Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce", "HKCU"),
            (Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer\Run", "HKLM"),
            (Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer\Run", "HKCU")
        };

        // Other users: When the value is written in HKU\<SID>\...\Run, the current user's HKCU cannot see it.
        try
        {
            foreach (var sid in Registry.Users.GetSubKeyNames())
            {
                if (!sid.StartsWith("S-1-5-21-", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                foreach (var suffix in new[] { @"\Run", @"\RunOnce" })
                {
                    locations.Add((
                        Registry.Users,
                        sid + @"\SOFTWARE\Microsoft\Windows\CurrentVersion" + suffix,
                        "HKU\\" + sid));
                }
            }
        }
        catch (Exception exception) when (exception is SecurityException
                                              or UnauthorizedAccessException
                                              or IOException)
        {
            // Enumeration of HKU requires permission. If you cannot get it, skip it and it will not affect the main process.
            Logger.LogDebug(exception, "Failed to enumerate other users' auto-start items.");
        }

        foreach (var (root, path, label) in locations)
        {
            try
            {
                using var key = root.OpenSubKey(path);
                if (key is null)
                {
                    continue;
                }

                foreach (var name in key.GetValueNames())
                {
                    if (key.GetValue(name) is not string data || string.IsNullOrWhiteSpace(data))
                    {
                        continue;
                    }

                    if (!ContainsKeyword(name) && !ContainsKeyword(data))
                    {
                        continue;
                    }

                    hits.Add(new ToolPersistenceHit(
                        "run",
                        $"{label}\\{path} → {name}",
                        data,
                        RegistryRoot: root == Registry.CurrentUser ? "HKCU"
                            : root == Registry.Users ? "HKU"
                            : "HKLM",
                        RegistryPath: path,
                        ValueName: name));
                }
            }
            catch (Exception exception) when (exception is SecurityException
                                                  or UnauthorizedAccessException
                                                  or IOException)
            {
                // Failure to read a single location does not affect other locations.
                Logger.LogDebug(exception, $"Failed to read the auto-start item {label}\\{path}.");
            }
        }

        return hits;
    }

    // ---------------- termsrv.dll Integrity ----------------

    private static readonly object TermsrvGate = new();

    /// <summary>
    /// sfc only runs one process at a time (verification/verifyfile and repair/scanfile are shared).
    ///
    /// The synchronization review after the repair is completed can easily collide with the background verification: two processes read the same file, which is just a waste of time.
    /// CPU and disk, and the slower one will drag the "Detecting" on the interface.
    /// The repair side also has to pass this gate: if two sfcs modify the same file at the same time, CBS will fight with each other.
    /// </summary>
    internal static readonly SemaphoreSlim SfcGate = new(1, 1);

    private static TermsrvFileState _termsrvState = new(false, false, false, []);
    private static DateTime _termsrvStateAt = DateTime.MinValue;
    private static bool _termsrvVerifyRunning;

    /// <summary>
    /// Verify generation number. The repair will simultaneously recheck and invalidate the old results.
    /// If the generation number has changed when the background task is completed, throw away your result——
    /// Otherwise, the verification that "starts before the repair and ends after the repair" will overwrite the old conclusion.
    /// The panel will report a problem that has been fixed for five consecutive minutes.
    /// </summary>
    private static int _termsrvTaskId;

    /// <summary>Cache verified results for 5 minutes; retry in 30 seconds for unverified results. </summary>
    private static readonly TimeSpan TermsrvVerifiedTtl = TimeSpan.FromMinutes(5);

    private static readonly TimeSpan TermsrvUnverifiedTtl = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Whether verifying termsrv.dll. The interface relies on it to determine when "detecting" ends.
    /// </summary>
    internal static bool IsTermsrvVerifying
    {
        get
        {
            lock (TermsrvGate)
            {
                return _termsrvVerifyRunning;
            }
        }
    }

    /// <summary>
    /// Get the status of termsrv.dll. The first call will return "not verified" and start verification in the background.
    /// The results will be available the next time the panel is refreshed.
    /// </summary>
    internal static TermsrvFileState GetTermsrvState()
    {
        var system32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var termsrvPath = Path.Combine(system32, "termsrv.dll");

        lock (TermsrvGate)
        {
            var ttl = _termsrvState.Verified ? TermsrvVerifiedTtl : TermsrvUnverifiedTtl;
            var stale = DateTime.UtcNow - _termsrvStateAt >= ttl;

            if (stale && !_termsrvVerifyRunning)
            {
                _termsrvVerifyRunning = true;
                var pendingBackups = CollectTermsrvBackups(system32);
                var taskId = ++_termsrvTaskId;

                _ = Task.Run(() =>
                {
                    TermsrvFileState result;
                    try
                    {
                        result = VerifyTermsrv(termsrvPath, pendingBackups);
                    }
                    catch (Exception exception) when (exception is IOException
                                                          or UnauthorizedAccessException
                                                          or SecurityException
                                                          or InvalidOperationException
                                                          or System.ComponentModel.Win32Exception)
                    {
                        Logger.LogWarning(exception, "Verification of termsrv.dll failed.");
                        result = new TermsrvFileState(File.Exists(termsrvPath), false, false, pendingBackups);
                    }

                    lock (TermsrvGate)
                    {
                        if (taskId != _termsrvTaskId)
                        {
                            // This round has been replaced by an updated check (repaired review): the results are invalidated,
                            // You also cannot touch the "Verifying" flag - that flag is the responsibility of the latest round.
                            Logger.LogDebug("Discard expired termsrv.dll verification results.");
                            return;
                        }

                        _termsrvState = result;
                        _termsrvStateAt = DateTime.UtcNow;
                        _termsrvVerifyRunning = false;
                    }
                });
            }

            if (_termsrvVerifyRunning)
            {
                // Under verification (first verification or re-verification after the old conclusion expires): The conclusion in hand is no longer
                // The facts of the current system cannot be handed over as new conclusions - otherwise the interface will first display an old question.
                // When the verification is completed and then removed, the user will see a false alarm.
                return new TermsrvFileState(File.Exists(termsrvPath), false, false, CollectTermsrvBackups(system32));
            }

            if (_termsrvState.Exists || _termsrvState.Verified)
            {
                return _termsrvState;
            }

            // Haven't run it yet: first give the cheap conclusion of "is the file present?"
            // You must actually check the file here, and you cannot write false - otherwise the panel will be opened for the first time.
            // "Verifying in the background" falsely reported as "termsrv.dll does not exist".
            return new TermsrvFileState(File.Exists(termsrvPath), false, false, CollectTermsrvBackups(system32));
        }
    }

    /// <summary>
    /// Recheck immediately (used after repair is completed) and wait for the result simultaneously.
    /// </summary>
    internal static TermsrvFileState VerifyTermsrvNow()
    {
        var system32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var termsrvPath = Path.Combine(system32, "termsrv.dll");
        var backups = CollectTermsrvBackups(system32);

        var result = VerifyTermsrv(termsrvPath, backups);

        lock (TermsrvGate)
        {
            // This time is the authoritative conclusion: invalidate all background checks started before this.
            _termsrvTaskId++;
            _termsrvState = result;
            _termsrvStateAt = DateTime.UtcNow;
            _termsrvVerifyRunning = false;
        }

        return result;
    }

    /// <summary>
    /// Clear the cache and let the next read re-verify.
    /// </summary>
    private static void InvalidateTermsrvCache()
    {
        lock (TermsrvGate)
        {
            _termsrvStateAt = DateTime.MinValue;

            // Canceling the running round: its conclusion may be before the repair, and it is not allowed to be written back after it is completed.
            // At the same time, put down the flag so that the next read can immediately initiate a new verification.
            _termsrvTaskId++;
            _termsrvVerifyRunning = false;
        }
    }

    /// <summary>
    /// Use sfc to verify termsrv.dll: This file only has a directory signature, and digital signature verification is unreliable.
    /// </summary>
    private static TermsrvFileState VerifyTermsrv(string termsrvPath, IReadOnlyList<string> backups)
    {
        if (!File.Exists(termsrvPath))
        {
            return new TermsrvFileState(false, false, false, backups);
        }

        if (!IsElevated())
        {
            // sfc will fail and return 1 if it is not a privilege escalation. If it is regarded as "modified", it will be falsely reported.
            return new TermsrvFileState(true, false, false, backups);
        }

        var exitCode = RunSfcVerifyFile(termsrvPath);
        return exitCode switch
        {
            0 => new TermsrvFileState(true, true, true, backups),
            1 => new TermsrvFileState(true, false, true, backups),
            _ => new TermsrvFileState(true, false, false, backups)
        };
    }

    /// <summary>
    /// List suspected backup files in the same directory.
    /// </summary>
    private static IReadOnlyList<string> CollectTermsrvBackups(string system32)
    {
        var backups = new List<string>();
        foreach (var name in TermsrvBackupNames)
        {
            if (File.Exists(Path.Combine(system32, name)))
            {
                backups.Add(name);
            }
        }

        return backups;
    }

    /// <summary>
    /// Running <c>sfc /verifyfile=</c> will return the exit code; if it cannot run, it will return -1.
    /// </summary>
    private static int RunSfcVerifyFile(string path)
    {
        // Queue up and wait for the previous one to finish, rather than starting two at the same time. If you can't wait (the previous one is stuck), just run:
        // The verification itself should not fail due to queuing. One more process is better than no conclusion.
        var acquired = false;
        try
        {
            acquired = SfcGate.Wait(TimeSpan.FromSeconds(20));
            if (!acquired)
            {
                Logger.LogDebug("Wait for the last sfc verification to time out and start this verification directly.");
            }

            return RunSfcVerifyFileCore(path);
        }
        finally
        {
            if (acquired)
            {
                SfcGate.Release();
            }
        }
    }

    private static int RunSfcVerifyFileCore(string path)
    {
        try
        {
            var sfc = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.System),
                "sfc.exe");

            if (!File.Exists(sfc))
            {
                return -1;
            }

            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = sfc,
                Arguments = "/verifyfile=" + path,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });

            if (process is null)
            {
                return -1;
            }

            // The output is UTF-16/localized text, not worth parsing; just look at the exit code as long as it runs to completion.
            _ = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();

            if (!process.WaitForExit(TimeSpan.FromMinutes(3)))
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

                return -1;
            }

            return process.ExitCode;
        }
        catch (Exception exception) when (exception is InvalidOperationException
                                              or System.ComponentModel.Win32Exception
                                              or IOException)
        {
            Logger.LogWarning(exception, "运行 sfc /verifyfile 失败。");
            return -1;
        }
    }

    /// <summary>
    /// Whether the current process is running as administrator.
    /// </summary>
    internal static bool IsElevated()
    {
        try
        {
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            var principal = new System.Security.Principal.WindowsPrincipal(identity);
            return principal.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        catch (Exception exception) when (exception is SecurityException
                                              or UnauthorizedAccessException
                                              or PlatformNotSupportedException)
        {
            return false;
        }
    }

    // ---------------- Common Tools ----------------

    /// <summary>
    /// Read the registry DWORD value. Returns null if the key or value does not exist, the type does not match, or there is no permission.
    /// </summary>
    internal static int? ReadInt(RegistryHive hive, string path, string name)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using var key = baseKey.OpenSubKey(path);
            return key?.GetValue(name) as int?;
        }
        catch (Exception exception) when (exception is SecurityException
                                              or UnauthorizedAccessException
                                              or IOException)
        {
            return null;
        }
    }

    /// <summary>
    /// Read registry string value. Returns null if the key or value does not exist, the type does not match, or there is no permission.
    /// </summary>
    private static string? ReadString(RegistryHive hive, string path, string name)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using var key = baseKey.OpenSubKey(path);
            return key?.GetValue(name) as string;
        }
        catch (Exception exception) when (exception is SecurityException
                                              or UnauthorizedAccessException
                                              or IOException)
        {
            return null;
        }
    }

    private static bool ContainsKeyword(string text)
    {
        foreach (var keyword in ToolKeywords)
        {
            if (text.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string? TryReadTextFile(string path)
    {
        try
        {
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length == 0)
            {
                return string.Empty;
            }

            // Task XML is usually UTF-16 LE (with BOM)
            if (bytes.Length > 1 && (bytes[0] == 0xFF && bytes[1] == 0xFE
                                     || bytes[0] == 0x3C && bytes[1] == 0x00))
            {
                return Encoding.Unicode.GetString(bytes);
            }

            return Encoding.UTF8.GetString(bytes);
        }
        catch (Exception exception) when (exception is IOException
                                              or UnauthorizedAccessException
                                              or SecurityException)
        {
            return null;
        }
    }

    /// <summary>
    /// Determine whether the ImagePath is still the system default <c>svchost.exe -k NetworkService</c>.
    ///
    /// You cannot only check the substring: <c>C:\Missing\svchost.exe -k NotNetworkService</c> Contains both
    /// "svchost.exe", "-k" and "NetworkService", substring matching will treat it as normal. Here it is broken down into
    /// The two parts of "executable file" and "parameters" require that the file name is correct, the file exists, and is followed by <c>-k</c>
    /// Following closely is NetworkService.
    /// </summary>
    private static bool LooksLikeSvchostNetworkService(string imagePath)
    {
        var expanded = Environment.ExpandEnvironmentVariables(imagePath).Trim();
        if (expanded.Length == 0)
        {
            return false;
        }

        var firstSpace = expanded.IndexOf(' ');
        var executable = (firstSpace < 0 ? expanded : expanded[..firstSpace]).Trim('"');
        var arguments = firstSpace < 0 ? string.Empty : expanded[(firstSpace + 1)..];

        if (!string.Equals(Path.GetFileName(executable), "svchost.exe", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!File.Exists(executable))
        {
            return false;
        }

        var tokens = arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var index = 0; index < tokens.Length; index++)
        {
            // Both writing methods are recognized: "-k NetworkService" and "-kNetworkService".
            if (tokens[index].Equals("-k", StringComparison.OrdinalIgnoreCase)
                && index + 1 < tokens.Length
                && tokens[index + 1].Equals("NetworkService", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (tokens[index].Equals("-kNetworkService", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether ObjectName is the system default NetworkService.
    ///
    /// Compare with full name: substring match will miss <c>NT AUTHORITY\NotNetworkService</c>,
    /// And that account does not exist at all, and the service still cannot be started.
    /// </summary>
    private static bool IsNetworkServiceAccount(string objectName)
    {
        var trimmed = objectName.Trim();

        return string.Equals(trimmed, @"NT AUTHORITY\NetworkService", StringComparison.OrdinalIgnoreCase)
               || string.Equals(trimmed, "NetworkService", StringComparison.OrdinalIgnoreCase);
    }

    private static bool Contains(string[] values, string expected)
    {
        foreach (var value in values)
        {
            if (string.Equals(value, expected, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    // ----------------The current value displayed when "not triggered"----------------

    private static string DescribeRdpDenyValue()
    {
        var policyValue = ReadInt(
            RegistryHive.LocalMachine,
            TerminalServerPolicyRegistryPath,
            "fDenyTSConnections");
        var localValue = ReadInt(
            RegistryHive.LocalMachine,
            TerminalServerRegistryPath,
            "fDenyTSConnections");
        return policyValue is not null
            ? $"{policyValue} (Group Policy)"
            : localValue?.ToString() ?? "not set";
    }

    /// <summary>
    /// Read Windows Hello related configuration for diagnostic display, and do not infer whether password verification will fail based on this.
    /// </summary>
    private static string DescribePasswordLessValue()
    {
        return ReadInt(
            RegistryHive.LocalMachine,
            PasswordLessRegistryPath,
            "DevicePasswordLessBuildVersion")?.ToString() ?? "not set";
    }

    private static string DescribeServiceDllKind()
    {
        var entry = GetServiceDllEntry();
        return entry.Exists ? entry.Kind.ToString() : "value does not exist";
    }

    private static string DescribeServiceKeyDeviationCount()
    {
        var count = GetServiceKeyDeviations().Count;
        return count == 0 ? "none" : $"{count} field exceptions";
    }

    /// <summary>
    /// The conclusion when it is triggered: how many hits were hit, and whether they were all cleared this time.
    ///
    /// If there is a hit, you should also say "scan is incomplete" - otherwise after clearing these items, the ones that were not scanned will never appear.
    /// Users will think that they have been cleared.
    /// </summary>
    private static string DescribeHitCount(int count)
    {
        var summary = $"{count} boot tasks or auto-start items point to RDP cracking tools.";
        return IsTaskScanIncomplete()
            ? summary + "The system denies access to some paths and the scan is incomplete."
            : summary;
    }

    /// <summary>
    /// The actual value of the persistent item in "All Check Items".
    ///
    /// The three states should be separated: the directory cannot be read (privileges were not elevated), the directory was scanned but the directory was rejected (incomplete), and the directory was scanned or not.
    /// The first two are not equivalent to "clean" and cannot be blurred with "hit item: 0".
    /// </summary>
    private static string DescribeToolPersistenceSummary()
    {
        if (!IsTaskScanReadable())
        {
            return "Scheduled task not read (requires administrator rights)";
        }

        var count = GetToolPersistenceHits().Count;
        return IsTaskScanIncomplete()
            ? $"Hit item: {count}; system denies access to some paths and the scan is incomplete."
            : $"Hits: {count}";
    }

    private static string DescribeTermsrvState(TermsrvFileState state)
    {
        if (!state.Exists)
        {
            return "File does not exist";
        }

        if (!state.Verified)
        {
            return "Temporarily unable to verify (requires administrator rights, or waiting for sfc)";
        }

        return state.Intact ? "Consistent with system component library" : "Inconsistent with system component library";
    }
}

/// <summary>
/// Type tag of diagnosis related logs: Let this group of checked logs have an independent category in the log file.
///
/// The logger has a caveat: preflight will also be called on unit test and startup failure paths, where there is no host container.
/// If you can't get the logger, you'll fall back to the empty implementation. You can't hang the check itself just because you can't remember the log.
/// </summary>
internal sealed class ChildSessionDiagnosticsLog
{
    private static readonly ILogger Cached = Resolve();

    /// <summary>Logger for inspection and repair. </summary>
    internal static ILogger Instance => Cached;

    private static ILogger Resolve()
    {
        try
        {
            // Unit testing and command line scenarios do not have WPF application instances, so a logger is not needed.
            // You can't touch the App either - its static initialization relies on a complete GUI host.
            if (System.Windows.Application.Current is null)
            {
                return NullLogger.Instance;
            }

            return App.GetLogger<ChildSessionDiagnosticsLog>();
        }
        catch (Exception)
        {
            return NullLogger.Instance;
        }
    }
}
