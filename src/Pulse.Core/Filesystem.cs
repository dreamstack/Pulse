namespace Pulse.Core;

public sealed record StorageChild(string Name, FileAttributes Attributes);

public sealed record StorageFileMetadata(string Id, long Length, long? Allocated,
    DateTimeOffset Modified, int Links, FileAttributes Attributes);

public enum StorageFileAccess { ReadContents, Recycle, Move }

public interface IStorageFileSystem
{
    Outcome OpenDirectory(string path, out IStorageDirectory? directory);
    Outcome Inspect(IStorageDirectory directory, string name, out StorageFileMetadata? metadata);
    Outcome OpenFile(string path, StorageFileAccess access, out IStorageFile? file);
    string? ProtectionReason(Root root, string path);
    string? WorkloadReason(Source source);
}

public interface IStorageDirectory : IDisposable
{
    string Path { get; }
    string Id { get; }
    IEnumerable<StorageChild> Enumerate();
}

public interface IStorageFile : IDisposable
{
    string Path { get; }
    StorageFileMetadata Metadata { get; }
    Outcome Verify();
    int Read(Span<byte> buffer, long offset);
    Outcome MoveTo(IStorageDirectory destination);
}

public interface IStorageRecycle
{
    Task<Outcome> RecycleAsync(IStorageFile file, CancellationToken token);
}
