using Microsoft.Win32.SafeHandles;
using Pulse.Core;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Pulse.Windows.Tests")]

namespace Pulse.Windows.Processes;

internal static class ProcessNative
{
    internal const uint QueryLimited = 0x1000;
    internal const uint Synchronize = 0x00100000;
    internal const uint Terminate = 0x0001;
    private const uint TokenQuery = 0x0008;
    internal const uint WaitSignaled = 0;
    internal const uint WaitTimeout = 258;

    [StructLayout(LayoutKind.Sequential)]
    internal struct FileTime
    {
        public uint Low;
        public uint High;
        public long Value => ((long)High << 32) | Low;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct IoCounters
    {
        private ulong readOperations, writeOperations, otherOperations;
        public ulong ReadBytes, WriteBytes;
        private ulong otherBytes;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MemoryCounters
    {
        public uint Size;
        private uint pageFaults;
        private nuint peakWorkingSet;
        public nuint WorkingSet;
        private nuint peakPagedPool, pagedPool, peakNonPagedPool, nonPagedPool, pagefile, peakPagefile;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int pid);

    [DllImport("kernel32.dll")]
    internal static extern int GetProcessId(SafeProcessHandle process);

    [DllImport("kernel32.dll")]
    internal static extern bool ProcessIdToSessionId(int pid, out int session);

    [DllImport("kernel32.dll")]
    internal static extern bool GetProcessTimes(SafeProcessHandle process, out FileTime created,
        out FileTime exited, out FileTime kernel, out FileTime user);

    [DllImport("kernel32.dll")]
    internal static extern bool GetProcessIoCounters(SafeProcessHandle process, out IoCounters counters);

    [DllImport("kernel32.dll")]
    internal static extern bool K32GetProcessMemoryInfo(SafeProcessHandle process, ref MemoryCounters counters, uint size);

    [DllImport("kernel32.dll")]
    internal static extern bool K32EnumProcesses([Out] int[] pids, uint bytes, out uint returnedBytes);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle process, int flags, StringBuilder path, ref int size);

    [DllImport("kernel32.dll")]
    private static extern bool IsProcessCritical(SafeProcessHandle process, out int isCritical);

    [DllImport("kernel32.dll")]
    private static extern bool GetProcessInformation(SafeProcessHandle process, int informationClass, out uint protectionLevel, uint size);

    [DllImport("advapi32.dll")]
    private static extern bool OpenProcessToken(SafeProcessHandle process, uint access, out SafeAccessTokenHandle token);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int informationClass,
        IntPtr information, int informationLength, out int returnedBytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern uint WaitForSingleObject(SafeProcessHandle process, uint milliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool TerminateProcess(SafeProcessHandle process, uint exitCode);

    internal static ProcessId Identify(SafeProcessHandle process, int pid, long created, StringBuilder imageBuffer)
    {
        const int TokenUser = 1;
        const int TokenSessionId = 12;
        var image = ReadImage(process, imageBuffer);
        if (!OpenProcessToken(process, TokenQuery, out var token))
        {
            token.Dispose();
            return new ProcessId(pid, created, -1, image, "");
        }

        using (token)
        {
            // TokenUser points to a SID inside this same allocation. Use the value before freeing it.
            GetTokenInformation(token, TokenUser, IntPtr.Zero, 0, out var bytes);
            if (bytes is < 16 or > 4096) return new ProcessId(pid, created, -1, image, "");
            var buffer = Marshal.AllocHGlobal(bytes);
            try
            {
                string sid = GetTokenInformation(token, TokenUser, buffer, bytes, out _)
                    ? new SecurityIdentifier(Marshal.ReadIntPtr(buffer)).Value : "";
                int session = GetTokenInformation(token, TokenSessionId, buffer, bytes, out _)
                    ? Marshal.ReadInt32(buffer) : -1;
                return new ProcessId(pid, created, session, image, sid);
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
    }

    private static string ReadImage(SafeProcessHandle process, StringBuilder path)
    {
        path.Clear();
        int size = path.Capacity;
        if (QueryFullProcessImageName(process, 0, path, ref size)) return path.ToString();
        if (path.Capacity >= 32768) return "";

        var longPath = new StringBuilder(32768);
        size = longPath.Capacity;
        return QueryFullProcessImageName(process, 0, longPath, ref size) ? longPath.ToString() : "";
    }

    internal static bool? Critical(SafeProcessHandle process) =>
        IsProcessCritical(process, out var value) ? value != 0 : null;

    internal static bool? Protected(SafeProcessHandle process) =>
        // PROCESS_INFORMATION_CLASS.ProcessProtectionLevelInfo and PROTECTION_LEVEL_NONE.
        GetProcessInformation(process, 7, out var value, sizeof(uint)) ? value != 0xFFFFFFFE : null;
}
