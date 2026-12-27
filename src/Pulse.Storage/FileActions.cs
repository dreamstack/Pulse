using System.Collections.Immutable;
using Pulse.Core;

namespace Pulse.Storage;

public sealed class FileActions(IStorageFileSystem filesystem, IStorageRecycle recycle, TimeProvider? clock = null) : IFileActions
{
    private readonly SemaphoreSlim _action = new(1);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public async Task<IReadOnlyList<FileOutcome>> RecycleAsync(ImmutableArray<FileEntry> files,
        ScanOptions options, CancellationToken token)
    {
        if (files.IsDefaultOrEmpty) return [];
        if (!_action.Wait(0))
            return files.Select(file => new FileOutcome(file, new Outcome(State.Busy, "A reviewed action is already in progress."))).ToArray();
        try
        {
            return await Task.Run(() => RecycleBatch(files, new StoragePolicy(filesystem, options), token),
                CancellationToken.None).ConfigureAwait(false);
        }
        finally { _action.Release(); }
    }

    private async Task<IReadOnlyList<FileOutcome>> RecycleBatch(ImmutableArray<FileEntry> files,
        StoragePolicy policy, CancellationToken token)
    {
        var results = new List<FileOutcome>(files.Length);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var interrupted = false;
        foreach (var file in files)
        {
            Outcome result;
            if (interrupted || token.IsCancellationRequested)
                result = new(State.Cancelled, "The remaining reviewed files were left in place.");
            else if (seen.Contains(file.FileId))
                result = new(State.Denied, "The same file was already listed in this review.");
            else
            {
                result = OpenReviewed(file, policy, StorageFileAccess.Recycle, out var lease);
                using (lease)
                {
                    if (result.Ok && lease is not null)
                    {
                        seen.Add(file.FileId);
                        try { result = await recycle.RecycleAsync(lease, token).ConfigureAwait(false); }
                        catch (Exception error) when (error is IOException or UnauthorizedAccessException or OperationCanceledException)
                        {
                            result = new(State.Unknown, "The Recycle Bin outcome could not be verified. Rescan before proceeding.");
                        }
                    }
                }
            }
            results.Add(new FileOutcome(file, result));
            interrupted |= result.State is State.Unknown or State.Cancelled;
        }
        return results;
    }

    public async Task<Outcome> MoveAsync(FileEntry file, string destinationDirectory, ScanOptions options,
        CancellationToken token)
    {
        if (!_action.Wait(0)) return new(State.Busy, "A reviewed action is already in progress.");
        try
        {
            return await Task.Run(() => Move(file, destinationDirectory, new StoragePolicy(filesystem, options), token),
                CancellationToken.None).ConfigureAwait(false);
        }
        finally { _action.Release(); }
    }

    private Outcome Move(FileEntry file, string destinationDirectory, StoragePolicy policy, CancellationToken token)
    {
        if (token.IsCancellationRequested) return new(State.Cancelled, "Move cancelled.");
        if (!StoragePolicy.Normalize(destinationDirectory, out var destinationPath))
            return new(State.Unsupported, "Choose an existing local destination directory.");
        var destinationRoot = new Root(destinationPath, Source.Storage);
        var destinationFile = Path.Combine(destinationPath, file.Name);
        var protection = policy.PathRefusal(destinationRoot, destinationFile);
        if (protection is not null) return new(State.Denied, protection);

        var opened = OpenReviewed(file, policy, StorageFileAccess.Move, out var source);
        using (source)
        {
            if (!opened.Ok || source is null) return opened;
            var destinationStatus = filesystem.OpenDirectory(destinationPath, out var destination);
            using (destination)
            {
                if (!destinationStatus.Ok || destination is null) return destinationStatus;
                if (token.IsCancellationRequested) return new(State.Cancelled, "Move cancelled.");
                var verified = source.Verify();
                return verified.Ok ? source.MoveTo(destination) : verified;
            }
        }
    }

    private Outcome OpenReviewed(FileEntry entry, StoragePolicy policy, StorageFileAccess access, out IStorageFile? lease)
    {
        lease = null;
        if (!policy.IsApproved(entry, out var root, out var path))
            return new(State.Denied, "The file is outside its approved scan location.");
        var protection = policy.PathRefusal(root, path);
        if (protection is not null) return new(State.Denied, protection);
        if (!entry.Eligible) return new(State.Denied, entry.Refusal!);

        var opened = filesystem.OpenFile(path, access, out lease);
        if (!opened.Ok || lease is null) return opened;
        if (!StoragePolicy.SameFile(entry, lease.Metadata))
            return new(State.Changed, "The file identity, size, last write or link count changed. Review a fresh scan.");
        var refusal = policy.Refusal(root, path, lease.Metadata, _clock.GetUtcNow(), filesystem.WorkloadReason(root.Source));
        return refusal is null ? lease.Verify() : new Outcome(State.Denied, refusal);
    }
}
