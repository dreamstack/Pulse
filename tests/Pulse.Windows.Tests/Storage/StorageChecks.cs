using System.Diagnostics;
using System.Runtime.InteropServices;
using Pulse.Core;
using Pulse.Storage;
using Pulse.Windows.Files;

public static class StorageChecks
{
    private static readonly DateTimeOffset Now = new(2026, 1, 5, 0, 0, 0, TimeSpan.Zero);
    private static readonly Clock TestClock = new();

    public static async Task Test_A12_duplicate_contents_and_move_conflict()
    {
        using var tree = new OwnedTree();
        var a = tree.Write("a.tmp", [1, 2]);
        var b = tree.Write("b.tmp", [1, 2]);
        var c = tree.Write("c.tmp", [2, 1]);
        var (alias, aliasError) = tree.TryLink("alias.tmp", a);
        var managed = tree.Write("model/managed.tmp", [1, 2]);
        var conflict = tree.Write("destination/c.tmp", [9]);
        var options = tree.Options with { ManagedRoots = [Path.GetDirectoryName(managed)!] };
        var filesystem = new WindowsFileSystem();
        var scanner = new StorageScanner(filesystem, TestClock);
        var scan = await scanner.ScanAsync(options, null, default);
        var candidates = scan.Files.Where(file => file.Path != conflict).ToList();
        if (aliasError != 0) candidates.Add(Find(scan, a) with { Path = alias });
        var duplicates = await scanner.DuplicatesAsync(candidates, default);
        Checks.Equal(1, duplicates.Count);
        Checks.Equal(3, duplicates[0].Count);
        Checks.That(duplicates[0].Any(file => file.Path == b) && duplicates[0].Any(file => file.Path == managed));
        Checks.Equal(1, duplicates[0].Count(file => file.Path == a || file.Path == alias));

        var action = new FileActions(filesystem, new InjectedRecycle(State.Success), TestClock);
        var destination = Path.GetDirectoryName(conflict)!;
        var move = await action.MoveAsync(Find(scan, c), destination, options, default);
        Checks.That(move.State == State.Denied, move.Message);
        Checks.That(File.ReadAllBytes(c).SequenceEqual(new byte[] { 2, 1 }));
        Checks.That(File.ReadAllBytes(conflict).SequenceEqual(new byte[] { 9 }));
        Checks.Equal(State.Denied, (await action.MoveAsync(Find(scan, managed), destination, options, default)).State);
        Checks.That(File.Exists(managed));
    }

    public static async Task Test_A13_review_age_exclusion_approval_and_interruption()
    {
        using var tree = new OwnedTree();
        var boundary = tree.Write("boundary.tmp", [1], Now.AddHours(-24));
        var tooYoung = tree.Write("fresh.tmp", [1], Now.AddHours(-24).AddTicks(1));
        var recovery = tree.Write("Recovery/unsaved.blend", [1]);
        var excluded = tree.Write("ignored/skip.tmp", [1]);
        var old = tree.Write("old.tmp", [1]);
        var options = tree.Options with { Exclusions = [Path.GetDirectoryName(excluded)!] };
        var filesystem = new WindowsFileSystem();
        var scan = await new StorageScanner(filesystem, TestClock).ScanAsync(options, null, default);
        Checks.That(Find(scan, boundary).Eligible);
        Checks.That(!Find(scan, tooYoung).Eligible);
        Checks.That(!Find(scan, recovery).Eligible);
        Checks.That(scan.Files.All(file => file.Path != excluded));

        var injected = new InjectedRecycle(State.Unknown);
        var guard = new FileActions(filesystem, injected, TestClock);
        var allowed = Find(scan, boundary);
        var results = await guard.RecycleAsync([Find(scan, tooYoung), Find(scan, recovery),
            allowed with { Root = new Root(Path.GetDirectoryName(tree.Root)!, Source.Storage) },
            allowed with { FileId = "changed" }, allowed, Find(scan, old)], options, default);
        Checks.That(results.Select(result => result.Result.State).SequenceEqual(new[]
            { State.Denied, State.Denied, State.Denied, State.Changed, State.Unknown, State.Cancelled }));
        Checks.Equal(1, injected.Calls);
        Checks.That(File.Exists(boundary) && File.Exists(tooYoung) && File.Exists(recovery) && File.Exists(old));
    }

    public static async Task Test_W03_real_tree_identity_allocation_and_cancel()
    {
        using var tree = new OwnedTree();
        var original = tree.Write("space é/α.tmp", Enumerable.Repeat((byte)7, 4097).ToArray());
        var (alias, aliasError) = tree.TryLink("space é/alias.tmp", original);
        var longFile = tree.Write($"{new string('p', 140)}/{new string('q', 120)}/long name.tmp", [1]);
        var empty = tree.Write("empty.tmp", []);
        var loopError = tree.TryJunction("loop", tree.Root);
        if (aliasError != 0) Console.WriteLine($"W03 native hard-link fixture blocked (Windows error {aliasError}); separate identity double exercised.");
        if (loopError != 0) Console.WriteLine($"W03 native junction fixture blocked (Windows error {loopError}); separate reparse double exercised.");
        var options = tree.Options with { Roots = [new Root(Path.GetDirectoryName(original)!, Source.Storage),
            new Root(tree.Root, Source.Storage), new Root(Path.Combine(tree.Root, "missing"), Source.Storage)] };
        var filesystem = new WindowsFileSystem();
        var scanner = new StorageScanner(filesystem, TestClock);
        var progress = new CaptureProgress();
        var scan = await scanner.ScanAsync(options, progress, default);
        Checks.Equal(State.Partial, scan.State);
        Checks.Equal(aliasError == 0 ? 4 : 3, scan.Files.Length);
        Checks.Equal(loopError == 0 ? 2 : 1, scan.Skipped);
        var first = Find(scan, original);
        if (aliasError == 0)
        {
            var second = Find(scan, alias);
            Checks.Equal(first.FileId, second.FileId);
            Checks.Equal(2, first.Links);
            Checks.That(!first.Eligible && !second.Eligible);
        }
        Checks.Equal(0L, Find(scan, empty).Length);
        Checks.Equal(1L, Find(scan, longFile).Length);
        Checks.Equal(first.Allocated!.Value + Find(scan, longFile).Allocated!.Value, progress.Last.Bytes);
        using var cancelled = new CancellationTokenSource();
        var stopwatch = Stopwatch.StartNew();
        var cancelScanner = new StorageScanner(new CancelOnInspectFileSystem(cancelled), TestClock);
        var interrupted = await cancelScanner.ScanAsync(options, null, cancelled.Token);
        Checks.Equal(State.Cancelled, interrupted.State);
        Checks.Equal(1, interrupted.Files.Length);
        Checks.That(stopwatch.Elapsed < TimeSpan.FromSeconds(1));
    }

    public static async Task Test_W03_injected_alias_and_reparse_are_skipped_safely()
    {
        using var tree = new OwnedTree();
        var source = tree.Write("original.tmp", [1]);
        var synthetic = new SyntheticDirectoryFileSystem(tree.Root, source);
        var progress = new CaptureProgress();
        var result = await new StorageScanner(synthetic, TestClock).ScanAsync(tree.Options, progress, default);
        Checks.Equal(State.Success, result.State);
        Checks.Equal(2, result.Files.Length);
        Checks.Equal(1, result.Skipped);
        Checks.Equal(result.Files[0].FileId, result.Files[1].FileId);
        Checks.That(result.Files.All(file => !file.Eligible && file.Links == 2));
        Checks.Equal(result.Files[0].Allocated!.Value, progress.Last.Bytes);
    }

    public static async Task Test_W04_bind_shell_and_inject_recycle_refusals()
    {
        using var tree = new OwnedTree();
        var fixture = tree.Write("tiny.tmp", [1]);
        var filesystem = new WindowsFileSystem();
        var status = filesystem.OpenFile(fixture, StorageFileAccess.ReadContents, out var opened);
        using (opened)
        {
            Checks.That(status.Ok && opened is not null, status.Message);
            var binding = await WindowsRecycle.ProbeBindingAsync(opened!);
            Checks.That(binding.Ok, binding.Message);
        }
        var scan = await new StorageScanner(filesystem, TestClock).ScanAsync(tree.Options, null, default);
        foreach (var unavailable in new[] { unchecked((int)0x80270036), unchecked((int)0x80270037), unchecked((int)0x8027003A) })
        {
            var translated = WindowsRecycle.Reconcile(unavailable, true, false, false);
            Checks.Equal(State.Unsupported, translated.State);
            var fake = new InjectedRecycle(translated.State);
            var results = await new FileActions(filesystem, fake, TestClock).RecycleAsync([Find(scan, fixture)], tree.Options, default);
            Checks.Equal(State.Unsupported, results.Single().Result.State);
            Checks.Equal(1, fake.Calls);
            Checks.That(File.Exists(fixture));
        }
        Checks.Equal(State.Unknown, WindowsRecycle.Reconcile(0, false, false, false).State);
        Checks.Equal(State.Unknown, WindowsRecycle.Reconcile(unchecked((int)0x8027003A), false, false, false).State);
    }

    public static async Task Test_W05_lock_replacement_parent_swap_cancel_and_refresh()
    {
        using var tree = new OwnedTree();
        var locked = tree.Write("locked.tmp", [1]);
        var replaced = tree.Write("replace.tmp", [1]);
        var aside = tree.Write("replacement.tmp", [2]);
        var pair = tree.Write("parent/pair.tmp", [1]);
        var external = tree.Write("other/pair.tmp", [2]);
        var moving = tree.Write("move.tmp", [5]);
        var occupied = tree.Write("occupied/move.tmp", [9]);
        var destination = tree.Directory("destination");
        var movedFile = tree.Target("destination/move.tmp");
        var filesystem = new WindowsFileSystem();
        var scanner = new StorageScanner(filesystem, TestClock);
        var fake = new InjectedRecycle(State.Unsupported);
        var actions = new FileActions(filesystem, fake, TestClock);
        var scan = await scanner.ScanAsync(tree.Options, null, default);
        using (File.Open(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var lockedScan = await scanner.ScanAsync(tree.Options, null, default);
            Checks.That(!Find(lockedScan, locked).Eligible);
            Checks.Equal(1L, Find(lockedScan, locked).Length);
            File.Move(replaced, tree.Target("replaced-original.tmp"));
            File.Move(aside, replaced);
            var parent = Path.GetDirectoryName(pair)!;
            var originalParent = tree.DirectoryTarget("parent-original");
            tree.Target("parent-original/pair.tmp");
            Directory.Move(parent, originalParent);
            var junctionError = tree.TryJunction("parent", Path.GetDirectoryName(external)!);
            if (junctionError != 0)
            {
                Console.WriteLine($"W05 native parent junction blocked (Windows error {junctionError}); injected reparse refusal exercised.");
                actions = new FileActions(new ParentSwapFileSystem(pair), fake, TestClock);
            }

            var refusals = await actions.RecycleAsync([Find(scan, locked), Find(scan, replaced), Find(scan, pair)], tree.Options, default);
            Checks.That(refusals.Select(result => result.Result.State).SequenceEqual(new[]
                { State.Busy, State.Changed, State.Unsupported }));
            Checks.Equal(0, fake.Calls);
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            Checks.Equal(State.Cancelled, (await actions.MoveAsync(Find(scan, moving), destination, tree.Options, cancelled.Token)).State);
            var conflict = await actions.MoveAsync(Find(scan, moving), Path.GetDirectoryName(occupied)!, tree.Options, default);
            Checks.That(conflict.State == State.Denied, conflict.Message);
            var move = await actions.MoveAsync(Find(scan, moving), destination, tree.Options, default);
            Checks.That(move.Ok, move.Message);
            Checks.That(File.Exists(locked) && File.ReadAllBytes(replaced).SequenceEqual(new byte[] { 2 }));
            Checks.That(File.ReadAllBytes(external).SequenceEqual(new byte[] { 2 }) && File.ReadAllBytes(occupied).SequenceEqual(new byte[] { 9 }));
            Checks.That(!File.Exists(moving) && File.ReadAllBytes(movedFile).SequenceEqual(new byte[] { 5 }));
        }
        var refreshed = await scanner.ScanAsync(tree.Options, null, default);
        Checks.That(refreshed.Files.All(file => file.Path != moving && file.Path != pair));
        Checks.Equal(Find(scan, moving).FileId, Find(refreshed, movedFile).FileId);
    }

    private static FileEntry Find(ScanResult result, string path) => result.Files.Single(entry => entry.Path == path);

    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class CaptureProgress : IProgress<ScanProgress>
    {
        public ScanProgress Last { get; private set; } = new(0, 0, 0);
        public void Report(ScanProgress value) => Last = value;
    }

    private sealed class InjectedRecycle(State state) : IStorageRecycle
    {
        public int Calls { get; private set; }

        public Task<Outcome> RecycleAsync(IStorageFile file, CancellationToken token)
        {
            Calls++;
            return Task.FromResult(new Outcome(state, "Fixture recycle result."));
        }
    }

    private class ForwardingFileSystem : IStorageFileSystem
    {
        protected WindowsFileSystem Native { get; } = new();
        public virtual Outcome OpenDirectory(string path, out IStorageDirectory? directory) => Native.OpenDirectory(path, out directory);
        public virtual Outcome Inspect(IStorageDirectory directory, string name, out StorageFileMetadata? metadata) => Native.Inspect(directory, name, out metadata);
        public virtual Outcome OpenFile(string path, StorageFileAccess access, out IStorageFile? file) => Native.OpenFile(path, access, out file);
        public string? ProtectionReason(Root root, string path) => Native.ProtectionReason(root, path);
        public string? WorkloadReason(Source source) => Native.WorkloadReason(source);
    }

    private sealed class ParentSwapFileSystem(string swapped) : ForwardingFileSystem
    {
        public override Outcome OpenFile(string path, StorageFileAccess access, out IStorageFile? file)
        {
            if (path != swapped) return base.OpenFile(path, access, out file);
            file = null;
            return new(State.Unsupported, "The fixture injected a reparse-point parent.");
        }
    }

    private sealed class CancelOnInspectFileSystem(CancellationTokenSource cancellation) : ForwardingFileSystem
    {
        public override Outcome Inspect(IStorageDirectory directory, string name, out StorageFileMetadata? metadata)
        {
            var result = base.Inspect(directory, name, out metadata);
            cancellation.Cancel();
            return result;
        }
    }

    private sealed class SyntheticDirectoryFileSystem(string scope, string source) : ForwardingFileSystem
    {
        public override Outcome OpenDirectory(string path, out IStorageDirectory? directory)
        {
            Checks.Equal(scope, path);
            var result = base.OpenDirectory(path, out directory);
            if (directory is not null) directory = new SyntheticDirectory(directory, Path.GetFileName(source));
            return result;
        }

        public override Outcome Inspect(IStorageDirectory directory, string name, out StorageFileMetadata? metadata)
        {
            Checks.That(name is "original.tmp" or "alias.tmp");
            var result = Native.Inspect(((SyntheticDirectory)directory).Inner, Path.GetFileName(source), out metadata);
            if (metadata is not null) metadata = metadata with { Links = 2 };
            return result;
        }

        private sealed class SyntheticDirectory(IStorageDirectory inner, string original) : IStorageDirectory
        {
            public IStorageDirectory Inner { get; } = inner;
            public string Path => Inner.Path;
            public string Id => Inner.Id;
            public IEnumerable<StorageChild> Enumerate() =>
                [new(original, FileAttributes.Normal), new("alias.tmp", FileAttributes.Normal),
                    new("loop", FileAttributes.Directory | FileAttributes.ReparsePoint)];
            public void Dispose() => Inner.Dispose();
        }
    }
}
