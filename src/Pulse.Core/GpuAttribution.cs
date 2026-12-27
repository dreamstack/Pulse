namespace Pulse.Core;

public sealed record DeviceUsage(int Index, Adapter Card, long? Vram, long? Shared, double? Activity,
    string? Engine, bool PartialVram, bool PartialShared, bool MissingEngine);

// Engine work and resident memory answer different questions. Never infer a
// dispatch or an exclusive device from an allocation or an adapter preference.
public sealed record GpuAttribution(DeviceUsage[] Devices, DeviceUsage[] Active,
    DeviceUsage[] Dedicated, DeviceUsage[] Shared)
{
    public static GpuAttribution Read(AppRow row, Snapshot frame, string? scope)
    {
        var observed = new List<DeviceUsage>();
        for (int i = 0; i < frame.Adapters.Length; i++)
        {
            var device = frame.Adapters[i];
            if (scope != null && device.Key != scope) continue;
            long? vram = null, shared = null;
            double? activity = null;
            string? engine = null;
            bool missingVram = false, missingShared = false, missingEngine = false;
            foreach (var p in row.Members)
            {
                var usage = p.Gpus.GetValueOrDefault(device.Key);
                if (Rows.ValidMemory(usage?.Dedicated) is long bytes) vram = checked((vram ?? 0) + bytes);
                else missingVram = true;
                if (Rows.ValidMemory(usage?.Shared) is long system) shared = checked((shared ?? 0) + system);
                else missingShared = true;
                var measured = Rows.ValidPercent(usage?.Percent);
                if (measured == null && Rows.UsesGpu(usage)) missingEngine = true;
                if (measured is double load && (activity == null || load > activity))
                {
                    activity = load;
                    engine = load > 0 ? usage?.Engine : null;
                }
            }
            observed.Add(new(i, device, vram, shared, activity, engine, missingVram, missingShared, missingEngine));
        }

        // Break display-order ties by identity only. The UI labels ties explicitly.
        var devices = observed.OrderBy(d => d.Card.Key, StringComparer.Ordinal).ToArray();
        return new(devices,
            [..devices.Where(d => d.Activity > 0).OrderByDescending(d => d.Activity)],
            [..devices.Where(d => d.Vram > 0).OrderByDescending(d => d.Vram)],
            [..devices.Where(d => d.Shared > 0).OrderByDescending(d => d.Shared)]);
    }
}
