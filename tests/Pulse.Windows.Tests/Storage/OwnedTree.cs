using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

internal sealed class OwnedTree : IDisposable
{
    private static readonly DateTimeOffset DefaultAge = new(2026, 1, 3, 0, 0, 0, TimeSpan.Zero);
    private readonly HashSet<string> _files = new(StringComparer.Ordinal);
    private readonly HashSet<string> _dirs = new(StringComparer.Ordinal);
    private readonly HashSet<string> _junctions = new(StringComparer.Ordinal);
    internal string Root { get; }
    internal Pulse.Core.ScanOptions Options => new([new Pulse.Core.Root(Root, Pulse.Core.Source.Storage)],
        TimeSpan.FromHours(24), [], []);

    internal OwnedTree()
    {
        Root = Path.Combine(Path.GetDirectoryName(typeof(OwnedTree).Assembly.Location)!,
            "storage-fixture-" + Guid.NewGuid().ToString("N"));
        Checks.That(!System.IO.Directory.Exists(Root), "Fixture root must be unique.");
        System.IO.Directory.CreateDirectory(Root);
    }

    private string PathInTree(string relative)
    {
        var full = Path.GetFullPath(Path.Combine(Root, relative));
        Checks.That(full.StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.Ordinal), "Fixture path escaped its root.");
        return full;
    }

    internal string Target(string relative)
    {
        var path = PathInTree(relative);
        _files.Add(path);
        return path;
    }

    internal string DirectoryTarget(string relative)
    {
        var path = PathInTree(relative);
        for (var current = path; current != Root; current = Path.GetDirectoryName(current)!) _dirs.Add(current);
        return path;
    }

    internal string Directory(string relative)
    {
        var path = DirectoryTarget(relative);
        System.IO.Directory.CreateDirectory(path);
        return path;
    }

    internal string Write(string relative, byte[] bytes, DateTimeOffset? time = null)
    {
        var folder = Path.GetDirectoryName(relative);
        if (folder is { Length: > 0 }) Directory(folder);
        var path = Target(relative);
        File.WriteAllBytes(path, bytes);
        File.SetLastWriteTimeUtc(path, (time ?? DefaultAge).UtcDateTime);
        return path;
    }

    internal (string Path, int Error) TryLink(string relative, string existing)
    {
        Checks.That(_files.Contains(existing), "Hard-link source must be owned by this fixture.");
        var path = Target(relative);
        var created = CreateHardLinkW(@"\\?\" + path, @"\\?\" + existing, 0);
        return (path, created ? 0 : Marshal.GetLastWin32Error());
    }

    internal int TryJunction(string relative, string destination)
    {
        Checks.That(destination == Root || _dirs.Contains(destination), "Junction destination must be in the fixture.");
        var path = Directory(relative);
        using var handle = CreateFileW(@"\\?\" + path, 0x40000000, 0, 0, 3, 0x02200000, 0);
        if (handle.IsInvalid) return Marshal.GetLastWin32Error();
        var substitute = Encoding.Unicode.GetBytes(@"\??\" + destination);
        var display = Encoding.Unicode.GetBytes(destination);
        var data = new byte[20 + substitute.Length + display.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(data, 0xA0000003);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(4), checked((ushort)(data.Length - 8)));
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(10), checked((ushort)substitute.Length));
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(12), checked((ushort)(substitute.Length + 2)));
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(14), checked((ushort)display.Length));
        substitute.CopyTo(data, 16);
        display.CopyTo(data, 18 + substitute.Length);
        if (!DeviceIoControl(handle, 0x000900A4, data, data.Length, 0, 0, out _, 0)) return Marshal.GetLastWin32Error();
        _junctions.Add(path);
        return 0;
    }

    public void Dispose()
    {
        // Remove only paths recorded by this run. Unlink junctions before inspecting any children.
        foreach (var junction in _junctions) System.IO.Directory.Delete(junction);
        foreach (var file in _files)
            if (File.Exists(file)) File.Delete(file);
        foreach (var directory in _dirs.OrderByDescending(path => path.Length))
            if (System.IO.Directory.Exists(directory)) System.IO.Directory.Delete(directory);
        System.IO.Directory.Delete(Root);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLinkW(string path, string existing, nint reserved);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, nint security,
        uint disposition, uint flags, nint template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle file, uint code, byte[] data, int inputSize,
        nint output, int outputSize, out int returned, nint overlapped);
}
