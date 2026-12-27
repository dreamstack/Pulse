using Pulse.Windows.Gpu;
using Pulse.Windows.Telemetry;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Pulse.Windows.Tests.Telemetry;

public static class SamplingChecks
{
    public static void Test_A03_GpuLuidNodeAndUnknownValues()
    {
        const long GiB = 1_073_741_824;
        var a = new GpuDevice(new(1, 10), "Fixture A", 96 * GiB, 1, 0x10DE, 1, 1, new(1, 0, 0));
        var b = new GpuDevice(new(2, 10), "Fixture B", 10 * GiB, 1, 0x10DE, 1, 1, new(3, 0, 0));
        var c = new GpuDevice(new(3, 10), "Fixture C", 1 * GiB, 2, 0x10DE, 1, 1, null);
        List<CounterObservation> counters =
        [
            new(GpuCounter.AdapterDedicated, $"luid_{a.Key}_phys_0", 64 * GiB, null),
            new(GpuCounter.AdapterShared, $"luid_{a.Key}_phys_0", 2 * GiB, null),
            new(GpuCounter.AdapterDedicated, $"luid_{b.Key}_phys_0", 2 * GiB, null),
            new(GpuCounter.ProcessDedicated, $"pid_6_luid_{a.Key}_phys_0", -1, null),
            new(GpuCounter.ProcessShared, $"pid_6_luid_{a.Key}_phys_0", GiB, null),
            new(GpuCounter.ProcessDedicated, $"pid_6_luid_{b.Key}_phys_0", 4 * GiB, null),
            new(GpuCounter.ProcessDedicated, $"pid_7_luid_{b.Key}_phys_0", 3 * GiB, null),
            new(GpuCounter.ProcessDedicated, $"pid_7_luid_{a.Key}_phys_3", 80 * GiB, null),
            new(GpuCounter.ProcessDedicated, $"pid_7_luid_{c.Key}_phys_0", 0, null),
            new(GpuCounter.ProcessDedicated, $"pid_7_luid_{c.Key}_phys_1", 0, null),
            new(GpuCounter.ProcessDedicated, $"pid_8_luid_{c.Key}_phys_1", 0, null),
            new(GpuCounter.ProcessDedicated, "pid_7_luid_0x000000ff_0x0000000a_phys_0", 512, null)
        ];
        foreach (var order in new[] { new[] { a, b, c }, new[] { c, b, a } })
        {
            var observed = GpuSamples.Map(order, counters);
            Checks.Equal(32 * GiB, observed.Adapters.Single(card => card.Key == a.Key).Free);
            Checks.Equal(2 * GiB, observed.Adapters.Single(card => card.Key == b.Key).Used);
            Checks.Equal(2 * GiB, observed.Adapters.Single(card => card.Key == a.Key).Shared);
            Checks.That(observed.Processes[6][a.Key].Dedicated is null);
            Checks.Equal(GiB, observed.Processes[6][a.Key].Shared);
            Checks.Equal(6, observed.Processes.Where(p => p.Value.ContainsKey(b.Key)).MaxBy(p => p.Value[b.Key].Dedicated).Key);
            Checks.That(!observed.Processes[7].ContainsKey(a.Key));
            Checks.Equal(0L, observed.Processes[7][c.Key].Dedicated);
            Checks.That(!observed.Processes.ContainsKey(8) && observed.UnknownAdapter);
            Checks.That(observed.Adapters.Single(card => card.Key == c.Key).Used is null);
        }

        var replacement = b with { Luid = new(12, 10) };
        var changed = GpuSamples.Map([a, replacement], counters);
        Checks.That(changed.Adapters.Single(card => card.Key == replacement.Key).Used is null);
        Checks.Equal(b.HardwareKey, replacement.HardwareKey);
        Checks.That(!changed.Processes[6].ContainsKey(replacement.Key));
    }

    public static void Test_A04_WindowsRateAndEngineIsolation()
    {
        Checks.That(WindowsSampler.ProcessCpu(2, 10, 0, 1) is null);
        Checks.That(WindowsSampler.ProcessCpu(10, 2, 1, 1) is null);
        Checks.Equal(25d, WindowsSampler.ProcessCpu(0, 5_000_000, 1, 2));
        Checks.That(WindowsSampler.Rate(10, 2, 1) is null);
        Checks.That(WindowsSampler.Rate(null, 10, 1) is null);
        Checks.Equal(0d, WindowsSampler.Rate(10, 10, 1));
        Checks.Equal(1000d, WindowsSampler.Rate(1000, 1500, 0.5));

        var card = new GpuDevice(new(1, 8), "Fixture engine", 100, 1, 0, 0, 0, null);
        CounterObservation Engine(int pid, int engine, double percent, string suffix = "") =>
            new(GpuCounter.Engine, $"pid_{pid}_luid_{card.Key}_phys_0_eng_{engine}_engtype_3D{suffix}", null, percent);
        var observed = GpuSamples.Map([card], [Engine(6, 0, 70), Engine(6, 1, 65), Engine(7, 1, 20)]);
        Checks.Equal(85d, observed.Adapters[0].Utilization);
        Checks.Equal(70d, observed.Processes[6][card.Key].Percent);
        Checks.Equal("3D", observed.Processes[6][card.Key].Engine);
        var compute = new CounterObservation(GpuCounter.Engine, $"pid_6_luid_{card.Key}_phys_0_eng_4_engtype_Compute_0#1", null, 5);
        observed = GpuSamples.Map([card], [Engine(6, 0, 1),compute,Engine(7, 0, 0)]);
        Checks.Equal("Compute_0", observed.Processes[6][card.Key].Engine);
        Checks.That(observed.Processes[7][card.Key].Engine==null);
        observed = GpuSamples.Map([card], [Engine(6, 0, 70), Engine(7, 0, 65), Engine(6, 1, 120)]);
        Checks.That(observed.Adapters[0].Utilization is null);
        observed = GpuSamples.Map([card], [Engine(6, 0, 40), Engine(6, 0, 55, "#1")]);
        Checks.That(observed.Adapters[0].Utilization is null && !observed.Processes.ContainsKey(6));
    }

    public static async Task Test_W01_WindowsSamplingAndNativeComparison()
    {
        using var sampler = new WindowsSampler();
        using var harness = Process.GetCurrentProcess();
        var warmup = sampler.Sample(CancellationToken.None);
        var first = warmup.Processes.First(row => row.Id.Pid == harness.Id);
        Checks.That(first.Cpu is null && first.ReadRate is null && first.WriteRate is null);
        harness.Refresh();
        TimeSpan initialCpu = harness.TotalProcessorTime;
        // Give the test harness a known read and CPU delta without accessing any input from the user.
        int knownRead = File.ReadAllBytes(typeof(SamplingChecks).Assembly.Location).Length;
        await Task.Run(() =>
        {
            var started = Stopwatch.GetTimestamp();
            while (Stopwatch.GetElapsedTime(started) < TimeSpan.FromMilliseconds(100)) Thread.SpinWait(1000);
        });
        await Task.Delay(900);
        var current = sampler.Sample(CancellationToken.None);
        var graphics = current.Processes.Where(p=>p.Name.StartsWith("NVIDIA",StringComparison.OrdinalIgnoreCase)
            || p.Name.ToLowerInvariant() is "nvcontainer" or "nvdisplay.container" or "nvsphelper64" or
               "nvwmi64" or "amdappcompatsvc" or "amdfendrsr" or "amdppkgsvc").ToArray();
        Checks.That(graphics.All(p=>p.DeniedReason!=null),"A graphics component had an enabled End action.");
        Checks.That(current.Processes.Where(p=>p.Name.Equals("explorer",StringComparison.OrdinalIgnoreCase))
            .All(p=>p.DeniedReason!=null),"Windows Explorer had an enabled End action.");
        Console.WriteLine($"Read-only protection check: {graphics.Length} graphics components visible, {graphics.Count(p=>p.DeniedReason!=null)} blocked.");
        var reading = current.Processes.First(row => row.Id.Pid == harness.Id);
        Checks.That(reading.Id == first.Id && reading.Id.CreatedFileTime == harness.StartTime.ToUniversalTime().ToFileTimeUtc(),
            "The harness identity changed or disagreed with the Windows creation time.");
        harness.Refresh();
        Checks.That(reading.WorkingSet is { } memory && Math.Abs(memory - harness.WorkingSet64) <= 32 * 1024 * 1024,
            "The sampled harness working set materially disagreed with System.Diagnostics.Process.");
        double seconds = (current.Time - warmup.Time).TotalSeconds;
        double osHarnessCpu = 100 * (harness.TotalProcessorTime - initialCpu).TotalSeconds / (seconds * Environment.ProcessorCount);
        Checks.That(reading.Cpu is > 0 and <= 100 && osHarnessCpu > 0 && Math.Abs(reading.Cpu.Value - osHarnessCpu) < 2,
            "The Windows process CPU delta did not agree in direction or scale with the harness workload.");
        Checks.That(reading.ReadRate > 0 && reading.WriteRate >= 0 && reading.ReadRate * seconds >= knownRead / 2d,
            "The read of the synthetic harness image did not appear in the process I/O delta.");
        Checks.That(current.Cpu is >= 0 and <= 100 && current.RamUsed is > 0 && current.RamUsed <= current.RamCapacity);
        Checks.That(current.Adapters.Length > 0 && current.Adapters.All(adapter => adapter.Key.Length > 0));
        var performance = new PerformanceInfo { Size = (uint)Marshal.SizeOf<PerformanceInfo>() };
        Checks.That(GetPerformanceInfo(ref performance, performance.Size));
        long comparison = checked((long)performance.TotalPhysical * (long)performance.PageSize);
        Checks.Equal(comparison, current.RamCapacity);

        Console.WriteLine($"W01 UTC {warmup.Time:O} to {current.Time:O}. System CPU {current.Cpu:F2}%. RAM {current.RamUsed}/{current.RamCapacity} B, independent Windows capacity {comparison} B.");
        Console.WriteLine($"W01 harness CPU {reading.Cpu:F3}% vs Windows process CPU {osHarnessCpu:F3}%. Working set {reading.WorkingSet} B vs Windows {harness.WorkingSet64} B. Process I/O read {reading.ReadRate:F0} B/s, write {reading.WriteRate:F0} B/s during a {knownRead} B synthetic read.");
        Console.WriteLine($"W01 {current.Diagnostics} Live process rows with a matched GPU counter {current.Processes.Count(row => row.Gpus.Count > 0)}.");
        foreach (var adapter in current.Adapters)
            Console.WriteLine($"W01 adapter {adapter.Key}, {adapter.Name}, dedicated {Metric(adapter.Used)}/{Metric(adapter.Capacity)} B, shared {Metric(adapter.Shared)} B, utilization {Metric(adapter.Utilization)}%, temperature {Metric(adapter.Celsius)} C, power {Metric(adapter.Watts)} W. {adapter.Source}.");
        sampler.Reset();
        var reset = sampler.Sample(CancellationToken.None);
        Checks.That(reset.Cpu is null && reset.Processes.All(row => row.Cpu is null && row.ReadRate is null && row.Gpus.Count == 0));
    }

    private static string Metric<T>(T? value) where T : struct => value?.ToString() ?? "unavailable";

    [StructLayout(LayoutKind.Sequential)]
    private struct PerformanceInfo
    {
        public uint Size;
        private nuint commitTotal, commitLimit, commitPeak;
        public nuint TotalPhysical;
        private nuint availablePhysical, systemCache, kernelTotal, kernelPaged, kernelNonpaged;
        public nuint PageSize;
        private uint handleCount, processCount, threadCount;
    }

    [DllImport("psapi.dll")]
    private static extern bool GetPerformanceInfo(ref PerformanceInfo info, uint size);
}
