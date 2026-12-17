using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;

namespace BetterGenshinImpact.Service.ChildSession;

/// <summary>
/// The minimal package of the Service Control Manager (SCM) only covers the four actions required for diagnosis and repair.
///
/// The System.ServiceProcess package is not introduced: that set of APIs cannot change the startup type, and cannot wait for the state migration to be completed.
/// Adjust advapi32 directly here to make the behavior more controllable.
/// </summary>
internal static class ChildSessionServiceNativeMethods
{
    private const uint ScManagerConnect = 0x0001;
    private const uint ServiceQueryStatus = 0x0004;
    private const uint ServiceStart = 0x0010;
    private const uint ServiceStop = 0x0020;
    private const uint ServiceChangeConfig = 0x0002;
    private const uint ServiceEnumerateDependents = 0x0008;

    private const uint ServiceControlStop = 0x00000001;
    private const uint ServiceActive = 0x00000001;
    private const int ErrorMoreData = 234;

    private const uint ServiceNoChange = 0xFFFFFFFF;
    private const uint ServiceDemandStart = 0x00000003;

    private const int ServiceStopped = 1;
    private const int ServiceStopPending = 3;
    private const int ServiceRunning = 4;

    private static readonly TimeSpan StateTimeout = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Query the service status code (SERVICE_STATUS.dwCurrentState). If the query fails, false is returned.
    /// </summary>
    internal static bool TryQueryState(string serviceName, out int state)
    {
        state = 0;

        using var handle = ServiceHandle.Open(serviceName, ServiceQueryStatus);
        if (!handle.IsValid)
        {
            return false;
        }

        if (!QueryServiceStatus(handle.Value, out var status))
        {
            return false;
        }

        state = (int)status.CurrentState;
        return true;
    }

    /// <summary>
    /// Start the service and wait for it to enter the running state.
    /// </summary>
    internal static bool TryStart(string serviceName, out string error)
    {
        error = string.Empty;

        using var handle = ServiceHandle.Open(serviceName, ServiceStart | ServiceQueryStatus);
        if (!handle.IsValid)
        {
            error = $"Unable to open service {serviceName} (error {Marshal.GetLastWin32Error()}).";
            return false;
        }

        if (QueryServiceStatus(handle.Value, out var status) && status.CurrentState == ServiceRunning)
        {
            return true;
        }

        if (!StartService(handle.Value, 0, IntPtr.Zero))
        {
            var code = Marshal.GetLastWin32Error();
            // 1056 = Service is already running
            if (code != 1056)
            {
                error = $"Failed to start service {serviceName} (error {code}: {new Win32Exception(code).Message}).";
                return false;
            }
        }

        if (WaitForState(handle.Value, ServiceRunning))
        {
            return true;
        }

        error = $"Service {serviceName} failed to enter the running state within {StateTimeout.TotalSeconds:0} seconds.";
        return false;
    }

    /// <summary>
    /// Stop the service and wait for it to stop. The service is not considered successful when it is not running.
    /// </summary>
    internal static bool TryStop(string serviceName, out string error)
    {
        error = string.Empty;

        using var handle = ServiceHandle.Open(serviceName, ServiceStop | ServiceQueryStatus);
        if (!handle.IsValid)
        {
            error = $"Unable to open service {serviceName} (error {Marshal.GetLastWin32Error()}).";
            return false;
        }

        if (!QueryServiceStatus(handle.Value, out var status))
        {
            error = $"Unable to query service {serviceName} status.";
            return false;
        }

        if (status.CurrentState == ServiceStopped)
        {
            return true;
        }

        if (!ControlService(handle.Value, ServiceControlStop, out _))
        {
            var code = Marshal.GetLastWin32Error();
            if (code != 1062)
            {
                error = $"Stopping service {serviceName} failed (error {code}: {new Win32Exception(code).Message}).";
                return false;
            }
        }

        if (WaitForState(handle.Value, ServiceStopped))
        {
            return true;
        }

        error = $"Service {serviceName} failed to stop within {StateTimeout.TotalSeconds:0} seconds.";
        return false;
    }

    /// <summary>
    /// Change the startup type to "Manual" (Windows default for TermService).
    /// </summary>
    internal static bool TrySetStartTypeToManual(string serviceName, out string error)
    {
        error = string.Empty;

        using var handle = ServiceHandle.Open(serviceName, ServiceChangeConfig);
        if (!handle.IsValid)
        {
            error = $"Unable to open service {serviceName} to modify startup type (Error {Marshal.GetLastWin32Error()}).";
            return false;
        }

        if (!ChangeServiceConfig(
                handle.Value,
                ServiceNoChange,
                ServiceDemandStart,
                ServiceNoChange,
                null,
                null,
                IntPtr.Zero,
                null,
                null,
                null,
                null))
        {
            var code = Marshal.GetLastWin32Error();
            error = $"Modification of startup type failed for {serviceName} (error {code}: {new Win32Exception(code).Message}).";
            return false;
        }

        return true;
    }

    /// <summary>
    /// Polling waits for the service to enter the target state.
    /// </summary>
    private static bool WaitForState(IntPtr handle, int expected)
    {
        var deadline = DateTime.UtcNow + StateTimeout;
        while (DateTime.UtcNow < deadline)
        {
            if (!QueryServiceStatus(handle, out var status))
            {
                return false;
            }

            if (status.CurrentState == expected)
            {
                return true;
            }

            // Service time needs to be given during status migration. Here, polling is 200ms.
            Thread.Sleep(200);
        }

        return false;
    }

    /// <summary>
    /// Lists the service names currently running and dependent on the specified service.
    ///
    /// When stopping a service that still has running dependencies, SCM will directly reject it (error 1051), so restart TermService
    /// These dependencies must be stopped first - `UmRdpService` depends on TermService, and it is usually running.
    /// If the dependency list cannot be read, an empty collection is returned: the caller will still try to stop, and press 1051 to give an executable prompt when it fails.
    /// </summary>
    internal static IReadOnlyList<string> GetRunningDependents(string serviceName)
    {
        var dependents = new List<string>();

        using var handle = ServiceHandle.Open(
            serviceName,
            ServiceQueryStatus | ServiceEnumerateDependents);
        if (!handle.IsValid)
        {
            return dependents;
        }

        if (EnumDependentServicesW(handle.Value, ServiceActive, IntPtr.Zero, 0, out var needed, out _))
        {
            // Returns true directly when there are no dependencies.
            return dependents;
        }

        if (Marshal.GetLastWin32Error() != ErrorMoreData || needed == 0)
        {
            return dependents;
        }

        var buffer = Marshal.AllocHGlobal((int)needed);
        try
        {
            if (!EnumDependentServicesW(
                    handle.Value,
                    ServiceActive,
                    buffer,
                    needed,
                    out _,
                    out var returned))
            {
                return dependents;
            }

            var size = Marshal.SizeOf<EnumServiceStatus>();
            for (var index = 0; index < returned; index++)
            {
                var item = Marshal.PtrToStructure<EnumServiceStatus>(buffer + (index * size));
                var name = Marshal.PtrToStringUni(item.ServiceName);
                if (!string.IsNullOrWhiteSpace(name))
                {
                    dependents.Add(name);
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return dependents;
    }

    /// <summary>
    /// Update service configuration via SCM.
    ///
    /// When directly writing to the registry, the old configuration is still in the SCM memory and will not be read again until the system is restarted; read back the registry after the changes are made.
    /// Of course it is a new value, so "repair successful" but the service still cannot be started. This API will take effect immediately.
    /// </summary>
    /// <param name="serviceName">Service name. </param>
    /// <param name="binaryPath">New executable image path; null means no change. </param>
    /// <param name="startName">New running account; null means no change. </param>
    /// <param name="dependencies">Complete dependency list; null means no change. </param>
    /// <param name="error">Failure reason. </param>
    internal static bool TryChangeServiceConfig(
        string serviceName,
        string? binaryPath,
        string? startName,
        string[]? dependencies,
        out string error)
    {
        error = string.Empty;

        using var handle = ServiceHandle.Open(serviceName, ServiceChangeConfig);
        if (!handle.IsValid)
        {
            error = $"Unable to open service {serviceName} to modify configuration (error {Marshal.GetLastWin32Error()}).";
            return false;
        }

        // Multiple strings should end with two \0: one is added here, and one will be added when marshaling.
        var dependencyString = dependencies is { Length: > 0 }
            ? string.Join("\0", dependencies) + "\0"
            : null;

        if (!ChangeServiceConfig(
                handle.Value,
                ServiceNoChange,
                ServiceNoChange,
                ServiceNoChange,
                binaryPath,
                null,
                IntPtr.Zero,
                dependencyString,
                startName,
                null,
                null))
        {
            var code = Marshal.GetLastWin32Error();
            error = $"Modification of service configuration for {serviceName} failed (error {code}: {new Win32Exception(code).Message}).";
            return false;
        }

        return true;
    }

    /// <summary>
    /// Open a service handle and close it on Dispose.
    /// </summary>
    private sealed class ServiceHandle : IDisposable
    {
        private ServiceHandle(IntPtr value)
        {
            Value = value;
        }

        internal IntPtr Value { get; }

        internal bool IsValid => Value != IntPtr.Zero;

        /// <summary>
        /// Open the specified service and return an invalid handle if it fails.
        /// </summary>
        internal static ServiceHandle Open(string serviceName, uint access)
        {
            var manager = OpenSCManagerW(null, null, ScManagerConnect);
            if (manager == IntPtr.Zero)
            {
                return new ServiceHandle(IntPtr.Zero);
            }

            var service = IntPtr.Zero;
            var error = 0;

            try
            {
                service = OpenServiceW(manager, serviceName, access);
                error = Marshal.GetLastWin32Error();
            }
            finally
            {
                _ = CloseServiceHandle(manager);

                // Success of CloseServiceHandle will clear GetLastError to 0, and the caller will then read
                // It means "no mistakes". Here, put the error code of OpenServiceW back and then return.
                Marshal.SetLastPInvokeError(error);
            }

            return new ServiceHandle(service);
        }

        public void Dispose()
        {
            if (Value != IntPtr.Zero)
            {
                _ = CloseServiceHandle(Value);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatus
    {
        internal uint ServiceType;
        internal uint CurrentState;
        internal uint ControlsAccepted;
        internal uint Win32ExitCode;
        internal uint ServiceSpecificExitCode;
        internal uint CheckPoint;
        internal uint WaitHint;
    }

    /// <summary>The array element returned by EnumDependentServices. </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct EnumServiceStatus
    {
        internal IntPtr ServiceName;
        internal IntPtr DisplayName;
        internal ServiceStatus Status;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenSCManagerW(string? machineName, string? databaseName, uint access);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenServiceW(IntPtr manager, string serviceName, uint access);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseServiceHandle(IntPtr handle);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryServiceStatus(IntPtr service, out ServiceStatus status);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool StartService(IntPtr service, int argumentCount, IntPtr arguments);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ControlService(IntPtr service, uint control, out ServiceStatus status);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDependentServicesW(
        IntPtr service,
        uint serviceState,
        IntPtr services,
        uint bufferSize,
        out uint bytesNeeded,
        out uint servicesReturned);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChangeServiceConfig(
        IntPtr service,
        uint serviceType,
        uint startType,
        uint errorControl,
        string? binaryPathName,
        string? loadOrderGroup,
        IntPtr tagId,
        string? dependencies,
        string? serviceStartName,
        string? password,
        string? displayName);
}
