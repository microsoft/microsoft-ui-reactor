using System.Runtime.InteropServices;

namespace StressPerf.Shared;

/// <summary>Process private bytes and working set, read with GetProcessMemoryInfo.</summary>
public static partial class ProcessMemory
{
    public static (long PrivateBytes, long WorkingSetBytes) Read()
    {
        var counters = new ProcessMemoryCountersEx { Cb = (uint)Marshal.SizeOf<ProcessMemoryCountersEx>() };
        if (!GetProcessMemoryInfo(GetCurrentProcess(), ref counters, counters.Cb))
            throw new InvalidOperationException($"GetProcessMemoryInfo failed ({Marshal.GetLastPInvokeError()}).");
        return ((long)counters.PrivateUsage, (long)counters.WorkingSetSize);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessMemoryCountersEx
    {
        public uint Cb;
        public uint PageFaultCount;
        public nuint PeakWorkingSetSize;
        public nuint WorkingSetSize;
        public nuint QuotaPeakPagedPoolUsage;
        public nuint QuotaPagedPoolUsage;
        public nuint QuotaPeakNonPagedPoolUsage;
        public nuint QuotaNonPagedPoolUsage;
        public nuint PagefileUsage;
        public nuint PeakPagefileUsage;
        public nuint PrivateUsage;
    }

    [LibraryImport("kernel32.dll")]
    private static partial nint GetCurrentProcess();

    [LibraryImport("psapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetProcessMemoryInfo(nint process, ref ProcessMemoryCountersEx counters, uint size);
}
