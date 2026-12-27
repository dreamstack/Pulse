using Pulse.Core;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Pulse.Windows.Gpu;

internal sealed partial class GpuSamples : IDisposable
{
    private readonly List<CounterObservation> observations = [];
    private List<GpuDevice> devices = [];
    private PdhGpuCounters? counters;
    private Nvml? nvml;
    private long enumerated;
    private bool unknownAdapter;
    private bool providerUnavailable;

    internal GpuBatch Read(CancellationToken token)
    {
        var sinceEnumeration = Stopwatch.GetElapsedTime(enumerated);
        if (enumerated == 0 || sinceEnumeration >= TimeSpan.FromSeconds(30) ||
            (unknownAdapter && sinceEnumeration >= TimeSpan.FromSeconds(5))) Refresh();

        observations.Clear();
        counters?.Collect(observations, token);
        var readings = Map(devices, observations, nvml);
        if (!providerUnavailable && !readings.AdapterCounters && !readings.ProcessCounters && !readings.EngineCounters)
            providerUnavailable = true;
        unknownAdapter = readings.UnknownAdapter;
        return readings;
    }

    private void Refresh()
    {
        var current = DxgiAdapters.Enumerate();
        bool changed = !current.SequenceEqual(devices);
        devices = current;
        enumerated = Stopwatch.GetTimestamp();
        if (changed || counters is null || providerUnavailable)
        {
            counters?.Dispose();
            counters = new PdhGpuCounters();
        }
        if (changed || nvml is null || providerUnavailable)
        {
            nvml?.Dispose();
            nvml = null;
            nvml = Nvml.Open(devices);
        }
        providerUnavailable = false;
    }

    internal static GpuBatch Map(IReadOnlyList<GpuDevice> devices, IEnumerable<CounterObservation> observations, Nvml? nvml = null)
    {
        // Group by the exact live LUID. DXGI enumeration positions, adapter names and engine types are not identities.
        var byLuid = devices.GroupBy(device => device.Luid).Where(group => group.Count() == 1)
            .ToDictionary(group => group.Key, group => group.Single());
        var adapterMemory = new Dictionary<(GpuLuid Luid, uint Physical, GpuCounter Counter), long?>();
        var processMemory = new Dictionary<(int Pid, GpuLuid Luid, uint Physical, GpuCounter Counter), long?>();
        var engineTimes = new Dictionary<(int Pid, GpuLuid Luid, uint Physical, uint Engine), double?>();
        var engineKinds = new Dictionary<(int Pid, GpuLuid Luid, uint Physical, uint Engine), string>();
        bool unknownAdapter = false;

        foreach (var item in observations)
        {
            if (!TryParse(item.Counter, item.Instance, out var instance)) continue;
            var (pid, luid, physical, engine) = instance;
            if (!byLuid.TryGetValue(luid, out var device))
            {
                unknownAdapter = true;
                continue;
            }
            if (physical >= device.PhysicalCount) continue;

            switch (item.Counter)
            {
                case GpuCounter.AdapterDedicated:
                case GpuCounter.AdapterShared:
                    AddUnique(adapterMemory, (luid, physical, item.Counter), ValidBytes(item.Bytes));
                    break;
                case GpuCounter.ProcessDedicated:
                case GpuCounter.ProcessShared:
                    AddUnique(processMemory, (pid, luid, physical, item.Counter), ValidBytes(item.Bytes));
                    break;
                case GpuCounter.Engine:
                    AddUnique(engineTimes, (pid, luid, physical, engine), ValidPercent(item.Percent));
                    if (ValidPercent(item.Percent) > 0)
                    {
                        int start = item.Instance.IndexOf("_engtype_",StringComparison.OrdinalIgnoreCase) + "_engtype_".Length;
                        int end = item.Instance.IndexOf('#',start);
                        engineKinds[(pid,luid,physical,engine)] = item.Instance[start..(end < 0 ? item.Instance.Length : end)];
                    }
                    break;
            }
        }

        var busiestByAdapter = engineTimes.GroupBy(entry => (entry.Key.Luid, entry.Key.Physical, entry.Key.Engine))
            .Select(group => (group.Key.Luid, Percent: EngineTotal(group.Select(entry => entry.Value))))
            .GroupBy(entry => entry.Luid)
            .ToDictionary(group => group.Key, group => group.Max(entry => entry.Percent));

        // On each adapter retain the maximum engine load for each process, rather than summing engines.
        var busiestByProcess = engineTimes.GroupBy(entry => (entry.Key.Pid, entry.Key.Luid))
            .ToDictionary(group => group.Key, group => group.MaxBy(entry => entry.Value));

        bool adapterCounters = false;
        var adapters = ImmutableArray.CreateBuilder<Adapter>(byLuid.Count);
        foreach (var device in devices)
        {
            if (!byLuid.ContainsKey(device.Luid)) continue;
            long? dedicated = SumNodes(device.PhysicalCount, node => adapterMemory.GetValueOrDefault((device.Luid, node, GpuCounter.AdapterDedicated)));
            long? shared = SumNodes(device.PhysicalCount, node => adapterMemory.GetValueOrDefault((device.Luid, node, GpuCounter.AdapterShared)));
            double? percent = busiestByAdapter.GetValueOrDefault(device.Luid);
            var vendor = nvml?.Read(device.Luid) ?? default;
            long? capacity = device.Capacity;
            if (dedicated is { } used && capacity is { } max && used > max) dedicated = null;

            var source = "DXGI capacity";
            if (dedicated is not null || shared is not null)
            {
                adapterCounters = true;
                source += "; Windows GPU Adapter Memory";
            }
            if (dedicated is null && vendor.Used is not null)
            {
                capacity = vendor.Capacity;
                dedicated = vendor.Used;
                source = shared is null ? "NVIDIA NVML capacity and dedicated memory" :
                    "NVIDIA NVML capacity and dedicated memory; Windows GPU Adapter Memory shared memory";
            }
            if (percent is not null) source += "; Windows GPU Engine (busiest engine)";
            else if (vendor.Utilization is not null) source += "; NVIDIA NVML GPU utilization";
            if (vendor.Celsius is not null || vendor.Watts is not null) source += "; NVIDIA NVML sensors";

            string? stable = nvml?.StableId(device.Luid);
            if (stable is null && device.HardwareKey is { } hardwareKey && devices.Count(other => other.HardwareKey == hardwareKey) == 1)
                stable = hardwareKey;
            adapters.Add(new(device.Key, device.Name, capacity, dedicated, percent ?? vendor.Utilization,
                vendor.Celsius, vendor.Watts, source, stable, shared));
        }

        var perProcess = new Dictionary<int, ImmutableDictionary<string, Usage>.Builder>();
        var usedByProcess = processMemory.Keys.Select(key => (key.Pid, key.Luid)).Concat(busiestByProcess.Keys).Distinct();
        foreach (var (pid, luid) in usedByProcess)
        {
            if (pid <= 0) continue;
            var device = byLuid[luid];
            long? dedicated = SumNodes(device.PhysicalCount, node => processMemory.GetValueOrDefault((pid, luid, node, GpuCounter.ProcessDedicated)));
            long? shared = SumNodes(device.PhysicalCount, node => processMemory.GetValueOrDefault((pid, luid, node, GpuCounter.ProcessShared)));
            var busiest = busiestByProcess.GetValueOrDefault((pid, luid));
            double? percent = busiest.Value;
            if (dedicated is null && shared is null && percent is null) continue;
            if (!perProcess.TryGetValue(pid, out var values))
                perProcess.Add(pid, values = ImmutableDictionary.CreateBuilder<string, Usage>());
            values[device.Key] = new(dedicated, percent, shared,
                percent > 0 ? engineKinds.GetValueOrDefault(busiest.Key) : null);
        }

        return new(adapters.MoveToImmutable(), perProcess.ToDictionary(entry => entry.Key, entry => entry.Value.ToImmutable()),
            adapterCounters, processMemory.Any(entry => entry.Value is not null),
            busiestByAdapter.Any(entry => entry.Value.HasValue), unknownAdapter);
    }

    private static void AddUnique<TKey, TValue>(Dictionary<TKey, TValue?> values, TKey key, TValue? value)
        where TKey : notnull where TValue : struct
    {
        if (!values.TryAdd(key, value)) values[key] = null;
    }

    private static long? ValidBytes(long? bytes) => bytes is >= 0 and < long.MaxValue ? bytes : null;
    private static double? ValidPercent(double? percent) => percent is >= 0 and <= 100 ? percent : null;

    private static double? EngineTotal(IEnumerable<double?> values)
    {
        double sum = 0;
        foreach (var value in values)
        {
            if (value is null) return null;
            sum += value.Value;
        }
        return ValidPercent(sum);
    }

    private static long? SumNodes(uint count, Func<uint, long?> value)
    {
        if (count == 0) return null;
        long sum = 0;
        for (uint node = 0; node < count; node++)
        {
            if (value(node) is not { } bytes || bytes > long.MaxValue - sum) return null;
            sum += bytes;
        }
        return sum;
    }

    [GeneratedRegex(@"\A(?:pid_(?<pid>[0-9]+)_)?luid_0x(?<high>[0-9a-f]{8})_0x(?<low>[0-9a-f]{8})_phys_(?<physical>[0-9]+)(?:_eng_(?<engine>[0-9]+)_engtype_[^#\r\n]+)?(?:#[0-9]+)?\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture)]
    private static partial Regex CounterName();

    private static bool TryParse(GpuCounter counter, string name, out (int Pid, GpuLuid Luid, uint Physical, uint Engine) instance)
    {
        instance = default;
        if (name.Length is < 25 or > 256) return false;
        var match = CounterName().Match(name);
        if (!match.Success) return false;
        var groups = match.Groups;
        bool process = counter is GpuCounter.ProcessDedicated or GpuCounter.ProcessShared or GpuCounter.Engine;
        bool engineCounter = counter == GpuCounter.Engine;
        if (groups["pid"].Success != process || groups["engine"].Success != engineCounter) return false;
        int pid = 0;
        uint engine = 0;
        if (process && !int.TryParse(groups["pid"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out pid)) return false;
        if (engineCounter && !uint.TryParse(groups["engine"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out engine)) return false;
        if (!uint.TryParse(groups["high"].ValueSpan, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint high) ||
            !uint.TryParse(groups["low"].ValueSpan, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint low) ||
            !uint.TryParse(groups["physical"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out uint physical)) return false;
        instance = (pid, new(high, low), physical, engine);
        return true;
    }

    public void Dispose()
    {
        counters?.Dispose();
        counters = null;
        nvml?.Dispose();
        nvml = null;
        enumerated = 0;
        providerUnavailable = false;
        devices.Clear();
        observations.Clear();
    }
}

internal sealed record GpuBatch(ImmutableArray<Adapter> Adapters, Dictionary<int, ImmutableDictionary<string, Usage>> Processes,
    bool AdapterCounters, bool ProcessCounters, bool EngineCounters, bool UnknownAdapter);
