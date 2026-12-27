using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Pulse.Windows.Telemetry;

// Only collect PID → parent PID pairs. No command lines, document names or model inputs.
internal static class RuntimeParents
{
    internal static Dictionary<int,int> Read()
    {
        Dictionary<int,int> parents = [];
        using var snapshot = CreateToolhelp32Snapshot(2, 0); // TH32CS_SNAPPROCESS
        if (snapshot.IsInvalid) return parents;
        var item = new Entry { Size = (uint)Marshal.SizeOf<Entry>() };
        if (Process32FirstW(snapshot,ref item))
        {
            do { parents[item.Pid] = item.Parent; } while (Process32NextW(snapshot,ref item));
        }
        return parents;
    }

    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    private struct Entry
    {
        public uint Size, Usage;
        public int Pid;
        public nuint Heap;
        public uint Module, Threads;
        public int Parent, Priority;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=260)] public string? Executable;
    }
    [DllImport("kernel32.dll")] private static extern SafeFileHandle CreateToolhelp32Snapshot(uint flags,uint pid);
    [DllImport("kernel32.dll",ExactSpelling=true)] private static extern bool Process32FirstW(SafeFileHandle snapshot,ref Entry item);
    [DllImport("kernel32.dll",ExactSpelling=true)] private static extern bool Process32NextW(SafeFileHandle snapshot,ref Entry item);
}
