using System.Diagnostics;
using Microsoft.Win32.SafeHandles;
using Pulse.Core;
using static Pulse.Windows.Files.WindowsFileNative;

namespace Pulse.Windows.Files;

public sealed class WindowsFileSystem : IStorageFileSystem
{
    private readonly WindowsStorageProtection _protection = new();

    public static IReadOnlyList<Volume> GetVolumes()
    {
        var result = new List<Volume>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType is DriveType.Fixed or DriveType.Removable && drive.IsReady)
                    result.Add(new Volume(drive.Name, drive.VolumeLabel, drive.TotalSize, drive.TotalFreeSpace));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
        return result;
    }

    public string? ProtectionReason(Root root, string path) => _protection.Refusal(root, path);

    public string? WorkloadReason(Source source)
    {
        string[] names = source switch
        {
            Source.Nvidia => ["NVIDIA App", "blender", "UnrealEditor", "Unity"],
            Source.Unreal => ["UnrealEditor", "UE4Editor", "UnrealEditor-Cmd", "UnrealBuildTool", "ShaderCompileWorker"],
            Source.Unity => ["Unity", "UnityShaderCompiler", "UnityPackageManager"],
            Source.Blender => ["blender", "blender-launcher"],
            Source.AI => ["ComfyUI", "python", "pythonw", "ollama", "ollama app"],
            Source.Installer => ["msiexec", "setup", "TiWorker", "TrustedInstaller"],
            _ => []
        };
        try
        {
            foreach (var name in names)
            {
                var processes = Process.GetProcessesByName(name);
                foreach (var process in processes) process.Dispose();
                if (processes.Length != 0) return "A workload that may be using this source is running.";
            }
            return null;
        }
        catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return "The source's running workloads could not be checked.";
        }
    }

    public Outcome OpenDirectory(string path, out IStorageDirectory? directory)
    {
        directory = null;
        if (!IsLocalAbsolute(path)) return new(State.Unsupported, "Only local drive paths are supported.");
        var handles = new List<SafeFileHandle>();
        var ready = false;
        try
        {
            var parent = path[..3];
            var driveStatus = Pin(parent, handles, out parent, out var id);
            if (!driveStatus.Ok) return driveStatus;
            foreach (var component in path[3..].Split('\\', StringSplitOptions.RemoveEmptyEntries))
            {
                var status = Pin(Path.Combine(parent, component), handles, out parent, out id);
                if (!status.Ok) return status;
            }
            directory = new DirectoryLease(parent, id, handles);
            ready = true;
            return new(State.Success, "Local folder verified.");
        }
        finally
        {
            if (!ready) foreach (var handle in handles) handle.Dispose();
        }
    }

    private static Outcome Pin(string path, List<SafeFileHandle> handles, out string final, out string id)
    {
        final = path;
        id = "";
        var handle = Open(path, ReadData | ReadAttributes, 3); // Permit child writes and deny directory rename sharing.
        var openError = handle.IsInvalid ? LastError() : null;
        handles.Add(handle);
        if (openError is not null) return openError;
        var status = Describe(handle, true, out var metadata);
        if (!status.Ok || metadata is null) return status;
        var actual = FinalPath(handle);
        if (!string.Equals(path, actual, StringComparison.OrdinalIgnoreCase))
            return new(State.Changed, "The folder resolves to a different location.");
        final = actual!;
        id = metadata.Id;
        return new(State.Success, "Folder pinned.");
    }

    public Outcome Inspect(IStorageDirectory directory, string name, out StorageFileMetadata? metadata)
    {
        metadata = null;
        if (directory is not DirectoryLease parent || !IsName(name))
            return new(State.Denied, "The scan entry has an invalid name.");
        var path = Path.Combine(parent.Path, name);
        using var attributes = Open(path, ReadAttributes, AllShares);
        if (attributes.IsInvalid) return LastError();
        var status = Describe(attributes, false, out metadata);
        if (!status.Ok || metadata is null) return status;

        using var probe = Open(path, ReadData | ReadAttributes, 0);
        if (probe.IsInvalid)
        {
            var failure = LastError();
            if (failure.State is not (State.Busy or State.Denied)) metadata = null;
            return failure;
        }
        status = Describe(probe, false, out var current);
        if (status.Ok && metadata == current) return status;
        metadata = null;
        return new(State.Changed, "The file changed during enumeration.");
    }

    public Outcome OpenFile(string path, StorageFileAccess access, out IStorageFile? file)
    {
        file = null;
        if (!IsLocalAbsolute(path) || !IsName(Path.GetFileName(path)))
            return new(State.Unsupported, "The file path is not a supported local path.");
        var parentStatus = OpenDirectory(Path.GetDirectoryName(path)!, out var directory);
        if (!parentStatus.Ok || directory is not DirectoryLease parent) return parentStatus;
        SafeFileHandle? handle = null;
        var ready = false;
        try
        {
            path = Path.Combine(parent.Path, Path.GetFileName(path));
            var desired = ReadData | ReadAttributes;
            uint shares = 1;
            if (access is StorageFileAccess.Move or StorageFileAccess.Recycle)
            {
                desired |= Delete;
                shares = access == StorageFileAccess.Recycle ? 5u : 0;
                using var probe = Open(path, desired, 0);
                if (probe.IsInvalid) return LastError();
                var probeStatus = Describe(probe, false, out _);
                if (!probeStatus.Ok) return probeStatus;
            }
            handle = Open(path, desired, shares);
            if (handle.IsInvalid) return LastError();
            var status = Describe(handle, false, out var metadata);
            if (!status.Ok || metadata is null) return status;
            var actual = FinalPath(handle);
            if (!string.Equals(path, actual, StringComparison.Ordinal))
                return new(State.Changed, "The file's normalized path changed.");
            file = new FileLease(path, metadata, handle, parent, access);
            ready = true;
            return status;
        }
        finally
        {
            if (!ready)
            {
                handle?.Dispose();
                parent.Dispose();
            }
        }
    }

    private static bool IsLocalAbsolute(string path)
    {
        if (path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\' ||
            path.AsSpan(2).Contains(':') || path.Contains('/')) return false;
        if (path.Length > 3 && !path[3..].Split('\\').All(IsName)) return false;
        return GetDriveTypeW(path[..3]) is 2 or 3 or 6;
    }

    private static bool IsName(string name) => name.Length > 0 && !name.EndsWith('.') && !name.EndsWith(' ') &&
        name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) < 0;

    private sealed class DirectoryLease(string path, string id, List<SafeFileHandle> handles) : IStorageDirectory
    {
        public string Path { get; } = path;
        public string Id { get; } = id;
        internal SafeFileHandle Handle => handles[^1];

        public IEnumerable<StorageChild> Enumerate() => NativeDirectoryEnumeration.Enumerate(Handle);

        public void Dispose()
        {
            for (var index = handles.Count - 1; index >= 0; index--) handles[index].Dispose();
        }
    }

    internal sealed class FileLease(string path, StorageFileMetadata original, SafeFileHandle handle,
        IStorageDirectory parent, StorageFileAccess access) : IStorageFile
    {
        public string Path { get; } = path;
        public StorageFileMetadata Metadata { get; } = original;
        internal string? CurrentPath => FinalPath(handle);
        internal bool CanRecycle => access == StorageFileAccess.Recycle;

        public Outcome Verify() => VerifyAt(Path);
        internal Outcome TransferReviewed(string destination) => CanRecycle ? Rename(handle,destination)
            : new(State.Denied,"A reviewed recycle lease is required.");
        internal Outcome VerifyAt(string expected)
        {
            var actual = CurrentPath;
            if (!string.Equals(expected, actual, StringComparison.Ordinal))
                return new(State.Changed, "The file path changed after review.");
            using var named = Open(expected, ReadAttributes, AllShares);
            if (named.IsInvalid) return LastError();
            var status = Describe(named, false, out var current);
            if (!status.Ok || current is null) return status;
            return Metadata == current && string.Equals(FinalPath(named), expected, StringComparison.Ordinal)
                ? status : new(State.Changed, "The file changed after review.");
        }

        public int Read(Span<byte> buffer, long offset) => RandomAccess.Read(handle, buffer, offset);

        public Outcome MoveTo(IStorageDirectory destination)
        {
            if (access != StorageFileAccess.Move || destination is not DirectoryLease folder)
                return new(State.Denied, "The move source or destination was not verified.");
            if (!Metadata.Id.AsSpan(0, 16).SequenceEqual(folder.Id.AsSpan(0, 16)))
                return new(State.Unsupported, "Move is available only within the same local volume.");
            if (!string.Equals(FinalPath(folder.Handle), folder.Path, StringComparison.Ordinal) ||
                !Describe(folder.Handle, true, out var target).Ok || target?.Id != folder.Id)
                return new(State.Changed, "The destination folder changed after review.");
            return Rename(handle, System.IO.Path.Combine(folder.Path, System.IO.Path.GetFileName(Path)));
        }

        public void Dispose()
        {
            handle.Dispose();
            parent.Dispose();
        }
    }
}

