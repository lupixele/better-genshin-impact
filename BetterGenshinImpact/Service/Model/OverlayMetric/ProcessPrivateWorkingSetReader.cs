using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace BetterGenshinImpact.Service.Model.OverlayMetric;

/// <summary>
/// Read the private working set of the current process (Private Working Set), which is consistent with the caliber of the default "Memory" column of the Task Manager.
/// </summary>
internal static class ProcessPrivateWorkingSetReader
{
    /// <summary>
    /// PROCESSINFOCLASS.ProcessVmCounters。
    /// </summary>
    private const int ProcessVmCounters = 3;

    /// <summary>
    /// The pseudo handle returned by GetCurrentProcess does not need to be closed.
    /// </summary>
    private static readonly IntPtr CurrentProcessHandle = new(-1);

    /// <summary>
    /// Read the number of bytes of the current process's private working set.
    /// </summary>
    /// <returns>The number of bytes in the dedicated working set; fallback to the number of bytes in the working set when the system does not support it (such as older versions of Windows, Wine). </returns>
    public static long GetCurrentProcessBytes()
    {
        // 1. It is preferable to directly obtain PrivateWorkingSetSize through VM_COUNTERS_EX2. The cost is the same as reading the ordinary process counter.
        var size = Marshal.SizeOf<VmCountersEx2>();
        var status = NtQueryInformationProcess(CurrentProcessHandle, ProcessVmCounters, out var counters, size, out _);
        if (status == 0 && counters.PrivateWorkingSetSize != UIntPtr.Zero)
        {
            return (long)counters.PrivateWorkingSetSize;
        }

        // 2. Fall back to the working set when the EX2 structure is not supported; it contains shared pages and will be slightly larger than the task manager, but the same magnitude.
        using var process = Process.GetCurrentProcess();
        return process.WorkingSet64;
    }

    /// <summary>
    /// VM_COUNTERS_EX2 structure, supported starting from Windows 10; field order must be consistent with ntdll definition.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct VmCountersEx2
    {
        // The following fields are part of VM_COUNTERS_EX and are only used to ensure that subsequent field offsets are correct.
        public UIntPtr PeakVirtualSize;
        public UIntPtr VirtualSize;
        public uint PageFaultCount;
        public UIntPtr PeakWorkingSetSize;
        public UIntPtr WorkingSetSize;
        public UIntPtr QuotaPeakPagedPoolUsage;
        public UIntPtr QuotaPagedPoolUsage;
        public UIntPtr QuotaPeakNonPagedPoolUsage;
        public UIntPtr QuotaNonPagedPoolUsage;
        public UIntPtr PagefileUsage;
        public UIntPtr PeakPagefileUsage;
        public UIntPtr PrivateUsage;

        /// <summary>
        /// Number of private working set bytes.
        /// </summary>
        public UIntPtr PrivateWorkingSetSize;

        /// <summary>
        /// Shared commit size, unused, only used to ensure the correct size of the structure.
        /// </summary>
        public ulong SharedCommitUsage;
    }

    [DllImport("ntdll.dll", ExactSpelling = true)]
    private static extern int NtQueryInformationProcess(
        IntPtr processHandle,
        int processInformationClass,
        out VmCountersEx2 processInformation,
        int processInformationLength,
        out int returnLength);
}
