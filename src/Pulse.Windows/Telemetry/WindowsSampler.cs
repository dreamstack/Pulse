using Pulse.Core;
using Pulse.Windows.Gpu;
using Pulse.Windows.Processes;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Pulse.Windows.Telemetry;

public sealed class WindowsSampler : IProcessSampler
{
    private readonly object gate = new();
    private readonly GpuSamples gpu = new();
    private readonly StopActor actor = StopActor.Current();
    private readonly StringBuilder pathBuffer = new(512);
    private readonly uint processorCount = GetActiveProcessorCount(ushort.MaxValue);
    private int[] pids = new int[1024];
    private Dictionary<int, ProcessBaseline> processBaseline = [];
    private SystemTimes? systemBaseline;
    private long lastSample;
    private TimeSpan lastInterval;
    private bool disposed;

    public Snapshot Sample(CancellationToken token)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return TakeSample(token);
        }
    }

    private Snapshot TakeSample(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var timestamp = DateTimeOffset.UtcNow;
        long tick = Stopwatch.GetTimestamp();
        var interval = lastSample == 0 ? TimeSpan.Zero : Stopwatch.GetElapsedTime(lastSample, tick);
        if (interval > TimeSpan.FromSeconds(15) || (lastInterval > TimeSpan.Zero && interval > lastInterval * 3.25))
        {
            ResetCore();
            interval = TimeSpan.Zero;
        }

        var times = ReadSystemTimes();
        double? cpu = times is { } current && systemBaseline is { } previous
            ? SystemCpu(previous, current) : null;
        var (ramUsed, ramCapacity) = ReadMemory();
        var graphics = gpu.Read(token);

        var processes = ImmutableArray.CreateBuilder<ProcessReading>();
        var next = new Dictionary<int, ProcessBaseline>(processBaseline.Count);
        int count = EnumerateProcesses();
        for (int index = 0; index < count; index++)
        {
            token.ThrowIfCancellationRequested();
            int pid = pids[index];
            if (pid <= 0 || !ProcessNative.ProcessIdToSessionId(pid, out int session) || session != actor.Session) continue;
            using var handle = ProcessNative.OpenProcess(ProcessNative.QueryLimited | ProcessNative.Synchronize, false, pid);
            if (handle.IsInvalid)
            {
                if (Marshal.GetLastPInvokeError() == 5)
                    processes.Add(UnknownProcess(pid, session, "Windows denied access to this process."));
                continue;
            }
            if (!ProcessNative.GetProcessTimes(handle, out var created, out _, out var kernel, out var user))
            {
                if (ProcessNative.WaitForSingleObject(handle, 0) == ProcessNative.WaitTimeout)
                    processes.Add(UnknownProcess(pid, session, "Process creation time is unavailable."));
                continue;
            }

            processBaseline.TryGetValue(pid, out var prior);
            bool sameLifetime = prior is not null && prior.Id.CreatedFileTime == created.Value && prior.Id.Session == session;
            var id = sameLifetime && StopActor.Known(prior!.Id)
                ? prior.Id : ProcessNative.Identify(handle, pid, created.Value, pathBuffer);
            if (id.Session >= 0 && id.Session != session) id = id with { Session = -1 };
            if (ProcessNative.WaitForSingleObject(handle, 0) != ProcessNative.WaitTimeout) continue;

            // Cache only identity rules. Windows can mark a running process critical at any time.
            var identityDenial = sameLifetime && id == prior!.Id ? prior.IdentityDenial : actor.Reject(id);
            var denial = identityDenial ?? StopActor.SafetyStatus(ProcessNative.Critical(handle), ProcessNative.Protected(handle));
            long usedCpu = kernel.Value + user.Value;
            bool readIo = ProcessNative.GetProcessIoCounters(handle, out var io);
            ulong? read = readIo ? io.ReadBytes : null;
            ulong? write = readIo ? io.WriteBytes : null;
            var memory = new ProcessNative.MemoryCounters { Size = (uint)Marshal.SizeOf<ProcessNative.MemoryCounters>() };
            long? workingSet = ProcessNative.K32GetProcessMemoryInfo(handle, ref memory, memory.Size) &&
                memory.WorkingSet <= long.MaxValue ? (long)memory.WorkingSet : null;

            long observed = Stopwatch.GetTimestamp();
            double elapsed = sameLifetime ? Stopwatch.GetElapsedTime(prior!.Observed, observed).TotalSeconds : 0;
            double? processCpu = sameLifetime ? ProcessCpu(prior!.Cpu, usedCpu, elapsed, processorCount) : null;
            double? readRate = sameLifetime ? Rate(prior!.Read, read, elapsed) : null;
            double? writeRate = sameLifetime ? Rate(prior!.Write, write, elapsed) : null;
            // PDH samples before this process inspection. This lifetime must also have existed in the preceding sample.
            var usage = sameLifetime && StopActor.Known(id) && graphics.Processes.TryGetValue(pid, out var observedGpu)
                ? observedGpu : ImmutableDictionary<string, Usage>.Empty;
            string name = string.IsNullOrEmpty(id.Image) ? "Process" : Path.GetFileNameWithoutExtension(id.Image);
            processes.Add(new(id, name, processCpu, workingSet, readRate, writeRate, usage, denial));
            next[pid] = new(id, observed, usedCpu, read, write, identityDenial);
        }

        processBaseline = next;
        systemBaseline = times;
        lastSample = tick;
        // A resample after an action can arrive ahead of the minimum configured 500 ms cadence.
        // Keep the previous cadence estimate so the next regular sample is not mistaken for a resume.
        if (interval >= TimeSpan.FromMilliseconds(400)) lastInterval = interval;

        string gpuStatus = graphics.Adapters.IsDefaultOrEmpty ? "No hardware GPU available from DXGI." :
            graphics.ProcessCounters ? "GPU process memory from Windows PDH when a counter and process lifetime match." :
            "GPU process memory unavailable from Windows PDH.";
        if (!graphics.Adapters.IsDefaultOrEmpty && graphics.Adapters.Any(adapter => adapter.Used is null))
            gpuStatus += " Some adapter memory totals are unavailable.";
        if (graphics.UnknownAdapter) gpuStatus += " Unmatched GPU instances omitted.";
        bool partial = cpu is null || ramUsed is null || count < 0 || graphics.Adapters.IsDefaultOrEmpty ||
            !graphics.ProcessCounters || graphics.Adapters.Any(adapter => adapter.Used is null);
        var readings = processes.ToImmutable();
        if (readings.Any(p => LocalRuntimes.Kind(p.Name) != null))
            readings = LocalRuntimes.Link(readings, RuntimeParents.Read());
        return new(timestamp, cpu, ramUsed, ramCapacity, graphics.Adapters, readings,
            $"Windows system and process counters. Process I/O includes non-disk traffic. {gpuStatus}", partial ? State.Partial : State.Success);
    }

    private static ProcessReading UnknownProcess(int pid, int session, string denial) =>
        new(new(pid, 0, session, "", ""), "Process", null, null, null, null, ImmutableDictionary<string, Usage>.Empty, denial);

    private int EnumerateProcesses()
    {
        while (pids.Length <= 65_536)
        {
            uint size = (uint)(pids.Length * sizeof(int));
            if (!ProcessNative.K32EnumProcesses(pids, size, out uint returned)) return -1;
            if (returned < size) return (int)(returned / sizeof(int));
            Array.Resize(ref pids, pids.Length * 2);
        }
        return -1;
    }

    internal static double? ProcessCpu(long before, long now, double seconds, uint processors)
    {
        if (seconds <= 0 || processors == 0 || before < 0 || now < before) return null;
        double percent = 100d * (now - before) / (TimeSpan.TicksPerSecond * seconds * processors);
        return percent is >= 0 and <= 100 ? percent : null;
    }

    internal static double? Rate(ulong? before, ulong? now, double seconds) =>
        seconds > 0 && before is { } start && now is { } end && end >= start ? (end - start) / seconds : null;

    private SystemTimes? ReadSystemTimes()
    {
        // GetSystemTimes is scoped to the caller's processor group on machines with multiple groups.
        if (GetActiveProcessorGroupCount() != 1) return null;
        return GetSystemTimes(out var idle, out var kernel, out var user) ? new(idle.Value, kernel.Value, user.Value) : null;
    }

    private static double? SystemCpu(SystemTimes before, SystemTimes now)
    {
        long idle = now.Idle - before.Idle;
        long kernel = now.Kernel - before.Kernel;
        long user = now.User - before.User;
        double total = (double)kernel + user;
        return idle >= 0 && kernel >= idle && user >= 0 && total > 0 ? 100 * (total - idle) / total : null;
    }

    private static (long? Used, long? Capacity) ReadMemory()
    {
        var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (!GlobalMemoryStatusEx(ref status) || status.TotalPhysical is 0 or > long.MaxValue || status.AvailablePhysical > status.TotalPhysical)
            return (null, null);
        return ((long)(status.TotalPhysical - status.AvailablePhysical), (long)status.TotalPhysical);
    }

    public void Reset()
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ResetCore();
        }
    }

    private void ResetCore()
    {
        processBaseline.Clear();
        systemBaseline = null;
        lastSample = 0;
        lastInterval = TimeSpan.Zero;
        gpu.Dispose();
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            ResetCore();
            disposed = true;
        }
    }

    private sealed record ProcessBaseline(ProcessId Id, long Observed, long Cpu, ulong? Read, ulong? Write, string? IdentityDenial);
    private readonly record struct SystemTimes(long Idle, long Kernel, long User);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length;
        private uint load;
        public ulong TotalPhysical, AvailablePhysical;
        private ulong totalPageFile, availablePageFile, totalVirtual, availableVirtual, availableExtendedVirtual;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemTimes(out ProcessNative.FileTime idle, out ProcessNative.FileTime kernel, out ProcessNative.FileTime user);

    [DllImport("kernel32.dll")]
    private static extern uint GetActiveProcessorCount(ushort group);

    [DllImport("kernel32.dll")]
    private static extern ushort GetActiveProcessorGroupCount();

    [DllImport("kernel32.dll")]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
}
