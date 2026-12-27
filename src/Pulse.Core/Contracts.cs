using System.Collections.Immutable;

namespace Pulse.Core;

public enum State { Success, Unknown, Stale, Partial, Denied, Unsupported, Cancelled, Changed, Gone, Failed, Running, Busy }
public record Outcome(State State, string Message)
{
    public bool Ok => State == State.Success;
}
public sealed record ProcessId(int Pid, long CreatedFileTime, int Session, string Image, string Sid);
public sealed record Adapter(string Key, string Name, long? Capacity, long? Used, double? Utilization,
    double? Celsius, double? Watts, string Source, string? StableId = null, long? Shared = null)
{
    public long? Free => Capacity >= Used && Used >= 0 ? Capacity - Used : null;
}
public sealed record Usage(long? Dedicated, double? Percent, long? Shared = null, string? Engine = null);
public sealed record ProcessReading(ProcessId Id, string Name, double? Cpu, long? WorkingSet, double? ReadRate,
    double? WriteRate, ImmutableDictionary<string, Usage> Gpus, string? DeniedReason = null, Footprint? Disk = null,
    string? Host = null)
{
    public string DisplayName => Host == null ? Name : $"{Host} · {Name}";
}
public sealed record Footprint(long Bytes, string Root, string Source, DateTimeOffset Updated);
public sealed record Snapshot(DateTimeOffset Time, double? Cpu, long? RamUsed, long? RamCapacity,
    ImmutableArray<Adapter> Adapters, ImmutableArray<ProcessReading> Processes, string Diagnostics, State State = State.Success)
{
    public static Snapshot Empty => new(DateTimeOffset.MinValue, null, null, null, [], [], "Warming up", State.Unknown);
}
public interface IProcessSampler : IDisposable { Snapshot Sample(CancellationToken token); void Reset(); }
public interface IProcessActions { Task<Outcome> StopAsync(ProcessId target, bool graceful, CancellationToken token); }

public enum Source { Storage, UserTemp, WindowsTemp, Nvidia, Unreal, Unity, Blender, AI, Installer, Model }
public sealed record Root(string Path, Source Source);
public sealed record FileEntry(string Path, Root Root, string FileId, long Length, long? Allocated,
    DateTimeOffset Modified, int Links, string Category, string? Refusal = null)
{
    public bool Eligible => Refusal == null;
    public string Name => System.IO.Path.GetFileName(Path);
    public string Folder => System.IO.Path.GetDirectoryName(Path) ?? "";
}
public sealed record ScanOptions(ImmutableArray<Root> Roots, TimeSpan MinimumAge,
    ImmutableArray<string> Exclusions, ImmutableArray<string> ManagedRoots);
public sealed record ScanProgress(int Files, int Skipped, long Bytes, ImmutableArray<FileEntry> Largest = default);
public sealed record ScanResult(ImmutableArray<FileEntry> Files, int Skipped, State State, string Message)
{
    public bool Complete => State == State.Success;
}
public interface IStorageScanner
{
    Task<ScanResult> ScanAsync(ScanOptions options, IProgress<ScanProgress>? progress, CancellationToken token);
    Task<IReadOnlyList<IReadOnlyList<FileEntry>>> DuplicatesAsync(IEnumerable<FileEntry> files, CancellationToken token);
}
public sealed record FileOutcome(FileEntry File, Outcome Result);
public interface IFileActions
{
    Task<IReadOnlyList<FileOutcome>> RecycleAsync(ImmutableArray<FileEntry> files, ScanOptions options, CancellationToken token);
    Task<Outcome> MoveAsync(FileEntry file, string destinationDirectory, ScanOptions options, CancellationToken token);
}
public record Volume(string Path, string Name, long Total, long Free);
public record Model(string Name, string Source, bool Running, long? Bytes, long? Vram, string? Path, DateTimeOffset Updated);
public record ModelList(ImmutableArray<Model> Items, Outcome Status);
public interface IModelProvider
{
    Task<ModelList> ListAsync(CancellationToken token);
    Task<Outcome> UnloadAsync(string name, CancellationToken token);
}
