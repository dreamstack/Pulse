using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Pulse.Core;

namespace Pulse.Windows.Files;

internal static class NativeDirectoryEnumeration
{
    internal static IEnumerable<StorageChild> Enumerate(SafeFileHandle directory)
    {
        const int capacity = 64 * 1024;
        const int header = 104; // FILE_ID_BOTH_DIR_INFO.FileName on x64.
        var buffer = Marshal.AllocHGlobal(capacity);
        try
        {
            var information = 11; // FileIdBothDirectoryRestartInfo.
            while (ReadDirectory(directory, information, buffer, capacity))
            {
                information = 10; // FileIdBothDirectoryInfo.
                for (var offset = 0; ;)
                {
                    var next = Marshal.ReadInt32(buffer, offset);
                    var attributes = (FileAttributes)Marshal.ReadInt32(buffer, offset + 56);
                    var length = Marshal.ReadInt32(buffer, offset + 60);
                    if (length <= 0 || (length & 1) != 0 || length > capacity - offset - header ||
                        (next != 0 && (next < header + length || next > capacity - offset - header)))
                        throw new IOException("Windows returned an invalid directory entry.");
                    var name = Marshal.PtrToStringUni(buffer + offset + header, length / 2)!;
                    if (name is not ("." or "..")) yield return new StorageChild(name, attributes);
                    if (next == 0) break;
                    offset += next;
                }
            }
            var error = Marshal.GetLastWin32Error();
            if (error != 18) throw new IOException($"Directory enumeration stopped (Windows error {error}).");
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadDirectory(SafeFileHandle directory, int information, nint buffer, int size);
}
