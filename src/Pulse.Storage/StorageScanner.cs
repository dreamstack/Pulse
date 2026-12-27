using System.Collections.Immutable;
using System.Diagnostics;
using Pulse.Core;

namespace Pulse.Storage;

public sealed class StorageScanner(IStorageFileSystem filesystem, TimeProvider? clock = null) : IStorageScanner
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly SemaphoreSlim _scan = new(1);
    private const FileAttributes Unavailable = FileAttributes.ReparsePoint | FileAttributes.Offline |
        (FileAttributes)0x00440000; // FILE_ATTRIBUTE_RECALL_ON_OPEN | FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS

    public async Task<ScanResult> ScanAsync(ScanOptions options, IProgress<ScanProgress>? progress, CancellationToken token)
    {
        try { await _scan.WaitAsync(token).ConfigureAwait(false); }
        catch (OperationCanceledException) { return new([], 0, State.Cancelled, "Scan cancelled."); }
        try { return await Task.Run(() => Scan(options, progress, token), CancellationToken.None).ConfigureAwait(false); }
        finally { _scan.Release(); }
    }

    private ScanResult Scan(ScanOptions options, IProgress<ScanProgress>? progress, CancellationToken token)
    {
        var policy = new StoragePolicy(filesystem, options);
        var roots = new List<Root>();
        var scopes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var restrictions = new HashSet<string>(StringComparer.Ordinal);
        var files = ImmutableArray.CreateBuilder<FileEntry>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var counted = new HashSet<string>(StringComparer.Ordinal);
        var ageReference = _clock.GetUtcNow();
        var workloads = new Dictionary<Source, string?>();
        var cadence = Stopwatch.StartNew();
        var preview = new PriorityQueue<FileEntry, long>();
        var skipped = 0;
        var partial = false;
        long bytes = 0;

        try
        {
            if (!options.Roots.IsDefaultOrEmpty)
                foreach (var candidate in options.Roots)
                {
                    token.ThrowIfCancellationRequested();
                    if (StoragePolicy.Normalize(candidate.Path, out var path)) roots.Add(new Root(path, candidate.Source));
                    else Skip(true);
                }
            // Most specific explicitly configured root owns an overlap. Storage is a generic fallback.
            var ordered = roots.OrderByDescending(root => root.Path.Length).ThenBy(root => root.Source == Source.Storage)
                .DistinctBy(root => root.Path, StringComparer.OrdinalIgnoreCase).ToArray();
            scopes.UnionWith(ordered.Select(root => root.Path));
            foreach (var root in ordered)
            {
                token.ThrowIfCancellationRequested();
                if (!workloads.TryGetValue(root.Source, out var workload))
                    workloads[root.Source] = workload = filesystem.WorkloadReason(root.Source);
                Walk(root, workload);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            Report();
            return new(files.ToImmutable(), skipped, State.Cancelled, "Scan cancelled. Results are incomplete.");
        }

        Report();
        var message = partial ? "Some locations or metadata could not be read. Totals are incomplete."
            : skipped == 0 ? "Scan complete." : "Scan complete with exclusions.";
        if (restrictions.Count > 0) message += " " + string.Join(" ", restrictions.Take(3));
        return new(files.ToImmutable(), skipped, partial ? State.Partial : State.Success, message);

        void Walk(Root root, string? workload)
        {
            var directories = new Stack<string>();
            directories.Push(root.Path);
            while (directories.TryPop(out var path))
            {
                token.ThrowIfCancellationRequested();
                ReportIfDue();
                var isRoot = string.Equals(path, root.Path, StringComparison.OrdinalIgnoreCase);
                if (!isRoot && scopes.Contains(path)) continue;
                var refusal = IsTemporary(root.Source) ? policy.PathRefusal(root, path) : null;
                if (policy.Excluded(path) || refusal is not null)
                {
                    if (isRoot && refusal is not null) restrictions.Add(refusal);
                    Skip(false);
                    continue;
                }
                var status = filesystem.OpenDirectory(path, out var directory);
                using (directory)
                {
                    if (!status.Ok || directory is null)
                    {
                        Skip(status.State != State.Unsupported || path == root.Path);
                        continue;
                    }
                    if (!visited.Add(directory.Id)) continue;
                    try
                    {
                        foreach (var child in directory.Enumerate())
                        {
                            token.ThrowIfCancellationRequested();
                            ReportIfDue();
                            if ((child.Attributes & Unavailable) != 0)
                            {
                                Skip(false);
                                continue;
                            }
                            var childPath = Path.Combine(directory.Path, child.Name);
                            if ((child.Attributes & FileAttributes.Directory) != 0)
                            {
                                directories.Push(childPath);
                                continue;
                            }
                            if (policy.Excluded(childPath) ||
                                (IsTemporary(root.Source) && policy.PathRefusal(root, childPath) is not null))
                            {
                                Skip(false);
                                continue;
                            }
                            AddFile(root, directory, child.Name, childPath, workload);
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        Skip(true);
                    }
                }
            }
        }

        void AddFile(Root root, IStorageDirectory directory, string name, string path, string? workload)
        {
            var result = filesystem.Inspect(directory, name, out var metadata);
            if (metadata is null || (metadata.Attributes & Unavailable) != 0)
            {
                Skip(result.State != State.Unsupported);
                return;
            }
            if ((root.Source == Source.Installer && !StoragePolicy.InstallerPayload(path)) ||
                (IsTemporary(root.Source) && (metadata.Attributes & FileAttributes.System) != 0))
            {
                Skip(false);
                return;
            }
            var refusal = policy.Refusal(root, path, metadata, ageReference, workload);
            if (!result.Ok) refusal ??= result.Message;
            if (metadata.Allocated is null && root.Source == Source.Storage) partial = true;
            files.Add(new FileEntry(path, root, metadata.Id, metadata.Length, metadata.Allocated,
                metadata.Modified, metadata.Links, StoragePolicy.Category(root, path), refusal));
            if (counted.Add(metadata.Id))
            {
                var value = metadata.Allocated ?? 0;
                bytes = value <= long.MaxValue - bytes ? bytes + value : long.MaxValue;
                if (root.Source == Source.Storage && progress != null && value > 0)
                {
                    if (preview.Count < 3) preview.Enqueue(files[^1], value);
                    else preview.EnqueueDequeue(files[^1], value);
                }
            }
        }

        void Skip(bool incomplete)
        {
            if (skipped < int.MaxValue) skipped++;
            partial |= incomplete;
        }

        void ReportIfDue()
        {
            if (cadence.ElapsedMilliseconds < 180) return;
            Report();
            cadence.Restart();
        }

        void Report() => progress?.Report(new ScanProgress(files.Count, skipped, bytes,
            [..preview.UnorderedItems.OrderByDescending(x => x.Priority).Select(x => x.Element)]));
    }

    private static bool IsTemporary(Source source) => source is not (Source.Storage or Source.Model);

    public Task<IReadOnlyList<IReadOnlyList<FileEntry>>> DuplicatesAsync(IEnumerable<FileEntry> files, CancellationToken token) =>
        Task.Run(() => FindDuplicates(files, token), token);

    private IReadOnlyList<IReadOnlyList<FileEntry>> FindDuplicates(IEnumerable<FileEntry> files, CancellationToken token)
    {
        var groups = new List<IReadOnlyList<FileEntry>>();
        var candidates = new Dictionary<long, List<FileEntry>>();
        foreach (var file in files)
        {
            token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(file.FileId) || file.Length < 0) continue;
            if (!candidates.TryGetValue(file.Length, out var bucket)) candidates[file.Length] = bucket = [];
            bucket.Add(file);
        }
        var first = new byte[128 * 1024];
        var second = new byte[first.Length];
        foreach (var bucket in candidates.Values.Where(bucket => bucket.Count > 1))
        {
            var exact = new List<List<FileEntry>>();
            var matchedIdentifiers = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in bucket)
            {
                token.ThrowIfCancellationRequested();
                if (matchedIdentifiers.Contains(entry.FileId) || !StoragePolicy.Normalize(entry.Path, out var path)) continue;
                var open = filesystem.OpenFile(path, StorageFileAccess.ReadContents, out var current);
                using (current)
                {
                    if (!open.Ok || current is null || !StoragePolicy.SameFile(entry, current.Metadata)) continue;
                    var matching = exact.FirstOrDefault(group => Equal(group[0], current));
                    if (matching is null) exact.Add([entry]);
                    else matching.Add(entry);
                    matchedIdentifiers.Add(entry.FileId);
                }
            }
            groups.AddRange(exact.Where(group => group.Count > 1));
        }
        return groups;

        bool Equal(FileEntry entry, IStorageFile current)
        {
            token.ThrowIfCancellationRequested();
            var open = filesystem.OpenFile(entry.Path, StorageFileAccess.ReadContents, out var representative);
            using (representative)
            {
                if (!open.Ok || representative is null || !StoragePolicy.SameFile(entry, representative.Metadata))
                    return false;
                try
                {
                    for (long offset = 0; offset < entry.Length;)
                    {
                        token.ThrowIfCancellationRequested();
                        var length = (int)Math.Min(first.Length, entry.Length - offset);
                        var left = first.AsSpan(0, length);
                        var right = second.AsSpan(0, length);
                        if (!Fill(representative, left, offset) || !Fill(current, right, offset) || !left.SequenceEqual(right))
                            return false;
                        offset += length;
                    }
                    return representative.Verify().Ok && current.Verify().Ok;
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
            }
        }

        bool Fill(IStorageFile file, Span<byte> buffer, long offset)
        {
            while (!buffer.IsEmpty)
            {
                token.ThrowIfCancellationRequested();
                var read = file.Read(buffer, offset);
                if (read == 0) return false;
                buffer = buffer[read..];
                offset += read;
            }
            return true;
        }
    }
}

