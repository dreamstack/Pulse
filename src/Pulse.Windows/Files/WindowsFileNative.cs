using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using Pulse.Core;

namespace Pulse.Windows.Files;

internal static class WindowsFileNative
{
    internal const uint ReadData = 1, ReadAttributes = 0x80, Delete = 0x10000;
    internal const uint AllShares = 7;
    internal const FileAttributes UnsafeAttributes = FileAttributes.ReparsePoint | FileAttributes.Offline |
        (FileAttributes)0x00440000; // FILE_ATTRIBUTE_RECALL_ON_OPEN | FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS

    internal static SafeFileHandle Open(string path, uint access, uint share) =>
        CreateFileW(@"\\?\" + path, access, share, 0, 3, 0x02200000, 0); // Backup semantics and open reparse point.

    internal static string? FinalPath(SafeFileHandle handle)
    {
        var buffer = new StringBuilder(512);
        var size = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Capacity, 0);
        if (size >= buffer.Capacity)
        {
            buffer = new StringBuilder(checked((int)size + 1));
            size = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Capacity, 0);
        }
        if (size == 0 || size >= buffer.Capacity) return null;
        var path = buffer.ToString();
        return path.StartsWith(@"\\?\", StringComparison.Ordinal) && path.Length >= 7 && path[5] == ':'
            ? path[4..] : null;
    }

    internal static Outcome Describe(SafeFileHandle handle, bool directory, out StorageFileMetadata? metadata)
    {
        metadata = null;
        if (!BasicInfo(handle, 0, out var basic, (uint)Marshal.SizeOf<Basic>())) return LastError();
        if ((basic.Attributes & UnsafeAttributes) != 0)
            return new(State.Unsupported, "Reparse points and offline placeholders are excluded.");
        if (((basic.Attributes & FileAttributes.Directory) != 0) != directory)
            return new(State.Changed, "The path changed between a directory and a file.");
        if (!IdInfo(handle, 18, out var id, (uint)Marshal.SizeOf<FileIdentity>())) return LastError();
        if (id.Low == 0 && id.High == 0) return new(State.Unknown, "A stable file identifier is unavailable.");
        if (!StandardInfo(handle, 1, out var standard, (uint)Marshal.SizeOf<Standard>())) return LastError();
        if (standard.DeletePending != 0 || standard.EndOfFile < 0)
            return new(State.Changed, "The file is being removed or changed.");
        if (standard.Links == 0) return new(State.Unknown, "Hard-link information is unavailable.");
        long? allocation = standard.Allocation >= 0 ? standard.Allocation : null;
        if (!directory && (basic.Attributes & (FileAttributes.SparseFile | FileAttributes.Compressed)) != 0)
            allocation = CompressionInfo(handle, 8, out var compression, (uint)Marshal.SizeOf<Compression>()) && compression.Size >= 0
                ? compression.Size : null;
        try
        {
            metadata = new($"{id.Volume:X16}:{id.High:X16}{id.Low:X16}", standard.EndOfFile,
                allocation,
                DateTimeOffset.FromFileTime(basic.Write).ToUniversalTime(),
                standard.Links <= int.MaxValue ? (int)standard.Links : int.MaxValue, basic.Attributes);
            return new(State.Success, "File identity verified.");
        }
        catch (ArgumentOutOfRangeException) { return new(State.Unknown, "The file timestamp is unavailable."); }
    }

    internal static Outcome LastError() => Error(Marshal.GetLastWin32Error());

    internal static Outcome Error(int error) => error switch
    {
        2 or 3 or 303 or 1168 => new(State.Gone, "The file or folder is no longer available."),
        5 or 1314 => new(State.Denied, "Windows denied access to this file or folder."),
        32 or 33 or 1224 => new(State.Busy, "The file or folder is in use."),
        17 or 50 => new(State.Unsupported, "This operation is unsupported on this volume."),
        80 or 183 => new(State.Denied, "The destination already exists."),
        _ => new(State.Failed, $"Windows could not complete the operation (error {error}).")
    };

    internal static Outcome Rename(SafeFileHandle file, string destination)
    {
        // x64 FILE_RENAME_INFO. ReplaceIfExists stays false and the caller holds the destination directory lease.
        var nameBytes = Encoding.Unicode.GetBytes(@"\\?\" + destination);
        var size = checked(20 + nameBytes.Length + sizeof(char));
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.WriteInt64(buffer, 0, 0);
            Marshal.WriteIntPtr(buffer, 8, 0);
            Marshal.WriteInt32(buffer, 16, nameBytes.Length);
            Marshal.Copy(nameBytes, 0, buffer + 20, nameBytes.Length);
            Marshal.WriteInt16(buffer, size - sizeof(char), 0);
            return SetFileInformationByHandle(file, 3, buffer, (uint)size)
                ? new(State.Success, "File moved.") : LastError();
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Basic
    {
        internal long Creation, Access, Write, Change;
        internal FileAttributes Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Standard
    {
        internal long Allocation, EndOfFile;
        internal uint Links;
        internal byte DeletePending, Directory;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileIdentity { internal ulong Volume, Low, High; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Compression
    {
        internal long Size;
        internal ushort Format;
        internal byte UnitShift, ChunkShift, ClusterShift, Reserved1, Reserved2, Reserved3;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string fileName, uint access, uint share,
        nint security, uint disposition, uint flags, nint template);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, StringBuilder path, uint length, uint flags);

    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BasicInfo(SafeFileHandle file, int informationClass, out Basic info, uint size);

    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool StandardInfo(SafeFileHandle file, int informationClass, out Standard info, uint size);

    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IdInfo(SafeFileHandle file, int informationClass, out FileIdentity info, uint size);

    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CompressionInfo(SafeFileHandle file, int informationClass, out Compression info, uint size);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern uint GetDriveTypeW(string rootPath);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle file, int informationClass, nint info, uint size);
}
